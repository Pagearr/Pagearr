using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Metadata;

public sealed class AudibleSettings : IProviderSettings
{
    [Field(0, "Store", Type = FieldType.Select, SelectOptions = ["us:United States", "uk:United Kingdom", "de:Germany", "fr:France", "es:Spain", "it:Italy", "ca:Canada", "au:Australia", "in:India", "jp:Japan"],
        HelpText = "Decides which audiobooks and languages are found. Audible is asked before the other sources, and only for audiobooks")]
    public string Store { get; set; } = "us";
}

/// <summary>Audiobooks with narrator, length and series from Audible's catalog. It is not a documented API, so it is not on by default.</summary>
public sealed partial class Audible(IHttpClientFactory http) : Provider<AudibleSettings>, IMetadataProvider
{
    private const string Prefix = "audible:";
    private const string Source = "Audible";
    private const string Fields = "response_groups=contributors,series,product_attrs,product_desc,product_extended_attrs,media&image_sizes=500";

    private static readonly Dictionary<string, string> Domains = new()
    {
        ["us"] = "com",
        ["uk"] = "co.uk",
        ["de"] = "de",
        ["fr"] = "fr",
        ["es"] = "es",
        ["it"] = "it",
        ["ca"] = "ca",
        ["au"] = "com.au",
        ["in"] = "in",
        ["jp"] = "co.jp",
    };

    /// <summary>The codes Open Library uses.</summary>
    private static readonly Dictionary<string, string> Languages = new()
    {
        ["english"] = "eng",
        ["norwegian"] = "nor",
        ["swedish"] = "swe",
        ["danish"] = "dan",
        ["finnish"] = "fin",
        ["german"] = "ger",
        ["dutch"] = "dut",
        ["french"] = "fre",
        ["spanish"] = "spa",
        ["italian"] = "ita",
        ["portuguese"] = "por",
        ["polish"] = "pol",
        ["russian"] = "rus",
        ["japanese"] = "jpn",
    };

    public override ProviderKind Kind => ProviderKind.Metadata;

    public override string DisplayName => Source;

    public override string? InfoLink => "https://www.audible.com";

    public MediaType? OnlyFor => MediaType.Audiobook;

    public async Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        if (mediaType != MediaType.Audiobook)
        {
            return [];
        }

        var store = ((AudibleSettings)settings).Store;
        var json = await GetJsonAsync(store, $"?num_results=25&products_sort_by=Relevance&keywords={Uri.EscapeDataString(term)}&{Fields}", cancellationToken);
        return [.. (json?["products"]?.AsArray() ?? []).Select(p => Book(p, store)).OfType<BookMetadata>().DistinctBy(b => b.ForeignId)];
    }

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken) =>
        IdRegex().Match(foreignId) is { Success: true } id
            ? Book((await GetJsonAsync(id.Groups["store"].Value, $"/{id.Groups["asin"].Value}?{Fields}", cancellationToken))?["product"], id.Groups["store"].Value)
            : null;

    /// <summary>The catalog lists every edition and translation, so authors and series are left to other sources.</summary>
    public Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BookMetadata>?>(null);

    protected override async Task<string?> TestAsync(AudibleSettings settings, CancellationToken cancellationToken) =>
        (await SearchAsync(settings, "harry potter", MediaType.Audiobook, cancellationToken)).Count == 0 ? "Audible found nothing in this store." : null;

    private static BookMetadata? Book(JsonNode? item, string store)
    {
        // An unknown id is answered with a product that only has the id.
        if (item?["asin"]?.GetValue<string>() is not { } asin
            || item["title"]?.GetValue<string>() is not { } title
            || item["content_type"]?.GetValue<string>() is "Podcast" or "Radio/TV Program")
        {
            return null;
        }

        var language = item["language"]?.GetValue<string>();

        // Books without a date yet are given one far ahead.
        var released = DateOnly.TryParseExact(item["release_date"]?.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year < 2100 ? date : (DateOnly?)null;
        return new BookMetadata(
            $"{Prefix}{store}:{asin}",
            title,
            [.. People(item["authors"]).Where(a => !a.Name.Contains(" - ", StringComparison.Ordinal))],
            released?.Year,
            [],
            FeedParser.Plain(item["publisher_summary"]?.GetValue<string>()),
            item["product_images"]?["500"]?.GetValue<string>(),
            language is null ? null : Languages.GetValueOrDefault(language),
            item["series"]?.AsArray().FirstOrDefault()?["title"]?.GetValue<string>(),
            Source)
        {
            ReleaseDate = released,
            Narrators = [.. People(item["narrators"]).Select(n => n.Name)],
            RuntimeMinutes = item["runtime_length_min"]?.GetValue<int>(),
        };
    }

    /// <summary>Translators and others are listed as "Name - translator".</summary>
    private static IEnumerable<AuthorMetadata> People(JsonNode? people) =>
        (people?.AsArray() ?? []).Where(p => p?["name"] is not null).Select(p => new AuthorMetadata(p!["asin"]?.GetValue<string>() is { } id ? Prefix + id : string.Empty, p["name"]!.GetValue<string>()));

    private async Task<JsonNode?> GetJsonAsync(string store, string path, CancellationToken cancellationToken)
    {
        var domain = Domains.GetValueOrDefault(store) ?? throw new HttpRequestException("Choose a store for Audible.");
        using var response = await http.CreateClient(ProviderHttp.ClientName).GetAsync($"https://api.audible.{domain}/1.0/catalog/products{path}", cancellationToken);
        return response.StatusCode switch
        {
            HttpStatusCode.OK => JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)),
            HttpStatusCode.NotFound => null,
            _ => throw new HttpRequestException($"Audible returned {(int)response.StatusCode}"),
        };
    }

    [GeneratedRegex(@"^audible:(?<store>[a-z]{2}):(?<asin>[A-Z0-9]{10})$")]
    private static partial Regex IdRegex();
}
