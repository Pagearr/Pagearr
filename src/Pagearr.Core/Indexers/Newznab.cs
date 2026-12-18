using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

public class NewznabSettings : IProviderSettings
{
    [Field(1, "URL", Type = FieldType.Url, Required = true, Placeholder = "http://indexer:port")]
    public string BaseUrl { get; set; } = string.Empty;

    [Field(2, "API Path", Advanced = true)]
    public string ApiPath { get; set; } = "/api";

    [Field(3, "API Key", Type = FieldType.Password)]
    public string ApiKey { get; set; } = string.Empty;

    [Field(4, "Categories", HelpText = "Comma-separated. Audiobooks use 3030.")]
    public string Categories { get; set; } = "7000,7020";

    [Field(5, "Audiobook Categories")]
    public string AudiobookCategories { get; set; } = "3030";
}

public sealed class TorznabSettings : NewznabSettings;

/// <summary>Shared Newznab/Torznab client; the two differ only in protocol and a few extra attributes.</summary>
public abstract class NewznabBase<TSettings>(IHttpClientFactory http) : Provider<TSettings>, IIndexer
    where TSettings : NewznabSettings, new()
{
    private const string NewznabNs = "http://www.newznab.com/DTD/2010/feeds/attributes/";
    private const string TorznabNs = "http://torznab.com/schemas/2015/feed";

    public override ProviderKind Kind => ProviderKind.Indexer;

    protected abstract DownloadProtocol Protocol { get; }

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (TSettings)settings;
        var cats = criteria.MediaType == MediaType.Audiobook ? s.AudiobookCategories : s.Categories;
        var doc = await GetAsync(s, $"t=search&q={Uri.EscapeDataString(criteria.Query)}&cat={Uri.EscapeDataString(cats)}&extended=1&limit=100", cancellationToken);
        return [.. doc.Descendants("item").Select(Parse).OfType<ReleaseInfo>()];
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

    private async Task<XDocument> GetAsync(TSettings s, string query, CancellationToken ct)
    {
        var url = $"{s.BaseUrl.TrimEnd('/')}{s.ApiPath}?{query}&apikey={Uri.EscapeDataString(s.ApiKey)}";
        using var response = await http.CreateClient(ProviderHttp.ClientName).GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Indexer returned {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = 100_000_000,
            });
            var doc = XDocument.Load(reader);
            if (doc.Root?.Name.LocalName == "error")
            {
                throw new HttpRequestException($"Indexer error: {doc.Root.Attribute("description")?.Value}");
            }

            return doc;
        }
        catch (XmlException ex)
        {
            throw new HttpRequestException($"Indexer returned invalid XML: {ex.Message}", ex);
        }
    }

    private ReleaseInfo? Parse(XElement item)
    {
        var attrs = item.Elements()
            .Where(e => e.Name.LocalName == "attr" && e.Name.NamespaceName is NewznabNs or TorznabNs)
            .Select(e => (Name: (string?)e.Attribute("name"), Value: (string?)e.Attribute("value")))
            .Where(a => a.Name is not null && a.Value is not null)
            .ToList();
        string? Attr(string name) => attrs.FirstOrDefault(a => a.Name == name).Value;
        int? IntAttr(string name) => int.TryParse(Attr(name), CultureInfo.InvariantCulture, out var n) ? n : null;

        var title = (string?)item.Element("title");
        var link = (string?)item.Element("link");
        var download = !string.IsNullOrWhiteSpace(link) ? link : Attr("magneturl") ?? (string?)item.Element("enclosure")?.Attribute("url");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(download))
        {
            return null;
        }

        var sizeText = (string?)item.Element("size") ?? Attr("size") ?? (string?)item.Element("enclosure")?.Attribute("length");
        var seeders = IntAttr("seeders");
        var peers = IntAttr("peers");
        return new ReleaseInfo
        {
            Guid = (string?)item.Element("guid") ?? download,
            Title = title,
            DownloadUrl = download,
            InfoUrl = (string?)item.Element("comments"),
            Size = long.TryParse(sizeText, CultureInfo.InvariantCulture, out var size) ? size : 0,
            PublishDate = DateTimeOffset.TryParse((string?)item.Element("pubDate"), CultureInfo.InvariantCulture, out var date) ? date.UtcDateTime : null,
            Protocol = Protocol,
            Seeders = seeders,
            Peers = peers,
            Categories = [.. attrs.Where(a => a.Name == "category").Select(a => int.TryParse(a.Value, CultureInfo.InvariantCulture, out var c) ? c : 0).Where(c => c > 0)],
        };
    }
}

public sealed class Newznab(IHttpClientFactory http) : NewznabBase<NewznabSettings>(http)
{
    public override string DisplayName => "Newznab";

    protected override DownloadProtocol Protocol => DownloadProtocol.Usenet;
}

public sealed class Torznab(IHttpClientFactory http) : NewznabBase<TorznabSettings>(http)
{
    public override string DisplayName => "Torznab";

    protected override DownloadProtocol Protocol => DownloadProtocol.Torrent;
}
