using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Metadata;

public sealed class OpenLibrarySettings : IProviderSettings
{
    [Field(0, "Base URL", Type = FieldType.Url, Advanced = true)]
    public string BaseUrl { get; set; } = "https://openlibrary.org";

    [Field(1, "Language", HelpText = "Prefer books in this language, ISO 639-2 like 'eng' or 'nor'; empty = any")]
    public string? Language { get; set; }
}

public sealed partial class OpenLibrary(IHttpClientFactory http) : Provider<OpenLibrarySettings>, IMetadataProvider
{
    private const string Prefix = "openlibrary:";
    private const string Source = "Open Library";

    public override ProviderKind Kind => ProviderKind.Metadata;

    public override string DisplayName => "Open Library";

    public override string? InfoLink => "https://openlibrary.org";

    public async Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        var s = (OpenLibrarySettings)settings;
        var isbn = term.Replace("-", "").Replace(" ", "");
        var q = IsbnRegex().IsMatch(isbn) ? "isbn:" + isbn : term;
        var url = $"{Base(s)}/search.json?q={Uri.EscapeDataString(q)}&fields=key,title,subtitle,author_name,author_key,first_publish_year,isbn,cover_i,language,series&limit=25";
        if (!string.IsNullOrWhiteSpace(s.Language))
        {
            url += "&language=" + Uri.EscapeDataString(s.Language);
        }

        var json = await GetJsonAsync(url, cancellationToken) ?? throw new HttpRequestException("Open Library returned 404");
        var result = new List<BookMetadata>();
        foreach (var doc in json["docs"]?.AsArray() ?? [])
        {
            var key = doc?["key"]?.GetValue<string>();
            var title = doc?["title"]?.GetValue<string>();
            if (doc is null || key is null || title is null)
            {
                continue;
            }

            var subtitle = doc["subtitle"]?.GetValue<string>();
            var names = Strings(doc["author_name"]);
            var keys = Strings(doc["author_key"]);
            var isbns = Strings(doc["isbn"]);
            var cover = doc["cover_i"]?.GetValue<long>();
            result.Add(new BookMetadata(
                Prefix + key.Replace("/works/", ""),
                string.IsNullOrWhiteSpace(subtitle) ? title : $"{title}: {subtitle}",
                [.. keys.Zip(names, (k, n) => new AuthorMetadata(Prefix + k, n))],
                doc["first_publish_year"]?.GetValue<int>(),
                [.. isbns.Where(i => i.Length == 13).Concat(isbns.Where(i => i.Length != 13)).Take(10)],
                null,
                cover is null ? null : $"https://covers.openlibrary.org/b/id/{cover}-L.jpg",
                Strings(doc["language"]).FirstOrDefault(),
                Strings(doc["series"]).FirstOrDefault(),
                Source));
        }

        return result;
    }

    public string? AuthorPrefix => Prefix;

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken)
    {
        if (!foreignId.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var baseUrl = Base((OpenLibrarySettings)settings);
        var id = foreignId[Prefix.Length..];
        var work = await RecordAsync(baseUrl, "/works/" + Uri.EscapeDataString(id), cancellationToken);
        if (work?["title"] is null)
        {
            return null;
        }

        // A merged work has a new id, and its editions are only listed there.
        id = work["key"]?.GetValue<string>().Replace("/works/", "") ?? id;

        var description = work["description"] is JsonValue v && v.TryGetValue<string>(out var str) ? str : work["description"]?["value"]?.GetValue<string>();
        var authors = new List<AuthorMetadata>();
        foreach (var a in (work["authors"]?.AsArray() ?? []).Take(3))
        {
            var authorKey = a?["author"]?["key"]?.GetValue<string>()?.Replace("/authors/", "");
            if (authorKey is null)
            {
                continue;
            }

            var author = await RecordAsync(baseUrl, "/authors/" + Uri.EscapeDataString(authorKey), cancellationToken);
            if (author?["name"]?.GetValue<string>() is { } name)
            {
                authorKey = author["key"]?.GetValue<string>().Replace("/authors/", "") ?? authorKey;
                authors.Add(new AuthorMetadata(Prefix + authorKey, name));
            }
        }

        var editions = (await GetJsonAsync($"{baseUrl}/works/{Uri.EscapeDataString(id)}/editions.json?limit=200", cancellationToken))?["entries"]?.AsArray() ?? [];
        var isbns = editions.SelectMany(e => Strings(e?["isbn_13"])).Concat(editions.SelectMany(e => Strings(e?["isbn_10"]))).Distinct().Take(10).ToList();
        // The language most editions are in, not whichever edition Open Library lists first (gave "spa" for Sapiens).
        var language = editions.Select(EditionLanguage)
            .Where(l => l is not null).GroupBy(l => l).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var cover = work["covers"]?.AsArray().FirstOrDefault()?.GetValue<long>();
        // The work's cover can come from a translation (a Spanish one for Red Rising); prefer one in the book's language.
        // Many editions have no language, and then only the title tells.
        var title = work["title"]?.GetValue<string>() ?? id;
        var coverEdition = editions.FirstOrDefault(e => cover is > 0 && EditionCovers(e).Contains(cover.Value));
        if (coverEdition is null || (EditionLanguage(coverEdition) is { } l ? l != language : coverEdition["title"]?.GetValue<string>().Contains(title, StringComparison.OrdinalIgnoreCase) != true))
        {
            cover = editions.Where(e => EditionLanguage(e) == language && language is not null).SelectMany(EditionCovers).FirstOrDefault() is > 0 and var better ? better : cover;
        }

        var year = YearRegex().Match(work["first_publish_date"]?.GetValue<string>() ?? "");
        if (!year.Success)
        {
            // Many works have no first_publish_date; the oldest edition is the best guess.
            year = editions.Select(e => YearRegex().Match(e?["publish_date"]?.GetValue<string>() ?? "")).Where(m => m.Success).MinBy(m => m.Value) ?? year;
        }
        int? firstYear = year.Success ? int.Parse(year.Value, System.Globalization.CultureInfo.InvariantCulture) : null;
        return new BookMetadata(
            Prefix + id,
            title,
            authors,
            firstYear,
            isbns,
            description,
            cover is null or < 0 ? null : $"https://covers.openlibrary.org/b/id/{cover}-L.jpg",
            language,
            await SeriesAsync(baseUrl, id, cancellationToken),
            Source)
        {
            AlternateTitles = ReleaseTitle.Alternates(title, editions.Where(e => language is not null && EditionLanguage(e) == language).Select(e => e?["title"]?.GetValue<string>()).OfType<string>()),
            ReleaseDate = editions.Select(e => Day(e?["publish_date"]?.GetValue<string>())).Append(Day(work["first_publish_date"]?.GetValue<string>())).Where(d => d is not null && d.Value.Year == firstYear).Min(),
        };
    }

    /// <summary>Editions write dates in many ways, and most only give a year. 1 January nearly always means that too.</summary>
    private static DateOnly? Day(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), ["MMMM d, yyyy", "MMM d, yyyy", "MMM dd, yyyy", "d MMMM yyyy", "d MMM yyyy", "yyyy-MM-dd"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) && day.DayOfYear > 1 ? day : null;

    private static string? EditionLanguage(JsonNode? edition) =>
        edition?["languages"]?.AsArray().FirstOrDefault()?["key"]?.GetValue<string>()?.Replace("/languages/", "");

    /// <summary>Open Library writes -1 where a cover was removed.</summary>
    private static IEnumerable<long> EditionCovers(JsonNode? edition) =>
        (edition?["covers"]?.AsArray() ?? []).Select(c => c?.GetValue<long>() ?? 0).Where(c => c > 0);

    public async Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken)
    {
        var s = (OpenLibrarySettings)settings;
        if (source == WorkSource.List)
        {
            return ListPath(id) is { } path ? await ListAsync(Base(s), path, cancellationToken) : null;
        }

        if (source == WorkSource.Author && !id.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var authorKey = source == WorkSource.Author ? id[Prefix.Length..] : null;
        var filter = authorKey is not null ? $"author_key={Uri.EscapeDataString(authorKey)}" : $"q={Uri.EscapeDataString($"series_name:\"{id.Replace("\"", string.Empty)}\"")}";
        var url = $"{Base(s)}/search.json?{filter}&fields=key,title,author_name,author_key,first_publish_year,language,series_name,series_position,edition_count&limit=1000";
        var json = await GetJsonAsync(url, cancellationToken) ?? throw new HttpRequestException("Open Library returned 404");
        var language = string.IsNullOrWhiteSpace(s.Language) ? "eng" : s.Language;
        var works = new List<(BookMetadata Work, int Editions)>();
        foreach (var doc in json["docs"]?.AsArray() ?? [])
        {
            if (doc?["key"]?.GetValue<string>() is not { } key || doc["title"]?.GetValue<string>() is not { } title)
            {
                continue;
            }

            var keys = Strings(doc["author_key"]);
            var names = Strings(doc["author_name"]);
            var series = Strings(doc["series_name"]);
            var year = doc["first_publish_year"]?.GetValue<int>();
            var editions = doc["edition_count"]?.GetValue<int>() ?? 0;
            // Anyone can add a record. Real books have several editions or belong to a series; a new book has at least its language.
            var established = editions >= 3 || series.Count > 0
                || (year >= DateTime.UtcNow.Year - 1 && keys.Count == 1 && editions > 0 && Strings(doc["language"]).Contains(language));
            var wanted = authorKey is not null ? keys.FirstOrDefault() == authorKey : series.Contains(id, StringComparer.OrdinalIgnoreCase);
            if (!established || !wanted || title.Contains(" / ", StringComparison.Ordinal) || title.StartsWith("__", StringComparison.Ordinal))
            {
                continue;
            }

            var position = authorKey is null ? Position(doc, series, id) : null;
            if (position is not null && SeveralRegex().IsMatch(position))
            {
                continue; // a box set: "1-7"
            }

            works.Add((new BookMetadata(Prefix + key.Replace("/works/", ""), title, [.. keys.Zip(names, (k, n) => new AuthorMetadata(Prefix + k, n))],
                year, [], null, null, null, series.FirstOrDefault(), Source)
            { SeriesPosition = position }, editions));
        }

        if (authorKey is null && works.Count == 0)
        {
            return null; // another provider may know the series
        }

        // The same book is often registered more than once; the record with most editions is the real one.
        return [.. works.GroupBy(w => w.Work.Title.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(w => w.Editions).Work).OrderBy(w => w.Year ?? int.MaxValue).ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)];
    }

    [GeneratedRegex(@"\d\s*[-–,&]\s*\d")]
    private static partial Regex SeveralRegex();

    /// <summary>A book can be in several series; the positions are in the same order as the names.</summary>
    private static string? Position(JsonNode doc, IReadOnlyList<string> series, string name)
    {
        var positions = Strings(doc["series_position"]);
        return positions.Count == series.Count && positions[series.ToList().FindIndex(s => s.Equals(name, StringComparison.OrdinalIgnoreCase))].Trim() is { Length: > 0 } position ? position : null;
    }

    /// <summary>The part of an Open Library address that names a public reading list, or null.</summary>
    public static string? ListPath(string address) => ListRegex().Match(address) is { Success: true } m ? m.Groups["path"].Value : null;

    private async Task<IReadOnlyList<BookMetadata>> ListAsync(string baseUrl, string path, CancellationToken cancellationToken)
    {
        const string notFound = "The list was not found. It must be public.";
        var works = new List<BookMetadata>();
        if (!path.Contains("/books/", StringComparison.Ordinal))
        {
            // The raw list, as /seeds.json fails for many lists. It holds works and single editions, next to authors and subjects.
            var list = await GetJsonAsync($"{baseUrl}{path}.json?_raw=true", cancellationToken) ?? throw new HttpRequestException(notFound);
            var keys = (list["seeds"]?.AsArray() ?? []).OfType<JsonObject>().Select(seed => (seed["key"] ?? seed["thing"]?["key"])?.GetValue<string>()).OfType<string>().ToList();
            foreach (var chunk in keys.Select(key => SeedRegex().Match(key)).Where(m => m.Success).Select(m => m.Value).Distinct().Chunk(50))
            {
                var query = string.Join(" OR ", chunk.Select(key => key.StartsWith("/works/", StringComparison.Ordinal) ? $"key:\"{key}\"" : $"edition_key:{key["/books/".Length..]}"));
                var json = await GetJsonAsync($"{baseUrl}/search.json?q={Uri.EscapeDataString(query)}&fields=key,title,author_key,author_name&limit=100", cancellationToken);
                works.AddRange((json?["docs"]?.AsArray() ?? []).Select(doc => ListWork(doc, "author_key", "author_name")).OfType<BookMetadata>());
            }

            return [.. works.DistinctBy(w => w.ForeignId)];
        }

        // ponytail: reads at most 1000 books of a reading log, raise it when someone has a longer one.
        const int pageSize = 100;
        for (var page = 1; page <= 10; page++)
        {
            var json = await GetJsonAsync($"{baseUrl}{path}.json?limit={pageSize}&page={page}", cancellationToken) ?? throw new HttpRequestException(notFound);
            var entries = json["reading_log_entries"]?.AsArray() ?? [];
            works.AddRange(entries.Select(entry => ListWork(entry?["work"], "author_keys", "author_names")).OfType<BookMetadata>());
            if (entries.Count < pageSize)
            {
                break;
            }
        }

        return works;
    }

    private static BookMetadata? ListWork(JsonNode? work, string authorKeys, string authorNames) =>
        work?["key"]?.GetValue<string>() is { } key && work["title"]?.GetValue<string>() is { } title
            ? new BookMetadata(
                Prefix + key.Replace("/works/", ""),
                title,
                [.. Strings(work[authorKeys]).Zip(Strings(work[authorNames]), (k, n) => new AuthorMetadata(Prefix + k.Replace("/authors/", ""), n))],
                null, [], null, null, null, null, Source)
            : null;

    private async Task<string?> SeriesAsync(string baseUrl, string id, CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetJsonAsync($"{baseUrl}/search.json?q={Uri.EscapeDataString($"key:\"/works/{id}\"")}&fields=key,series_name&limit=1", cancellationToken);
            return Strings(json?["docs"]?.AsArray().FirstOrDefault()?["series_name"]).FirstOrDefault();
        }
        catch (HttpRequestException)
        {
            return null; // nice to have; the book itself was found
        }
    }

    protected override async Task<string?> TestAsync(OpenLibrarySettings settings, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync($"{Base(settings)}/search.json?q=the+hobbit&limit=1&fields=key", cancellationToken);
        return json?["numFound"] is null ? "Unexpected response from Open Library." : null;
    }

    [GeneratedRegex(@"^(\d{9}[\dXx]|\d{13})$")]
    private static partial Regex IsbnRegex();

    [GeneratedRegex(@"^https?://(www\.)?openlibrary\.org(?<path>/people/[\w-]+/(books/(want-to-read|currently-reading|already-read)|lists/OL\d+L))(/|\?|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ListRegex();

    [GeneratedRegex(@"^/(works/OL\d+W|books/OL\d+M)$")]
    private static partial Regex SeedRegex();

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex YearRegex();

    private static string Base(OpenLibrarySettings s) => s.BaseUrl.TrimEnd('/');

    private static List<string> Strings(JsonNode? node) =>
        [.. (node as JsonArray ?? []).Select(n => n?.GetValue<string>()).OfType<string>()];

    /// <summary>A work or author. When two are merged, the old one is answered with where to find the other.</summary>
    private async Task<JsonNode?> RecordAsync(string baseUrl, string path, CancellationToken cancellationToken)
    {
        var record = await GetJsonAsync($"{baseUrl}{path}.json", cancellationToken);
        for (var i = 0; i < 3 && record?["type"]?["key"]?.GetValue<string>() == "/type/redirect"; i++)
        {
            record = record["location"]?.GetValue<string>() is { } location && RecordRegex().IsMatch(location)
                ? await GetJsonAsync($"{baseUrl}{location}.json", cancellationToken)
                : null;
        }

        return record;
    }

    [GeneratedRegex(@"^/(works/OL\d+W|authors/OL\d+A)$")]
    private static partial Regex RecordRegex();

    /// <summary>Null on 404; throws on other failures.</summary>
    private async Task<JsonNode?> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await http.CreateClient(ProviderHttp.ClientName).GetAsync(url, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Open Library returned {(int)response.StatusCode}");
        }

        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }
}
