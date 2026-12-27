using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

public sealed class TorrentRssSettings : IProviderSettings
{
    [Field(0, "Full RSS Feed URL", Type = FieldType.Url, Required = true)]
    public string FeedUrl { get; set; } = string.Empty;

    [Field(1, "Media Type", Type = FieldType.Select, SelectOptions = ["book:Books", "audiobook:Audiobooks"], HelpText = "What the feed has. Add it twice if it has both.")]
    public string MediaType { get; set; } = "book";

    [Field(2, "Cookie", Type = FieldType.Password, Advanced = true, HelpText = "If your site requires a login cookie to access the rss, you'll have to retrieve it via a browser.")]
    public string Cookie { get; set; } = string.Empty;

    [Field(3, "Seed Ratio", Type = FieldType.Number, HelpText = "The ratio a torrent should reach before stopping, empty is download client's default.")]
    public double? SeedRatio { get; set; }

    [Field(4, "Seed Time", Type = FieldType.Number, HelpText = "The time a torrent should be seeded before stopping, empty is download client's default")]
    public int? SeedTime { get; set; }
}

/// <summary>Any RSS feed of torrents. It only has the newest releases, so searches find nothing here.</summary>
public class TorrentRss(IHttpClientFactory http) : Provider<TorrentRssSettings>, IIndexer
{
    public override ProviderKind Kind => ProviderKind.Indexer;

    public override string DisplayName => "Torrent RSS Feed";

    public override string? ProtocolName => "torrent";

    public string? DownloadCookie(IProviderSettings settings, Uri url)
    {
        var s = (TorrentRssSettings)settings;
        return s.Cookie.Length > 0 && IndexerFeed.SameHost(s.FeedUrl, url) ? s.Cookie : null;
    }

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (TorrentRssSettings)settings;
        return criteria.Query.Length > 0 || (s.MediaType == "audiobook") != (criteria.MediaType == MediaType.Audiobook)
            ? []
            : await ReadAsync(s, cancellationToken);
    }

    protected override async Task<string?> TestAsync(TorrentRssSettings settings, CancellationToken cancellationToken) =>
        (await ReadAsync(settings, cancellationToken)).Count == 0 ? "The feed has no torrents." : null;

    private async Task<IReadOnlyList<ReleaseInfo>> ReadAsync(TorrentRssSettings s, CancellationToken cancellationToken) =>
        [.. (await IndexerFeed.GetAsync(http, s.FeedUrl, s.Cookie, cancellationToken)).Descendants("item")
            .Select(i => IndexerFeed.Parse(i, DownloadProtocol.Torrent, plainRss: true)).OfType<ReleaseInfo>()
            .Select(r => r with { SeedRatio = s.SeedRatio, SeedTimeMinutes = s.SeedTime })];
}

/// <summary>These sites only offer a personal RSS feed, no search.</summary>
public sealed class IPTorrents(IHttpClientFactory http) : TorrentRss(http)
{
    public override string DisplayName => "IP Torrents";

    public override string? InfoLink => "https://iptorrents.com";

    protected override async Task<string?> TestAsync(TorrentRssSettings settings, CancellationToken cancellationToken) =>
        settings.FeedUrl.Contains(";download", StringComparison.OrdinalIgnoreCase)
            ? await base.TestAsync(settings, cancellationToken)
            : "Choose direct download links when you make the feed. The address must contain ;download";
}

public sealed class TorrentLeech(IHttpClientFactory http) : TorrentRss(http)
{
    public override string DisplayName => "TorrentLeech";

    public override string? InfoLink => "https://www.torrentleech.org";
}
