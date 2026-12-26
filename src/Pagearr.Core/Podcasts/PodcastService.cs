using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.Http;
using Pagearr.Core.MediaCovers;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.RootFolders;

namespace Pagearr.Core.Podcasts;

public sealed record Podcast
{
    public int Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public string FeedUrl { get; init; } = string.Empty;

    public string? WebsiteUrl { get; init; }

    public string? Author { get; init; }

    public string? Description { get; init; }

    public string? Language { get; init; }

    public string? ImageUrl { get; init; }

    public string Path { get; init; } = string.Empty;

    public bool Monitored { get; init; }

    public bool MonitorNewEpisodes { get; init; }

    /// <summary>Keep only the newest N downloaded episodes; 0 keeps everything.</summary>
    public int KeepEpisodes { get; init; }

    public DateTime Added { get; init; }

    public DateTime? LastRefresh { get; init; }

    public string? LastRefreshError { get; init; }

    public int EpisodeCount { get; init; }

    public int EpisodeFileCount { get; init; }

    public int MonitoredMissingCount { get; init; }

    public long SizeOnDisk { get; init; }

    public DateTime? LatestEpisode { get; init; }
}

public sealed record Episode
{
    public int Id { get; init; }

    public int PodcastId { get; init; }

    public string Guid { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string? Description { get; init; }

    public DateTime? PublishDate { get; init; }

    public int? DurationSeconds { get; init; }

    public string? EnclosureUrl { get; init; }

    public string? EnclosureType { get; init; }

    public long? EnclosureLength { get; init; }

    public bool Monitored { get; init; }

    public string? FilePath { get; init; }

    public long? FileSize { get; init; }

    public DateTime? DownloadedAt { get; init; }

    public string? DownloadError { get; init; }

    public int DownloadAttempts { get; init; }

    public DateTime? LastAttempt { get; init; }
}

public enum MonitorOption
{
    /// <summary>Download every episode in the feed and new ones.</summary>
    All,

    /// <summary>Only episodes published after adding.</summary>
    Future,

    /// <summary>The newest episode and future ones.</summary>
    Latest,

    /// <summary>Nothing automatic; download episodes by hand.</summary>
    None,
}

public sealed record AddPodcastRequest(string? FeedUrl, int RootFolderId, MonitorOption Monitor, int KeepEpisodes);

public sealed record UpdatePodcastRequest(bool Monitored, bool MonitorNewEpisodes, int KeepEpisodes);

public sealed class PodcastService(
    DbConnectionFactory db,
    ExternalHttp http,
    RootFolderService rootFolders,
    HistoryService history,
    MediaCoverService covers,
    RecycleBin recycleBin,
    ILogger<PodcastService> logger)
{
    private const long MaxFeedBytes = 50L * 1024 * 1024;
    private static readonly TimeSpan FeedTimeout = TimeSpan.FromSeconds(60);

    private const string PodcastColumns = """
        SELECT p.*,
               (SELECT COUNT(*) FROM "Episodes" e WHERE e."PodcastId" = p."Id") AS "EpisodeCount",
               (SELECT COUNT(*) FROM "Episodes" e WHERE e."PodcastId" = p."Id" AND e."FilePath" IS NOT NULL) AS "EpisodeFileCount",
               (SELECT COUNT(*) FROM "Episodes" e WHERE e."PodcastId" = p."Id" AND e."Monitored" = @true AND e."FilePath" IS NULL AND e."EnclosureUrl" IS NOT NULL) AS "MonitoredMissingCount",
               (SELECT COALESCE(SUM(e."FileSize"), 0) FROM "Episodes" e WHERE e."PodcastId" = p."Id") AS "SizeOnDisk",
               (SELECT MAX(e."PublishDate") FROM "Episodes" e WHERE e."PodcastId" = p."Id") AS "LatestEpisode"
        FROM "Podcasts" p
        """;

    public IReadOnlyList<Podcast> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<Podcast>(PodcastColumns + " ORDER BY LOWER(p.\"Title\")", new { @true = true }).Select(Utc)];
    }

    public Podcast? Get(int id)
    {
        using var connection = db.Open();
        var podcast = connection.QuerySingleOrDefault<Podcast>(PodcastColumns + " WHERE p.\"Id\" = @id", new { id, @true = true });
        return podcast is null ? null : Utc(podcast);
    }

    public IReadOnlyList<Episode> Episodes(int podcastId)
    {
        using var connection = db.Open();
        return [.. connection.Query<Episode>(
            "SELECT * FROM \"Episodes\" WHERE \"PodcastId\" = @podcastId ORDER BY \"PublishDate\" DESC, \"Id\" DESC",
            new { podcastId }).Select(Utc)];
    }

    /// <summary>Episodes published in [start, end), for the calendar.</summary>
    public IReadOnlyList<Episode> EpisodesBetween(DateTime start, DateTime end)
    {
        using var connection = db.Open();
        return [.. connection.Query<Episode>(
            "SELECT * FROM \"Episodes\" WHERE \"PublishDate\" >= @start AND \"PublishDate\" < @end ORDER BY \"PublishDate\"",
            new { start, end }).Select(Utc)];
    }

    public Episode? GetEpisode(int id)
    {
        using var connection = db.Open();
        var episode = connection.QuerySingleOrDefault<Episode>("SELECT * FROM \"Episodes\" WHERE \"Id\" = @id", new { id });
        return episode is null ? null : Utc(episode);
    }

    /// <summary>Monitored episodes without a file, newest first, that are due for a (re)try.</summary>
    public IReadOnlyList<(Podcast Podcast, Episode Episode)> Wanted()
    {
        using var connection = db.Open();
        var episodes = connection.Query<Episode>(
            """
            SELECT e.* FROM "Episodes" e JOIN "Podcasts" p ON p."Id" = e."PodcastId"
            WHERE p."Monitored" = @true AND e."Monitored" = @true AND e."FilePath" IS NULL AND e."EnclosureUrl" IS NOT NULL
            ORDER BY e."PublishDate" DESC
            """, new { @true = true }).Select(Utc).ToList();

        var podcasts = All().ToDictionary(p => p.Id);
        return [.. episodes
            .Where(e => e.LastAttempt is null || e.LastAttempt.Value.Add(RetryDelay(e.DownloadAttempts)) <= DateTime.UtcNow)
            .Select(e => (podcasts[e.PodcastId], e))];
    }

    /// <summary>Back off after failures: 15 min, 1 h, 4 h, then daily (like Sonarr's failed-download retries).</summary>
    public static TimeSpan RetryDelay(int attempts) => attempts switch
    {
        <= 0 => TimeSpan.Zero,
        1 => TimeSpan.FromMinutes(15),
        2 => TimeSpan.FromHours(1),
        3 => TimeSpan.FromHours(4),
        _ => TimeSpan.FromDays(1),
    };

    public async Task<(Podcast? Podcast, string? Error)> AddAsync(AddPodcastRequest request, CancellationToken cancellationToken)
    {
        if (ExternalHttp.ValidateUrl(request.FeedUrl, out var uri) is { } urlError)
        {
            return (null, urlError);
        }

        var root = rootFolders.Get(request.RootFolderId);
        if (root is null)
        {
            return (null, "Choose a root folder. Add one under Settings > Media Management first.");
        }

        if (!root.Accessible)
        {
            return (null, $"Root folder '{root.Path}' is not available.");
        }

        if (FindByFeedUrl(uri!.AbsoluteUri) is { } existing)
        {
            return (null, $"'{existing.Title}' is already in your library.");
        }

        ParsedFeed feed;
        Uri feedUri;
        try
        {
            (feed, feedUri) = await FetchAsync(uri, cancellationToken);
        }
        catch (Exception e) when (e is FeedException or HttpRequestException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return (null, FriendlyError(e));
        }

        if (FindByFeedUrl(feedUri.AbsoluteUri) is { } moved)
        {
            return (null, $"'{moved.Title}' is already in your library.");
        }

        var folder = FileNames.Inside(root.Path, FileNames.Clean(feed.Title, "Podcast"));
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"Could not create '{folder}': {e.Message}");
        }

        int id;
        using (var connection = db.Open())
        using (var transaction = connection.BeginTransaction())
        {
            id = connection.ExecuteScalar<int>(
                """
                INSERT INTO "Podcasts" ("Title", "FeedUrl", "WebsiteUrl", "Author", "Description", "Language", "ImageUrl", "Path",
                    "Monitored", "MonitorNewEpisodes", "KeepEpisodes", "Added", "LastRefresh")
                VALUES (@Title, @feedUrl, @WebsiteUrl, @Author, @Description, @Language, @ImageUrl, @folder,
                    @monitored, @monitorNew, @keep, @now, @now)
                RETURNING "Id"
                """,
                new
                {
                    feed.Title,
                    feedUrl = feedUri.AbsoluteUri,
                    feed.WebsiteUrl,
                    feed.Author,
                    feed.Description,
                    feed.Language,
                    feed.ImageUrl,
                    folder,
                    monitored = true,
                    monitorNew = request.Monitor != MonitorOption.None,
                    keep = Math.Max(0, request.KeepEpisodes),
                    now = DateTime.UtcNow,
                },
                transaction);

            var newest = feed.Episodes.Where(e => e.EnclosureUrl is not null).MaxBy(e => e.PublishDate ?? DateTime.MinValue)?.Guid;
            foreach (var episode in feed.Episodes)
            {
                var monitored = request.Monitor switch
                {
                    MonitorOption.All => true,
                    MonitorOption.Latest => episode.Guid == newest,
                    _ => false,
                };
                InsertEpisode(connection, transaction, id, episode, monitored);
            }

            transaction.Commit();
        }

        history.Add(HistoryEventType.Added, MediaType.Podcast, feed.Title, id, message: $"{feed.Episodes.Count} episodes in feed");
        await covers.SaveAsync(MediaType.Podcast, id, feed.ImageUrl, cancellationToken);
        logger.LogInformation("Added podcast {Title} with {Count} episodes", feed.Title, feed.Episodes.Count);
        return (Get(id), null);
    }

    public Podcast? Update(int id, UpdatePodcastRequest request)
    {
        using var connection = db.Open();
        var changed = connection.Execute(
            "UPDATE \"Podcasts\" SET \"Monitored\" = @Monitored, \"MonitorNewEpisodes\" = @MonitorNewEpisodes, \"KeepEpisodes\" = @keep WHERE \"Id\" = @id",
            new { id, request.Monitored, request.MonitorNewEpisodes, keep = Math.Max(0, request.KeepEpisodes) });
        return changed == 1 ? Get(id) : null;
    }

    public bool SetEpisodesMonitored(IReadOnlyCollection<int> episodeIds, bool monitored)
    {
        using var connection = db.Open();
        // Monitoring again gives a failed episode a fresh start.
        return connection.Execute(
            "UPDATE \"Episodes\" SET \"Monitored\" = @monitored, \"DownloadAttempts\" = 0, \"LastAttempt\" = NULL, \"DownloadError\" = NULL WHERE \"Id\" IN @episodeIds",
            new { monitored, episodeIds = episodeIds.ToArray() }) > 0;
    }

    public bool Delete(int id, bool deleteFiles)
    {
        var podcast = Get(id);
        if (podcast is null)
        {
            return false;
        }

        if (deleteFiles)
        {
            foreach (var episode in Episodes(id).Where(e => e.FilePath is not null))
            {
                DeleteFile(podcast, episode.FilePath!);
            }

            TryDeleteEmptyFolder(podcast.Path);
        }

        using (var connection = db.Open())
        {
            connection.Execute("DELETE FROM \"Podcasts\" WHERE \"Id\" = @id", new { id });
        }

        covers.Delete(MediaType.Podcast, id);
        logger.LogInformation("Deleted podcast {Title} (files deleted: {DeleteFiles})", podcast.Title, deleteFiles);
        return true;
    }

    /// <summary>Deletes an episode's file and stops monitoring it, so it is not downloaded again.</summary>
    public bool DeleteEpisodeFile(int episodeId, string reason)
    {
        var episode = GetEpisode(episodeId);
        var podcast = episode is null ? null : Get(episode.PodcastId);
        if (episode?.FilePath is null || podcast is null)
        {
            return false;
        }

        DeleteFile(podcast, episode.FilePath);
        using var connection = db.Open();
        connection.Execute(
            "UPDATE \"Episodes\" SET \"FilePath\" = NULL, \"FileSize\" = NULL, \"DownloadedAt\" = NULL, \"Monitored\" = @false WHERE \"Id\" = @episodeId",
            new { episodeId, @false = false });
        history.Add(HistoryEventType.FileDeleted, MediaType.Podcast, $"{podcast.Title} - {episode.Title}", episode.Id, podcast.Id, reason);
        return true;
    }

    public async Task RefreshAsync(int id, CancellationToken cancellationToken)
    {
        var podcast = Get(id) ?? throw new KeyNotFoundException($"Podcast {id} not found.");
        ParsedFeed feed;
        Uri feedUri;
        try
        {
            (feed, feedUri) = await FetchAsync(new Uri(podcast.FeedUrl), cancellationToken);
        }
        catch (Exception e) when (e is FeedException or HttpRequestException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var message = FriendlyError(e);
            using var connection = db.Open();
            connection.Execute("UPDATE \"Podcasts\" SET \"LastRefresh\" = @now, \"LastRefreshError\" = @message WHERE \"Id\" = @id",
                new { id, message, now = DateTime.UtcNow });
            if (podcast.LastRefreshError != message)
            {
                history.Add(HistoryEventType.RefreshFailed, MediaType.Podcast, podcast.Title, id, message: message);
            }

            logger.LogWarning("Refreshing {Title} failed: {Error}", podcast.Title, message);
            return;
        }

        var added = 0;
        using (var connection = db.Open())
        using (var transaction = connection.BeginTransaction())
        {
            var known = connection.Query<(int Id, string Guid, string? EnclosureUrl)>(
                "SELECT \"Id\", \"Guid\", \"EnclosureUrl\" FROM \"Episodes\" WHERE \"PodcastId\" = @id", new { id }, transaction).ToList();
            var byGuid = known.ToDictionary(k => k.Guid, StringComparer.Ordinal);
            var byUrl = known.Where(k => k.EnclosureUrl is not null).GroupBy(k => k.EnclosureUrl!).ToDictionary(g => g.Key, g => g.First());

            foreach (var episode in feed.Episodes)
            {
                // A changed guid with the same file URL is the same episode (feeds do get migrated).
                if (byGuid.TryGetValue(episode.Guid, out var match) ||
                    (episode.EnclosureUrl is not null && byUrl.TryGetValue(episode.EnclosureUrl, out match)))
                {
                    connection.Execute(
                        """
                        UPDATE "Episodes" SET "Guid" = @Guid, "Title" = @Title, "Description" = @Description, "PublishDate" = @PublishDate,
                            "DurationSeconds" = @DurationSeconds, "EnclosureUrl" = @EnclosureUrl, "EnclosureType" = @EnclosureType,
                            "EnclosureLength" = @EnclosureLength
                        WHERE "Id" = @id
                        """,
                        new
                        {
                            id = match.Id,
                            episode.Guid,
                            episode.Title,
                            episode.Description,
                            episode.PublishDate,
                            episode.DurationSeconds,
                            episode.EnclosureUrl,
                            episode.EnclosureType,
                            episode.EnclosureLength,
                        },
                        transaction);
                    byGuid[episode.Guid] = match;
                    continue;
                }

                InsertEpisode(connection, transaction, id, episode, podcast.MonitorNewEpisodes);
                byGuid[episode.Guid] = (0, episode.Guid, episode.EnclosureUrl);
                added++;
            }

            connection.Execute(
                """
                UPDATE "Podcasts" SET "Title" = @Title, "FeedUrl" = @feedUrl, "WebsiteUrl" = @WebsiteUrl, "Author" = @Author,
                    "Description" = @Description, "Language" = @Language, "ImageUrl" = @ImageUrl, "LastRefresh" = @now, "LastRefreshError" = NULL
                WHERE "Id" = @id
                """,
                new { id, feed.Title, feedUrl = FeedUrlAfterRefresh(podcast, feedUri), feed.WebsiteUrl, feed.Author, feed.Description, feed.Language, feed.ImageUrl, now = DateTime.UtcNow },
                transaction);
            transaction.Commit();
        }

        if (feed.ImageUrl != podcast.ImageUrl || !covers.Exists(MediaType.Podcast, id))
        {
            await covers.SaveAsync(MediaType.Podcast, id, feed.ImageUrl, cancellationToken);
        }

        ExportCover(podcast);

        if (added > 0)
        {
            logger.LogInformation("{Title}: {Count} new episodes", feed.Title, added);
        }
    }

    /// <summary>Deletes the oldest downloaded episodes beyond the podcast's KeepEpisodes setting.</summary>
    public int ApplyRetention(int id)
    {
        var podcast = Get(id);
        if (podcast is null || podcast.KeepEpisodes <= 0)
        {
            return 0;
        }

        var extra = Episodes(id).Where(e => e.FilePath is not null)
            .OrderByDescending(e => e.PublishDate ?? e.DownloadedAt)
            .Skip(podcast.KeepEpisodes)
            .ToList();
        foreach (var episode in extra)
        {
            DeleteEpisodeFile(episode.Id, $"Retention: keep the newest {podcast.KeepEpisodes}");
        }

        return extra.Count;
    }

    internal void MarkAttempt(int episodeId, string? error)
    {
        using var connection = db.Open();
        connection.Execute(
            "UPDATE \"Episodes\" SET \"DownloadAttempts\" = \"DownloadAttempts\" + 1, \"LastAttempt\" = @now, \"DownloadError\" = @error WHERE \"Id\" = @episodeId",
            new { episodeId, error, now = DateTime.UtcNow });
    }

    internal void MarkDownloaded(int episodeId, string path, long size)
    {
        using var connection = db.Open();
        connection.Execute(
            "UPDATE \"Episodes\" SET \"FilePath\" = @path, \"FileSize\" = @size, \"DownloadedAt\" = @now, \"DownloadError\" = NULL, \"DownloadAttempts\" = 0 WHERE \"Id\" = @episodeId",
            new { episodeId, path, size, now = DateTime.UtcNow });
    }

    private async Task<(ParsedFeed Feed, Uri FinalUri)> FetchAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(FeedTimeout);

        using var result = await http.GetAsync(uri, timeout.Token);
        var status = (int)result.Response.StatusCode;
        if (status == 429)
        {
            throw new HttpRequestException("The feed server is rate limiting Pagearr (HTTP 429). It will be retried at the next refresh.");
        }

        if (status is < 200 or >= 300)
        {
            throw new HttpRequestException($"The feed server answered HTTP {status}.");
        }

        var bytes = await ExternalHttp.ReadLimitedAsync(result.Response, MaxFeedBytes, timeout.Token);
        using var stream = new MemoryStream(bytes);
        var feed = FeedParser.Parse(stream);
        return (feed, result.MovedTo ?? uri);
    }

    private string FeedUrlAfterRefresh(Podcast podcast, Uri fetched)
    {
        // Follow permanent redirects; itunes:new-feed-url is not followed blindly, only logged.
        var url = fetched.AbsoluteUri;
        if (url != podcast.FeedUrl && FindByFeedUrl(url) is null)
        {
            logger.LogInformation("{Title}: feed moved permanently to {Url}", podcast.Title, url);
            return url;
        }

        return podcast.FeedUrl;
    }

    private Podcast? FindByFeedUrl(string url) => All().FirstOrDefault(p => string.Equals(p.FeedUrl, url, StringComparison.OrdinalIgnoreCase));

    private static void InsertEpisode(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction, int podcastId, ParsedEpisode episode, bool monitored)
    {
        connection.Execute(
            """
            INSERT INTO "Episodes" ("PodcastId", "Guid", "Title", "Description", "PublishDate", "DurationSeconds",
                "EnclosureUrl", "EnclosureType", "EnclosureLength", "Monitored", "DownloadAttempts")
            VALUES (@podcastId, @Guid, @Title, @Description, @PublishDate, @DurationSeconds,
                @EnclosureUrl, @EnclosureType, @EnclosureLength, @monitored, 0)
            """,
            new
            {
                podcastId,
                episode.Guid,
                episode.Title,
                episode.Description,
                episode.PublishDate,
                episode.DurationSeconds,
                episode.EnclosureUrl,
                episode.EnclosureType,
                episode.EnclosureLength,
                monitored = monitored && episode.EnclosureUrl is not null,
            },
            transaction);
    }

    private void DeleteFile(Podcast podcast, string path)
    {
        try
        {
            // Only ever delete inside the podcast's own folder.
            var full = FileNames.Inside(podcast.Path, System.IO.Path.GetRelativePath(podcast.Path, path));
            recycleBin.Delete(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogWarning("Could not delete {Path}: {Error}", path, e.Message);
        }
    }

    /// <summary>
    /// Copies the cached cover art into the podcast folder as cover.jpg (or .png, ...), so media servers
    /// such as Audiobookshelf and Plex show it. Only when the folder exists, so nothing is created early.
    /// </summary>
    public void ExportCover(Podcast podcast)
    {
        if (covers.Find(MediaType.Podcast, podcast.Id) is not { } source || !Directory.Exists(podcast.Path))
        {
            return;
        }

        var target = System.IO.Path.Combine(podcast.Path, "cover" + System.IO.Path.GetExtension(source));
        try
        {
            if (!File.Exists(target) || File.GetLastWriteTimeUtc(source) > File.GetLastWriteTimeUtc(target))
            {
                File.Copy(source, target, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not copy cover art to {Path}: {Error}", target, e.Message);
        }
    }

    private static bool IsCoverFile(string path) =>
        File.Exists(path) && System.IO.Path.GetFileNameWithoutExtension(path).Equals("cover", StringComparison.OrdinalIgnoreCase)
        && MediaCoverService.ContentTypes.ContainsKey(System.IO.Path.GetExtension(path).ToLowerInvariant());

    private static void TryDeleteEmptyFolder(string path)
    {
        try
        {
            // The exported cover alone does not keep the folder.
            if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).All(IsCoverFile))
            {
                foreach (var cover in Directory.EnumerateFiles(path))
                {
                    File.Delete(cover);
                }

                Directory.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static string FriendlyError(Exception e) => e switch
    {
        FeedException => e.Message,
        OperationCanceledException => "The feed did not answer within 60 seconds.",
        HttpRequestException { InnerException: System.Net.Sockets.SocketException } => $"Could not connect: {e.Message}", // with the host: often a redirect to a blocked tracker
        _ => e.Message,
    };

    private static Podcast Utc(Podcast p) => p with
    {
        Added = DateTime.SpecifyKind(p.Added, DateTimeKind.Utc),
        LastRefresh = p.LastRefresh is { } r ? DateTime.SpecifyKind(r, DateTimeKind.Utc) : null,
        LatestEpisode = p.LatestEpisode is { } l ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : null,
    };

    private static Episode Utc(Episode e) => e with
    {
        PublishDate = e.PublishDate is { } p ? DateTime.SpecifyKind(p, DateTimeKind.Utc) : null,
        DownloadedAt = e.DownloadedAt is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null,
        LastAttempt = e.LastAttempt is { } a ? DateTime.SpecifyKind(a, DateTimeKind.Utc) : null,
    };
}
