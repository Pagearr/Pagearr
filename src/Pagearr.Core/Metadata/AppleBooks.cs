using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Metadata;

public sealed class AppleBooksSettings : IProviderSettings
{
    [Field(0, "Country", HelpText = "Two-letter code of the store to search, like 'us', 'gb' or 'no'. Decides which books and languages are found.")]
    public string Country { get; set; } = "us";
}

/// <summary>Books and audiobooks from Apple's public search API and charts. It has exact release dates, but no series pages.</summary>
public sealed partial class AppleBooks(IHttpClientFactory http) : Provider<AppleBooksSettings>, IMetadataProvider
{
    private const string Prefix = "apple:";
    private const string Source = "Apple Books";
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(10);

    /// <summary>Apple allows about 20 calls a minute. A book is nearly always looked up right after the search or chart it was in.</summary>
    private readonly ConcurrentDictionary<string, (DateTime Expires, BookMetadata Book)> _recent = new();

    public override ProviderKind Kind => ProviderKind.Metadata;

    public override string DisplayName => "Apple Books";

    public override string? InfoLink => "https://books.apple.com";

    public async Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        var country = Country((AppleBooksSettings)settings);
        var isbn = term.Replace("-", "").Replace(" ", "");
        return IsbnRegex().IsMatch(isbn)
            ? await LoadAsync($"lookup?isbn={isbn}", country, cancellationToken)
            : await LoadAsync($"search?media={(mediaType == MediaType.Audiobook ? "audiobook" : "ebook")}&limit=25&term={Uri.EscapeDataString(term)}", country, cancellationToken);
    }

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken)
    {
        if (IdRegex().Match(foreignId) is not { Success: true } id)
        {
            return null;
        }

        return _recent.TryGetValue(foreignId, out var known) && known.Expires > DateTime.UtcNow
            ? known.Book
            : (await LoadAsync($"lookup?id={id.Groups["id"].Value}", id.Groups["country"].Value, cancellationToken)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken)
    {
        // An author page mixes translations without saying which language they are in, so authors are left to other sources.
        if (source != WorkSource.List || ChartRegex().Match(id) is not { Success: true } chart)
        {
            return null;
        }

        var ids = ((await GetJsonAsync(id, cancellationToken))["feed"]?["results"]?.AsArray() ?? [])
            .Select(r => r?["id"]?.GetValue<string>()).OfType<string>().Where(i => i.All(char.IsAsciiDigit)).ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var books = (await LoadAsync($"lookup?id={string.Join(',', ids)}", chart.Groups["country"].Value, cancellationToken)).ToDictionary(b => b.ForeignId.Split(':')[^1]);
        return [.. ids.Select(books.GetValueOrDefault).OfType<BookMetadata>()];
    }

    /// <summary>Whether the address is one of Apple's charts of books or audiobooks.</summary>
    public static bool IsChart(string address) => ChartRegex().IsMatch(address);

    protected override async Task<string?> TestAsync(AppleBooksSettings settings, CancellationToken cancellationToken) =>
        !CountryRegex().IsMatch(Country(settings)) ? "Enter a two-letter country code."
        : (await LoadAsync("search?media=ebook&limit=1&term=hobbit", Country(settings), cancellationToken)).Count == 0 ? "Apple Books found nothing in this country." : null;

    private static string Country(AppleBooksSettings settings) => string.IsNullOrWhiteSpace(settings.Country) ? "us" : settings.Country.Trim().ToLowerInvariant();

    private async Task<IReadOnlyList<BookMetadata>> LoadAsync(string query, string country, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync($"https://itunes.apple.com/{query}&country={Uri.EscapeDataString(country)}", cancellationToken);
        var now = DateTime.UtcNow;
        foreach (var old in _recent.Where(r => r.Value.Expires <= now))
        {
            _recent.TryRemove(old.Key, out _);
        }

        var books = (json["results"]?.AsArray() ?? []).Select(r => Book(r, country)).OfType<BookMetadata>().DistinctBy(b => b.ForeignId).ToList();
        foreach (var book in books)
        {
            _recent[book.ForeignId] = (now + CacheTime, book);
        }

        return books;
    }

    private static BookMetadata? Book(JsonNode? item, string country)
    {
        // An ebook has trackId and trackName, an audiobook collectionId and collectionName.
        var audio = item?["wrapperType"]?.GetValue<string>() == "audiobook";
        if ((!audio && item?["kind"]?.GetValue<string>() != "ebook")
            || item![audio ? "collectionId" : "trackId"]?.GetValue<long>() is not { } id
            || item[audio ? "collectionName" : "trackName"]?.GetValue<string>() is not { } name)
        {
            return null;
        }

        var (title, series) = Title(name);
        var artist = item["artistName"]?.GetValue<string>();
        var cover = item["artworkUrl100"]?.GetValue<string>();
        var released = DateTime.TryParse(item["releaseDate"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? DateOnly.FromDateTime(date)
            : (DateOnly?)null;
        return new BookMetadata(
            $"{Prefix}{country}:{id}",
            title,
            artist is null ? [] : [.. Authors(artist, item)],
            released?.Year,
            IsbnInCover().Match(cover ?? string.Empty) is { Success: true } isbn ? [isbn.Value] : [],
            FeedParser.Plain(item["description"]?.GetValue<string>()),
            cover?.Replace("/100x100bb.", "/600x600bb.", StringComparison.Ordinal),
            null,
            series,
            Source)
        {
            ReleaseDate = released,
        };
    }

    private static IEnumerable<AuthorMetadata> Authors(string artist, JsonNode item)
    {
        var ids = item["artistIds"]?.AsArray().Select(i => i!.GetValue<long>()).ToList() ?? [];
        var names = artist.Split([", ", " & "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (ids.Count == names.Length)
        {
            return ids.Zip(names, (id, name) => new AuthorMetadata(Prefix + id, name));
        }

        // Without an id for each name, only the first one can be told apart ("Martin Luther King, Jr." is one person).
        return [new AuthorMetadata(item["artistId"]?.GetValue<long>() is { } first ? Prefix + first : string.Empty, artist.Split(" & ")[0])];
    }

    /// <summary>"Iron Gold: Red Rising, Book 4 (Unabridged)" is the book "Iron Gold" in the series "Red Rising".</summary>
    public static (string Title, string? Series) Title(string name)
    {
        var title = SuffixRegex().Replace(name, string.Empty).Trim();
        return SeriesRegex().Match(title) is { Success: true } m ? (m.Groups["title"].Value, m.Groups["series"].Value) : (title, null);
    }

    private async Task<JsonNode> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await http.CreateClient(ProviderHttp.ClientName).GetAsync(url, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException("Apple Books is rate limiting Pagearr. Try again in a minute.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Apple Books returned {(int)response.StatusCode}");
        }

        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)) ?? throw new HttpRequestException("Apple Books returned an empty answer");
    }

    [GeneratedRegex(@"^(\d{9}[\dXx]|\d{13})$")]
    private static partial Regex IsbnRegex();

    [GeneratedRegex(@"(?<=/)97[89]\d{10}(?=\.)")]
    private static partial Regex IsbnInCover();

    [GeneratedRegex(@"^[a-z]{2}$")]
    private static partial Regex CountryRegex();

    [GeneratedRegex(@"^apple:(?<country>[a-z]{2}):(?<id>\d+)$")]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"^https://rss\.marketingtools\.apple\.com/api/v2/(?<country>[a-z]{2})/(books/top-(paid|free)/\d{1,3}/books|audio-books/top/\d{1,3}/audio-books)\.json$")]
    private static partial Regex ChartRegex();

    [GeneratedRegex(@"(\s*(\([^()]+\)|: a novel|: (reese's|oprah's|a read with jenna) book club( pick)?))+$", RegexOptions.IgnoreCase)]
    private static partial Regex SuffixRegex();

    [GeneratedRegex(@"^(?<title>.+?): (?<series>[^:]+?), Book \d+(\.\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesRegex();
}
