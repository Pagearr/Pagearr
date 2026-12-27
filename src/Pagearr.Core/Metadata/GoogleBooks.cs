using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Metadata;

public sealed class GoogleBooksSettings : IProviderSettings
{
    [Field(0, "API Key", Type = FieldType.Password, Required = true, HelpText = "Free from console.cloud.google.com: turn on the Books API and create an API key.")]
    public string ApiKey { get; set; } = string.Empty;

    [Field(1, "Language", HelpText = "Optional. Two-letter code, like 'en' or 'no', to only find books in that language.")]
    public string Language { get; set; } = string.Empty;
}

/// <summary>Book search in Google Books. It knows editions, not authors or series, so nothing can be followed here.</summary>
public sealed partial class GoogleBooks(IHttpClientFactory http) : Provider<GoogleBooksSettings>, IMetadataProvider
{
    private const string Prefix = "googlebooks:";

    public override ProviderKind Kind => ProviderKind.Metadata;

    public override string DisplayName => "Google Books";

    public override string? InfoLink => "https://books.google.com";

    public async Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        var s = (GoogleBooksSettings)settings;
        var isbn = term.Replace("-", "").Replace(" ", "");
        var query = IsbnRegex().IsMatch(isbn) ? "isbn:" + isbn : term;
        var language = s.Language.Trim().Length > 0 ? "&langRestrict=" + Uri.EscapeDataString(s.Language.Trim()) : string.Empty;
        var json = await GetJsonAsync(s, $"?printType=books&maxResults=40&q={Uri.EscapeDataString(query)}{language}", cancellationToken);
        // One edition of each book: the first is the most relevant.
        return [.. (json?["items"]?.AsArray() ?? []).Select(Book).OfType<BookMetadata>().DistinctBy(b => string.Join(' ', ReleaseTitle.Words($"{b.Title.Split(':')[0]} {b.Authors.FirstOrDefault()?.Name}")))];
    }

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken) =>
        foreignId.StartsWith(Prefix, StringComparison.Ordinal)
            ? Book(await GetJsonAsync((GoogleBooksSettings)settings, $"/{Uri.EscapeDataString(foreignId[Prefix.Length..])}?", cancellationToken))
            : null;

    public Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BookMetadata>?>(null);

    protected override async Task<string?> TestAsync(GoogleBooksSettings settings, CancellationToken cancellationToken) =>
        (await SearchAsync(settings, "hobbit", MediaType.Book, cancellationToken)).Count == 0 ? "Google Books found nothing. Check the language." : null;

    private static BookMetadata? Book(JsonNode? item)
    {
        var info = item?["volumeInfo"];
        if (item?["id"]?.GetValue<string>() is not { } id || info?["title"]?.GetValue<string>() is not { } title)
        {
            return null;
        }

        var subtitle = info["subtitle"]?.GetValue<string>();
        var published = info["publishedDate"]?.GetValue<string>() ?? string.Empty;
        var isbns = (info["industryIdentifiers"]?.AsArray() ?? [])
            .Where(i => i?["type"]?.GetValue<string>() is "ISBN_13" or "ISBN_10")
            .OrderByDescending(i => i!["type"]!.GetValue<string>(), StringComparer.Ordinal)
            .Select(i => i!["identifier"]!.GetValue<string>());
        return new BookMetadata(
            Prefix + id,
            string.IsNullOrWhiteSpace(subtitle) ? title : $"{title}: {subtitle}",
            // No author ids here, so the name is the id.
            [.. (info["authors"]?.AsArray() ?? []).Select(a => a!.GetValue<string>()).Select(a => new AuthorMetadata(Prefix + a, a))],
            published.Length >= 4 && int.TryParse(published[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : null,
            [.. isbns],
            FeedParser.Plain(info["description"]?.GetValue<string>()),
            info["imageLinks"]?["thumbnail"]?.GetValue<string>().Replace("http://", "https://", StringComparison.Ordinal).Replace("&edge=curl", string.Empty, StringComparison.Ordinal),
            Language(info["language"]?.GetValue<string>()),
            null,
            "Google Books")
        {
            ReleaseDate = DateOnly.TryParseExact(published, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.DayOfYear > 1 ? day : null,
        };
    }

    /// <summary>"en" as "eng", the form the other sources use.</summary>
    private static string? Language(string? code)
    {
        try
        {
            return string.IsNullOrEmpty(code) ? null : code is "no" or "nb" or "nn" ? "nor" : CultureInfo.GetCultureInfo(code).ThreeLetterISOLanguageName;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private async Task<JsonNode?> GetJsonAsync(GoogleBooksSettings settings, string path, CancellationToken cancellationToken)
    {
        using var response = await http.CreateClient(ProviderHttp.ClientName).GetAsync($"https://www.googleapis.com/books/v1/volumes{path}&key={Uri.EscapeDataString(settings.ApiKey.Trim())}", cancellationToken);
        return response.StatusCode switch
        {
            HttpStatusCode.OK => JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)),
            HttpStatusCode.NotFound => null,
            HttpStatusCode.BadRequest or HttpStatusCode.Forbidden => throw new HttpRequestException("Google Books did not accept the API key. Check that the Books API is turned on for it."),
            HttpStatusCode.TooManyRequests => throw new HttpRequestException("The daily quota of the Google Books API key is used up."),
            _ => throw new HttpRequestException($"Google Books returned {(int)response.StatusCode}"),
        };
    }

    [GeneratedRegex(@"^(\d{9}[\dXx]|\d{13})$")]
    private static partial Regex IsbnRegex();
}
