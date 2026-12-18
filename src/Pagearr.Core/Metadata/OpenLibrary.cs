using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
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

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken)
    {
        if (!foreignId.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var baseUrl = Base((OpenLibrarySettings)settings);
        var id = foreignId[Prefix.Length..];
        var work = await GetJsonAsync($"{baseUrl}/works/{Uri.EscapeDataString(id)}.json", cancellationToken);
        if (work is null)
        {
            return null;
        }

        var description = work["description"] is JsonValue v && v.TryGetValue<string>(out var str) ? str : work["description"]?["value"]?.GetValue<string>();
        var authors = new List<AuthorMetadata>();
        foreach (var a in (work["authors"]?.AsArray() ?? []).Take(3))
        {
            var authorKey = a?["author"]?["key"]?.GetValue<string>()?.Replace("/authors/", "");
            if (authorKey is null)
            {
                continue;
            }

            var author = await GetJsonAsync($"{baseUrl}/authors/{Uri.EscapeDataString(authorKey)}.json", cancellationToken);
            if (author?["name"]?.GetValue<string>() is { } name)
            {
                authors.Add(new AuthorMetadata(Prefix + authorKey, name));
            }
        }

        var editions = (await GetJsonAsync($"{baseUrl}/works/{Uri.EscapeDataString(id)}/editions.json?limit=50", cancellationToken))?["entries"]?.AsArray() ?? [];
        var isbns = editions.SelectMany(e => Strings(e?["isbn_13"])).Concat(editions.SelectMany(e => Strings(e?["isbn_10"]))).Distinct().Take(10).ToList();
        // The language most editions are in, not whichever edition Open Library lists first (gave "spa" for Sapiens).
        var language = editions.Select(e => e?["languages"]?.AsArray().FirstOrDefault()?["key"]?.GetValue<string>()?.Replace("/languages/", ""))
            .Where(l => l is not null).GroupBy(l => l).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var cover = work["covers"]?.AsArray().FirstOrDefault()?.GetValue<long>();
        var year = YearRegex().Match(work["first_publish_date"]?.GetValue<string>() ?? "");
        if (!year.Success)
        {
            // Many works have no first_publish_date; the oldest edition is the best guess.
            year = editions.Select(e => YearRegex().Match(e?["publish_date"]?.GetValue<string>() ?? "")).Where(m => m.Success).MinBy(m => m.Value) ?? year;
        }
        return new BookMetadata(
            foreignId,
            work["title"]?.GetValue<string>() ?? id,
            authors,
            year.Success ? int.Parse(year.Value, System.Globalization.CultureInfo.InvariantCulture) : null,
            isbns,
            description,
            cover is null or < 0 ? null : $"https://covers.openlibrary.org/b/id/{cover}-L.jpg",
            language,
            null,
            Source);
    }

    protected override async Task<string?> TestAsync(OpenLibrarySettings settings, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync($"{Base(settings)}/search.json?q=the+hobbit&limit=1&fields=key", cancellationToken);
        return json?["numFound"] is null ? "Unexpected response from Open Library." : null;
    }

    [GeneratedRegex(@"^(\d{9}[\dXx]|\d{13})$")]
    private static partial Regex IsbnRegex();

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex YearRegex();

    private static string Base(OpenLibrarySettings s) => s.BaseUrl.TrimEnd('/');

    private static List<string> Strings(JsonNode? node) =>
        [.. (node as JsonArray ?? []).Select(n => n?.GetValue<string>()).OfType<string>()];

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
