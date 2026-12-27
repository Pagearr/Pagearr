using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

/// <summary>A release with the decision about it, as in Sonarr's DownloadDecision: rejected releases say why.</summary>
public sealed record ReleaseDecision(ReleaseInfo Release, string? Format, IReadOnlyList<string> Rejections, int Score, IReadOnlyList<string> CustomFormats)
{
    public bool Approved => Rejections.Count == 0;
}

public sealed record GrabRequest(int BookId, string? Guid, int IndexerId);

/// <summary>Searches indexers for a book, decides which releases are acceptable and sends one to a download client.</summary>
public sealed partial class ReleaseService(
    ProviderService providers,
    BookService books,
    DbConnectionFactory db,
    HistoryService history,
    NotificationService notifications,
    IHttpClientFactory http,
    ConfigRepository config,
    ReleaseProfileService releaseProfiles,
    CustomFormatService customFormats,
    DelayProfileService delays,
    ILogger<ReleaseService> logger)
{
    private readonly SemaphoreSlim _automaticGrab = new(1);
    private readonly Dictionary<string, (DateTime At, IReadOnlyList<ReleaseDecision> Decisions)> _cache = [];

    /// <summary>Detects the file format from a release title: explicit extensions or common tags.</summary>
    public static string? DetectFormat(string title, MediaType mediaType)
    {
        var lower = title.ToLowerInvariant();
        // Own formats first, then the other media type's so an audiobook release for an ebook is rejected by format.
        foreach (var format in BookService.KnownFormats[mediaType].Concat(BookService.KnownFormats.Where(k => k.Key != mediaType).SelectMany(k => k.Value)))
        {
            if (Regex.IsMatch(lower, $@"(^|[^a-z0-9]){format}($|[^a-z0-9])"))
            {
                return format;
            }
        }

        return mediaType == MediaType.Audiobook && lower.Contains("kbps", StringComparison.Ordinal) ? "mp3" : null;
    }

    /// <summary>A name without a file format can still say it is the other media type.</summary>
    public static bool IsOtherMediaType(string title, MediaType mediaType) => mediaType switch
    {
        MediaType.Book => AudiobookWords().IsMatch(title),
        MediaType.Audiobook => EbookWords().IsMatch(title),
        _ => false,
    };

    public async Task<(IReadOnlyList<ReleaseDecision> Decisions, IReadOnlyList<string> Errors)> SearchAsync(Book book, CancellationToken cancellationToken, bool interactive = true)
    {
        book = await books.WithAlternateTitlesAsync(book, cancellationToken);
        var profile = books.Profile(book.QualityProfileId) ?? throw new InvalidOperationException("The book has no profile.");
        var indexers = providers.Available<IIndexer, IProviderSettings>(ProviderKind.Indexer)
            .Where(x => Tags.Apply(x.Definition.Tags, book.Tags))
            .Where(x => interactive ? x.Definition.EnableInteractiveSearch : x.Definition.EnableAutomaticSearch)
            .ToList();
        var errors = new List<string>();
        if (indexers.Count == 0)
        {
            errors.Add(interactive
                ? "No indexer has interactive search enabled. Add one under Settings > Indexers."
                : "No indexer has automatic search enabled.");
        }

        var title = book.Title.Split(':')[0];
        var criteria = new SearchCriteria($"{book.AuthorName} {title}", book.AuthorName, book.Title, book.MediaType);
        var releases = await GatherAsync(indexers, criteria, errors, cancellationToken);
        var decisions = Decide(book, profile, releases);

        // Like Readarr: posts often leave the author out or mangle it, so fall back to the title alone.
        if (!decisions.Any(d => d.Approved) && !string.IsNullOrWhiteSpace(book.AuthorName))
        {
            foreach (var query in new[] { title, ReleaseTitle.WithoutAccents(title) }.Concat(book.AlternateTitleList.Take(2).Select(t => $"{book.AuthorName} {t}")).Distinct())
            {
                releases = [.. releases.Concat(await GatherAsync(indexers, criteria with { Query = query }, errors, cancellationToken)).DistinctBy(r => (r.IndexerId, r.Guid))];
            }

            decisions = Decide(book, profile, releases);
        }

        lock (_cache)
        {
            _cache[$"{book.Id}"] = (DateTime.UtcNow, decisions);
        }

        books.MarkSearched(book.Id);
        return (decisions, errors);
    }

    /// <summary>Asks every indexer at once; one that fails is recorded and skipped.</summary>
    private async Task<List<ReleaseInfo>> GatherAsync(
        IReadOnlyList<(ProviderDefinition Definition, IIndexer Provider, IProviderSettings Settings)> indexers, SearchCriteria query, List<string> errors, CancellationToken cancellationToken) =>
        (await Task.WhenAll(indexers.Select(async x =>
        {
            try
            {
                var found = await x.Provider.SearchAsync(x.Settings, query, cancellationToken);
                providers.RecordSuccess(x.Definition);
                return found.Select(r => r with { IndexerId = x.Definition.Id, Indexer = string.IsNullOrEmpty(r.Indexer) ? x.Definition.Name : r.Indexer });
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or System.Xml.XmlException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                providers.RecordFailure(x.Definition, e.Message);
                lock (errors)
                {
                    errors.Add($"{x.Definition.Name}: {e.Message}");
                }

                return [];
            }
        }))).SelectMany(r => r).DistinctBy(r => (r.IndexerId, r.Guid)).ToList();

    public IReadOnlyList<ReleaseDecision> Decide(Book book, QualityProfile profile, IReadOnlyList<ReleaseInfo> releases)
    {
        var blocked = Blocklist(book.Id);
        var protocols = providers.Available<IDownloadClient, IProviderSettings>(ProviderKind.DownloadClient)
            .Where(c => Tags.Apply(c.Definition.Tags, book.Tags)).Select(c => c.Provider.Protocol).ToHashSet();
        var currentRank = book.Format is { } f ? profile.Rank(f) : int.MaxValue;
        var cutoffRank = profile.Rank(profile.Cutoff);
        var options = config.IndexerOptions();
        var filters = releaseProfiles.All().Where(p => Tags.Apply(p.Tags, book.Tags)).ToList();
        var formats = customFormats.All();
        var delay = delays.For(book);
        var currentScore = book.FileCount > 0 ? CurrentScore(book, profile, formats) : 0;
        var recent = book.FileCount > 0 && config.MediaManagementOptions().UpgradePropers ? RecentImports().GetValueOrDefault(book.Id) : null;

        return [.. releases.Select(release =>
        {
            var format = DetectFormat(release.Title, book.MediaType);
            var rejections = new List<string>();
            var rank = format is null ? profile.FormatList.Count : profile.Rank(format);
            if (format is not null && rank == int.MaxValue)
            {
                rejections.Add($"{format.ToUpperInvariant()} is not allowed by the profile '{profile.Name}'.");
            }

            if (format is null && IsOtherMediaType(release.Title, book.MediaType))
            {
                rejections.Add(book.MediaType == MediaType.Book ? "This is an audiobook." : "This is an ebook.");
            }

            if (IsPartOfPost(release.Title))
            {
                rejections.Add("One file of a multi-part usenet post, not a complete release.");
            }

            if (!ReleaseTitle.Matches(release.Title, book))
            {
                rejections.Add("The title does not match the book or author.");
            }

            var language = ReleaseLanguage.Detect(release.Title, book.Title, book.AuthorName);
            if (profile.Language != "any" && language != profile.Language)
            {
                rejections.Add($"Language is {ReleaseLanguage.Names.GetValueOrDefault(language, language)}, the profile wants {ReleaseLanguage.Names.GetValueOrDefault(profile.Language, profile.Language)}.");
            }

            rejections.AddRange(ReleaseProfileService.Check(filters, release, book.MediaType));

            var matched = formats.Where(f => CustomFormatService.Matches(f, release, language)).ToList();
            var score = matched.Sum(f => profile.Score(f.Id));
            if (score < profile.MinFormatScore)
            {
                rejections.Add($"Custom format score {score} is below the profile's minimum of {profile.MinFormatScore}.");
            }

            if (delay?.Allows(release.Protocol) == false)
            {
                rejections.Add($"The delay profile does not allow {release.Protocol.ToString().ToLowerInvariant()}.");
            }

            var sizeMb = release.Size / 1024d / 1024d;
            if (release.Size > 0 && profile.MaxSizeMb is { } max && sizeMb > max)
            {
                rejections.Add($"Too large: {sizeMb:0} MB (maximum {max} MB).");
            }

            if (release.Size > 0 && profile.MinSizeMb is { } min && sizeMb < min)
            {
                rejections.Add($"Too small: {sizeMb:0.0} MB (minimum {min} MB).");
            }

            if (release.Protocol == DownloadProtocol.Torrent && release.Seeders is { } seeders && seeders < release.MinimumSeeders)
            {
                rejections.Add(seeders == 0 ? "No seeders." : $"Only {seeders} seeder(s) (minimum {release.MinimumSeeders}).");
            }

            if (release.Size > 0 && options.MaximumSizeMb > 0 && sizeMb > options.MaximumSizeMb)
            {
                rejections.Add($"Larger than the maximum size in indexer options ({options.MaximumSizeMb} MB).");
            }

            if (release.Protocol == DownloadProtocol.Usenet && release.PublishDate is { } published)
            {
                var age = DateTime.UtcNow - published.ToUniversalTime();
                if (options.MinimumAgeMinutes > 0 && age.TotalMinutes < options.MinimumAgeMinutes)
                {
                    rejections.Add($"Only {age.TotalMinutes:0} minutes old (minimum age {options.MinimumAgeMinutes}).");
                }

                if (options.RetentionDays > 0 && age.TotalDays > options.RetentionDays)
                {
                    rejections.Add($"Older than the usenet retention ({options.RetentionDays} days).");
                }
            }

            if (!protocols.Contains(release.Protocol))
            {
                rejections.Add($"No enabled {release.Protocol.ToString().ToLowerInvariant()} download client.");
            }

            if (blocked.Contains(release.Title))
            {
                rejections.Add("Blocklisted after an earlier failed download.");
            }

            // A corrected version of what was just downloaded is better even when the cutoff is met.
            var isProper = recent is not null && rank == currentRank && score >= currentScore
                && ReleaseTitle.Revision(release.Title, book.Title) > ReleaseTitle.Revision(recent, book.Title);
            if (book.FileCount > 0 && !(isProper && profile.UpgradeAllowed))
            {
                if (!profile.UpgradeAllowed)
                {
                    rejections.Add("Already on disk and upgrades are off.");
                }
                else if (currentRank <= cutoffRank && currentScore >= profile.CutoffFormatScore)
                {
                    rejections.Add($"Already on disk as {book.Format?.ToUpperInvariant()}, which meets the cutoff.");
                }
                else if (rank > currentRank || (rank == currentRank && score <= currentScore))
                {
                    rejections.Add($"Not better than the {book.Format?.ToUpperInvariant()} on disk.");
                }
            }

            return new ReleaseDecision(release, format, rejections, score, [.. matched.Select(f => f.Name)]);
        })
        .OrderBy(d => d.Approved ? 0 : 1)
        .ThenBy(d => d.Format is null ? profile.FormatList.Count : profile.Rank(d.Format))
        .ThenByDescending(d => d.Score)
        .ThenByDescending(d => ReleaseTitle.Revision(d.Release.Title, book.Title))
        .ThenBy(d => delay is null || d.Release.Protocol == delay.PreferredProtocol ? 0 : 1)
        .ThenByDescending(d => d.Release.Seeders ?? 0)
        .ThenByDescending(d => d.Release.PublishDate)];
    }

    /// <summary>Grabs a release from the last search result (manual search) by guid.</summary>
    public async Task<string?> GrabAsync(GrabRequest request, CancellationToken cancellationToken)
    {
        var book = books.Get(request.BookId);
        if (book is null)
        {
            return "Book not found.";
        }

        ReleaseDecision? decision;
        lock (_cache)
        {
            decision = _cache.TryGetValue($"{book.Id}", out var cached) && cached.At > DateTime.UtcNow.AddMinutes(-30)
                ? cached.Decisions.FirstOrDefault(d => d.Release.Guid == request.Guid && d.Release.IndexerId == request.IndexerId)
                : null;
        }

        return decision is null ? "The search result has expired. Search again." : await GrabAsync(book, decision, cancellationToken);
    }

    public async Task<string?> GrabAsync(Book book, ReleaseDecision decision, CancellationToken cancellationToken)
    {
        var release = decision.Release;
        var clients = providers.Available<IDownloadClient, IProviderSettings>(ProviderKind.DownloadClient)
            .Where(c => c.Provider.Protocol == release.Protocol && Tags.Apply(c.Definition.Tags, book.Tags)).ToList();
        var pinned = providers.Get(ProviderKind.Indexer, release.IndexerId)?.DownloadClientId ?? 0;
        var client = pinned > 0 ? clients.FirstOrDefault(c => c.Definition.Id == pinned) : clients.FirstOrDefault();
        if (pinned > 0 && client.Definition is null)
        {
            return "The download client chosen for this indexer is disabled or unavailable.";
        }
        if (client.Definition is null)
        {
            return $"No enabled {release.Protocol.ToString().ToLowerInvariant()} download client.";
        }

        byte[]? file = null;
        try
        {
            if (!release.DownloadUrl.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                (file, var url) = await FetchAsync(release, cancellationToken);
                release = release with { DownloadUrl = url };
            }
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The site's fault, so the download client is not paused for it.
            logger.LogWarning("Could not fetch {Release} from {Indexer}: {Error}", release.Title, release.Indexer, e.Message);
            return $"{release.Indexer}: {e.Message}";
        }

        try
        {
            var downloadId = await client.Provider.AddAsync(client.Settings, release with { MediaType = book.MediaType }, file, cancellationToken);
            providers.RecordSuccess(client.Definition);
            using (var connection = db.Open())
            {
                connection.Execute(
                    """
                    INSERT INTO "Downloads" ("BookId", "DownloadClientId", "DownloadId", "Title", "Indexer", "Protocol", "Format", "Size", "Status", "Grabbed")
                    VALUES (@bookId, @clientId, @downloadId, @Title, @Indexer, @protocol, @format, @Size, @status, @now)
                    """,
                    new
                    {
                        bookId = book.Id,
                        clientId = client.Definition.Id,
                        downloadId,
                        release.Title,
                        release.Indexer,
                        protocol = (int)release.Protocol,
                        format = decision.Format,
                        release.Size,
                        status = (int)DownloadStatus.Downloading,
                        now = DateTime.UtcNow,
                    });
            }

            delays.ClearPending(book.Id);
            history.Add(HistoryEventType.DownloadStarted, book.MediaType, $"{book.AuthorName} - {book.Title}", book.Id, message: $"{release.Title} ({release.Indexer} → {client.Definition.Name})");
            notifications.Notify(NotificationEvent.Grab, "Release grabbed", $"{release.Title}\n{book.AuthorName} - {book.Title}", book);
            logger.LogInformation("Grabbed {Release} for {Book} with {Client}", release.Title, book.Title, client.Definition.Name);
            return null;
        }
        catch (DuplicateDownloadException e)
        {
            return e.Message;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            providers.RecordFailure(client.Definition, e.Message);
            return $"{client.Definition.Name}: {e.Message}";
        }
    }

    /// <summary>Automatic search: grabs the best approved release for monitored books that are missing or below the cutoff.</summary>
    public async Task SearchMissingAsync(int? bookId, CancellationToken cancellationToken, bool everyBook = false)
    {
        // A blocked import waits for the user; only an explicit search for the book may grab another release.
        var active = ActiveDownloadBookIds(includeBlocked: bookId is null);
        var candidates = books.All()
            .Where(b => bookId is null ? b.Monitored && (everyBook || b.LastSearch is null || b.LastSearch < DateTime.UtcNow.AddHours(-12)) : b.Id == bookId)
            .Where(b => !active.Contains(b.Id))
            .Where(NeedsRelease)
            .Take(bookId is not null ? 1 : everyBook ? int.MaxValue : 20)
            .ToList();
        foreach (var book in candidates)
        {
            var (decisions, _) = await SearchAsync(book, cancellationToken, interactive: false);
            if (decisions.FirstOrDefault(d => d.Approved) is { } best)
            {
                // An explicit search for one book does not wait, as in Sonarr.
                if (bookId is not null || !IsDelayed(book, best))
                {
                    await GrabAutomaticallyAsync(book, best, includeBlocked: bookId is null, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// RSS sync, as in Sonarr: reads the newest releases once per media type and grabs what monitored books are waiting for.
    /// ponytail: reads one page (up to 100 releases per indexer); the scheduled search finds what a busier indexer pushed past that.
    /// </summary>
    public async Task RssSyncAsync(CancellationToken cancellationToken)
    {
        var active = ActiveDownloadBookIds(includeBlocked: true);
        var recent = config.MediaManagementOptions().UpgradePropers ? RecentImports() : [];
        var wanted = books.All().Where(b => b.Monitored && !active.Contains(b.Id)).Where(b => NeedsRelease(b) || recent.ContainsKey(b.Id)).ToLookup(b => b.MediaType);
        var indexers = providers.Available<IIndexer, IProviderSettings>(ProviderKind.Indexer).Where(x => x.Definition.EnableRss).ToList();
        var pending = delays.Pending();
        if (indexers.Count == 0 && pending.Count == 0)
        {
            return;
        }

        foreach (var group in wanted)
        {
            var errors = new List<string>();
            var releases = await GatherAsync(indexers, new SearchCriteria(string.Empty, null, null, group.Key), errors, cancellationToken);
            foreach (var error in errors)
            {
                logger.LogWarning("RSS sync: {Error}", error);
            }

            var grabbed = 0;
            foreach (var book in group)
            {
                // Pending first: it keeps the date the delay counts from when the feed has none.
                var matching = pending.Where(p => p.BookId == book.Id).Select(p => p.Release)
                    .Concat(releases.Where(r => ReleaseTitle.Matches(r.Title, book)
                        && Tags.Apply(indexers.FirstOrDefault(i => i.Definition.Id == r.IndexerId).Definition?.Tags, book.Tags)))
                    .DistinctBy(r => (r.IndexerId, r.Guid)).ToList();
                if (matching.Count == 0 || books.Profile(book.QualityProfileId) is not { } profile)
                {
                    continue;
                }

                // The feed repeats itself: what was grabbed once and then removed must not come back every quarter of an hour.
                var earlier = GrabbedTitles(book.Id);
                if (Decide(book, profile, matching).FirstOrDefault(d => d.Approved && !earlier.Contains(d.Release.Title)) is { } best
                    && !IsDelayed(book, best)
                    && await GrabAutomaticallyAsync(book, best, includeBlocked: true, cancellationToken))
                {
                    grabbed++;
                }
            }

            logger.LogInformation("RSS sync: {Count} {MediaType} releases read, {Grabbed} grabbed", releases.Count, group.Key, grabbed);
        }
    }

    private bool NeedsRelease(Book book) =>
        book.FileCount == 0 || (books.Profile(book.QualityProfileId) is { UpgradeAllowed: true } p
            && (p.Rank(book.Format) > p.Rank(p.Cutoff) || CurrentScore(book, p, customFormats.All()) < p.CutoffFormatScore));

    /// <summary>Release names of the books imported in the last week, the time Sonarr looks for propers.</summary>
    private Dictionary<int, string> RecentImports()
    {
        using var connection = db.Open();
        return connection.Query<(int BookId, string Title)>(
            "SELECT \"BookId\", \"Title\" FROM \"Downloads\" WHERE \"Status\" = @status AND \"Grabbed\" > @since ORDER BY \"Id\"",
            new { status = (int)DownloadStatus.Imported, since = DateTime.UtcNow.AddDays(-7) })
            .GroupBy(x => x.BookId).ToDictionary(g => g.Key, g => g.Last().Title);
    }

    /// <summary>Score of what is on disk, from the release it was imported from; files added by hand score 0.</summary>
    private int CurrentScore(Book book, QualityProfile profile, IReadOnlyList<CustomFormat> formats)
    {
        if (formats.Count == 0 || profile.FormatScores.Length == 0)
        {
            return 0;
        }

        using var connection = db.Open();
        var row = connection.QueryFirstOrDefault<(string? Title, string? Indexer, int Protocol, long Size)>(
            "SELECT \"Title\", \"Indexer\", \"Protocol\", \"Size\" FROM \"Downloads\" WHERE \"BookId\" = @Id AND \"Status\" = @status ORDER BY \"Id\" DESC",
            new { book.Id, status = (int)DownloadStatus.Imported });
        if (row.Title is null)
        {
            return 0;
        }

        var release = new ReleaseInfo { Guid = string.Empty, DownloadUrl = string.Empty, Title = row.Title, Indexer = row.Indexer ?? string.Empty, Protocol = (DownloadProtocol)row.Protocol, Size = row.Size };
        var language = ReleaseLanguage.Detect(row.Title, book.Title, book.AuthorName);
        return formats.Where(f => CustomFormatService.Matches(f, release, language)).Sum(f => profile.Score(f.Id));
    }

    /// <summary>Puts the release on the waiting list when its delay is not over; RSS sync looks at it again.</summary>
    private bool IsDelayed(Book book, ReleaseDecision decision)
    {
        var release = decision.Release;
        if (delays.For(book) is not { } profile || profile.Delay(release.Protocol) is not { Ticks: > 0 } delay
            || (profile.BypassIfHighestQuality && books.Profile(book.QualityProfileId)?.Rank(decision.Format) == 0)
            || DateTime.UtcNow - (release.PublishDate ?? DateTime.UtcNow).ToUniversalTime() >= delay)
        {
            return false;
        }

        delays.AddPending(book.Id, release);
        logger.LogInformation("Waiting to grab {Release} for {Book}: the delay profile says {Minutes} minutes", release.Title, book.Title, delay.TotalMinutes);
        return true;
    }

    /// <summary>RSS sync and searches can run at the same time; only the first may grab a release for a book.</summary>
    private async Task<bool> GrabAutomaticallyAsync(Book book, ReleaseDecision decision, bool includeBlocked, CancellationToken cancellationToken)
    {
        await _automaticGrab.WaitAsync(cancellationToken);
        try
        {
            if (ActiveDownloadBookIds(includeBlocked).Contains(book.Id))
            {
                return false;
            }

            var error = await GrabAsync(book, decision, cancellationToken);
            if (error is not null)
            {
                logger.LogWarning("Could not grab {Release}: {Error}", decision.Release.Title, error);
            }

            return error is null;
        }
        finally
        {
            _automaticGrab.Release();
        }
    }

    private HashSet<string> GrabbedTitles(int bookId)
    {
        using var connection = db.Open();
        return [.. connection.Query<string>("SELECT \"Title\" FROM \"Downloads\" WHERE \"BookId\" = @bookId", new { bookId })];
    }

    public HashSet<int> ActiveDownloadBookIds(bool includeBlocked)
    {
        using var connection = db.Open();
        return [.. connection.Query<int>("SELECT \"BookId\" FROM \"Downloads\" WHERE \"Status\" IN (@a, @b, @c)",
            new { a = (int)DownloadStatus.Downloading, b = (int)DownloadStatus.ImportPending, c = (int)(includeBlocked ? DownloadStatus.ImportBlocked : DownloadStatus.ImportPending) })];
    }

    private HashSet<string> Blocklist(int bookId)
    {
        using var connection = db.Open();
        return [.. connection.Query<string>("SELECT \"Title\" FROM \"Blocklist\" WHERE \"BookId\" = @bookId", new { bookId })];
    }

    /// <summary>Fetches the .torrent/.nzb, or returns a null file and the magnet link the indexer redirected to.</summary>
    private async Task<(byte[]? File, string Url)> FetchAsync(ReleaseInfo release, CancellationToken cancellationToken)
    {
        var url = release.DownloadUrl;
        var indexer = providers.Get(ProviderKind.Indexer, release.IndexerId);
        // Indexer links can redirect (Prowlarr proxies) and may end in a magnet link, which the client gets as-is.
        var client = http.CreateClient(ProviderHttp.ClientName);
        for (var hop = 0; hop < 5; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (indexer is { Provider: IIndexer site, Settings: IProviderSettings settings } && site.DownloadCookie(settings, request.RequestUri!) is { } cookie)
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            }

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                // OriginalString: Uri.ToString() would unescape the magnet's tracker and name parameters.
                if (location.IsAbsoluteUri && location.Scheme == "magnet")
                {
                    return (null, location.OriginalString);
                }

                url = new Uri(new Uri(url), location).ToString();

                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentType?.MediaType == "text/html")
            {
                throw new InvalidOperationException("The indexer answered with a web page instead of the file. Check the login in its settings.");
            }

            var bytes = await Http.ExternalHttp.ReadLimitedAsync(response, 20 * 1024 * 1024, cancellationToken);
            return bytes.Length > 0 ? (bytes, url) : throw new InvalidOperationException("The indexer returned an empty file.");
        }

        throw new InvalidOperationException("Too many redirects from the indexer.");
    }

    public static bool IsPartOfPost(string title) => PartOfPost().IsMatch(title);

    // Usenet file subjects like: [NMR] [ The Martian ]-[31/31] "Andy Weir - The Martian.mp3" yEnc
    [GeneratedRegex(@"\[\s*\d+\s*/\s*\d+\s*\]\s*-?\s*""")]
    private static partial Regex PartOfPost();

    [GeneratedRegex(@"\b(audio[\s.-]?books?|unabridged|abridged|narrated|lydbok|uforkortet)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AudiobookWords();

    [GeneratedRegex(@"\be-?(book|bok)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex EbookWords();
}

public enum DownloadStatus
{
    Downloading = 1,
    ImportPending = 2,
    Imported = 3,
    Failed = 4,
    ImportBlocked = 5,
    Removed = 6,
}
