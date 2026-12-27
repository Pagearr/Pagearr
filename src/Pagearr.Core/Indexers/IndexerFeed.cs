using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

/// <summary>Reads the RSS that Newznab, Torznab and plain torrent feeds answer with.</summary>
internal static class IndexerFeed
{
    private const string NewznabNs = "http://www.newznab.com/DTD/2010/feeds/attributes/";
    private const string TorznabNs = "http://torznab.com/schemas/2015/feed";

    public static async Task<XDocument> GetAsync(IHttpClientFactory http, string url, string? cookie, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, ct);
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

    /// <param name="preferEnclosure">In a plain RSS feed the link is a web page and the enclosure is the torrent.</param>
    public static ReleaseInfo? Parse(XElement item, DownloadProtocol protocol, bool preferEnclosure = false)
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
        var enclosure = (string?)item.Element("enclosure")?.Attribute("url");
        var download = preferEnclosure && !string.IsNullOrWhiteSpace(enclosure) ? enclosure : !string.IsNullOrWhiteSpace(link) ? link : Attr("magneturl") ?? enclosure;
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
            Protocol = protocol,
            Seeders = seeders,
            Peers = peers,
            Categories = [.. attrs.Where(a => a.Name == "category").Select(a => int.TryParse(a.Value, CultureInfo.InvariantCulture, out var c) ? c : 0).Where(c => c > 0)],
        };
    }
}
