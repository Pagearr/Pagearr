using System.Xml.Linq;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

public class NewznabSettings : IProviderSettings
{
    [Field(0, "URL", Type = FieldType.Url, Required = true, Placeholder = "http://indexer:port")]
    public string BaseUrl { get; set; } = string.Empty;

    [Field(1, "API Path", Advanced = true, HelpText = "Path to the api, usually /api")]
    public string ApiPath { get; set; } = "/api";

    [Field(2, "API Key", Type = FieldType.Password)]
    public string ApiKey { get; set; } = string.Empty;

    [Field(3, "Categories", HelpText = "Comma-separated category ids. 7000 Books, 7020 Ebook, 7030 Comics. Leave blank to not use this indexer for books")]
    public string Categories { get; set; } = "7000,7020";

    [Field(4, "Audiobook Categories", HelpText = "3030 Audiobook. Leave blank to not use this indexer for audiobooks")]
    public string AudiobookCategories { get; set; } = "3030";

    [Field(5, "Additional Parameters", Advanced = true, HelpText = "Additional Newznab parameters, e.g. &maxage=100")]
    public string AdditionalParameters { get; set; } = string.Empty;
}

public sealed class TorznabSettings : NewznabSettings
{
    [Field(6, "Minimum Seeders", Type = FieldType.Number, HelpText = "Minimum number of seeders required.")]
    public int MinimumSeeders { get; set; } = 1;

    [Field(7, "Seed Ratio", Type = FieldType.Number, HelpText = "The ratio a torrent should reach before stopping, empty is download client's default. Ratio should be at least 1.0 and follow the indexers rules")]
    public double? SeedRatio { get; set; }

    [Field(8, "Seed Time", Type = FieldType.Number, HelpText = "The time a torrent should be seeded before stopping, empty is download client's default")]
    public int? SeedTime { get; set; }
}

/// <summary>Shared Newznab/Torznab client; the two differ only in protocol and a few extra attributes.</summary>
public abstract class NewznabBase<TSettings>(IHttpClientFactory http) : Provider<TSettings>, IIndexer
    where TSettings : NewznabSettings, new()
{
    public override ProviderKind Kind => ProviderKind.Indexer;

    protected abstract DownloadProtocol Protocol { get; }

    public override string? ProtocolName => Protocol == DownloadProtocol.Usenet ? "usenet" : "torrent";

    protected static ProviderPreset Preset(string name, string url, string? apiPath = null)
    {
        var fields = new Dictionary<string, object?> { ["baseUrl"] = url };
        if (apiPath is not null)
        {
            fields["apiPath"] = apiPath;
        }

        return new(name, fields);
    }

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (TSettings)settings;
        var cats = criteria.MediaType == MediaType.Audiobook ? s.AudiobookCategories : s.Categories;
        if (string.IsNullOrWhiteSpace(cats))
        {
            return []; // without a category the indexer would answer with films and series too
        }

        var extra = s.AdditionalParameters.Trim();
        if (extra.Length > 0 && extra[0] != '&')
        {
            extra = "&" + extra;
        }

        var doc = await GetAsync(s, $"t=search{(criteria.Query.Length > 0 ? "&q=" + Uri.EscapeDataString(criteria.Query) : string.Empty)}&cat={Uri.EscapeDataString(cats)}&extended=1&limit=100{extra}", cancellationToken);
        var releases = doc.Descendants("item").Select(i => IndexerFeed.Parse(i, Protocol)).OfType<ReleaseInfo>();
        if (s is TorznabSettings t)
        {
            releases = releases.Select(r => r with { MinimumSeeders = t.MinimumSeeders, SeedRatio = t.SeedRatio, SeedTimeMinutes = t.SeedTime });
        }

        return [.. releases];
    }

    protected override async Task<string?> TestAsync(TSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            var doc = await GetAsync(settings, "t=caps", cancellationToken);
            return doc.Root?.Name.LocalName == "caps" ? null : "Unexpected response, expected <caps>.";
        }
        catch (HttpRequestException ex)
        {
            return ex.Message;
        }
    }

    private Task<XDocument> GetAsync(TSettings s, string query, CancellationToken ct) =>
        IndexerFeed.GetAsync(http, $"{s.BaseUrl.TrimEnd('/')}{s.ApiPath}?{query}&apikey={Uri.EscapeDataString(s.ApiKey)}", null, ct);
}

public sealed class Newznab(IHttpClientFactory http) : NewznabBase<NewznabSettings>(http)
{
    public override string DisplayName => "Newznab";

    protected override DownloadProtocol Protocol => DownloadProtocol.Usenet;

    public override IEnumerable<ProviderPreset> Presets =>
    [
        Preset("abNZB", "https://abnzb.com"),
        Preset("altHUB", "https://api.althub.co.za"),
        Preset("DOGnzb", "https://api.dognzb.cr"),
        Preset("DrunkenSlug", "https://drunkenslug.com"),
        Preset("GingaDADDY", "https://www.gingadaddy.com"),
        Preset("Miatrix", "https://www.miatrix.com"),
        Preset("Newz69", "https://newz69.keagaming.com"),
        Preset("NinjaCentral", "https://ninjacentral.co.za"),
        Preset("Nzb.life", "https://api.nzb.life"),
        Preset("NZBCat", "https://nzb.cat"),
        Preset("NZBFinder.ws", "https://nzbfinder.ws"),
        Preset("NZBgeek", "https://api.nzbgeek.info"),
        Preset("NZBHydra2", "http://localhost:5076"),
        Preset("NZBNDX", "https://www.nzbndx.com"),
        Preset("NzbNoob", "https://www.nzbnoob.com"),
        Preset("nzbplanet.net", "https://api.nzbplanet.net"),
        Preset("NZBStars", "https://nzbstars.com"),
        Preset("SimplyNZBs", "https://simplynzbs.com"),
        Preset("Tabula Rasa", "https://www.tabula-rasa.pw", "/api/v1/api"),
    ];

}

public sealed class Torznab(IHttpClientFactory http) : NewznabBase<TorznabSettings>(http)
{
    public override string DisplayName => "Torznab";

    protected override DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public override IEnumerable<ProviderPreset> Presets =>
    [
        Preset("Jackett", "http://localhost:9117", "/api/v2.0/indexers/all/results/torznab/api"),
    ];
}
