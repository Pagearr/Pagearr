using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

/// <summary>Reads the RSS that Newznab, Torznab and plain torrent feeds answer with.</summary>
internal static partial class IndexerFeed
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
        EnsureSuccess(response);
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

    public static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Indexer returned {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }

    /// <summary>Login cookies only go to the site they belong to.</summary>
    public static bool SameHost(string siteUrl, Uri url) =>
        Uri.TryCreate(siteUrl, UriKind.Absolute, out var site) && site.Scheme == url.Scheme && site.Authority.Equals(url.Authority, StringComparison.OrdinalIgnoreCase);

    /// <summary>Bytes from "1234" or the first size in a text, such as "1,024.5 MiB". 0 when there is none.</summary>
    public static long ParseSize(string? text)
    {
        if (long.TryParse(text, CultureInfo.InvariantCulture, out var bytes))
        {
            return bytes;
        }

        var m = SizeText().Match(text ?? string.Empty);
        return m.Success && double.TryParse(m.Groups["number"].Value, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var number)
            ? (long)(number * Math.Pow(1024, "BKMGT".IndexOf(char.ToUpperInvariant(m.Groups["unit"].Value[0]))))
            : 0;
    }

    [GeneratedRegex(@"(?<number>\d[\d,]*(\.\d+)?)\s*(?<unit>[KMGT]i?B|B)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SizeText();

    [GeneratedRegex(@"\b(?<name>Seeders|Leechers):\s*(?<count>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PeerText();

    /// <param name="plainRss">Not Newznab: the enclosure is the torrent, the guid a web page, and size and seeders have no fixed place.</param>
    public static ReleaseInfo? Parse(XElement item, DownloadProtocol protocol, bool plainRss = false)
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
        var download = plainRss && !string.IsNullOrWhiteSpace(enclosure) ? enclosure : !string.IsNullOrWhiteSpace(link) ? link : Attr("magneturl") ?? enclosure;
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(download))
        {
            return null;
        }

        var sizeText = (string?)item.Element("size") ?? Attr("size") ?? (string?)item.Element("enclosure")?.Attribute("length");
        var seeders = IntAttr("seeders");
        var peers = IntAttr("peers");
        var description = plainRss ? (string?)item.Element("description") ?? string.Empty : string.Empty;
        if (plainRss)
        {
            string? Local(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value
                ?? PeerText().Matches(description).FirstOrDefault(m => m.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))?.Groups["count"].Value;
            int? Count(string name) => int.TryParse(Local(name), CultureInfo.InvariantCulture, out var n) ? n : null;
            sizeText ??= item.Elements().FirstOrDefault(e => e.Name.LocalName == "size")?.Value ?? description;
            seeders ??= Count("seeders");
            peers ??= seeders + Count("leechers");
        }

        return new ReleaseInfo
        {
            Guid = (string?)item.Element("guid") ?? download,
            Title = title,
            DownloadUrl = download,
            InfoUrl = (string?)item.Element("comments") ?? (plainRss ? (string?)item.Element("guid") : null),
            Size = ParseSize(sizeText),
            PublishDate = DateTimeOffset.TryParse((string?)item.Element("pubDate"), CultureInfo.InvariantCulture, out var date) ? date.UtcDateTime : null,
            Protocol = protocol,
            Seeders = seeders,
            Peers = peers,
            Categories = [.. attrs.Where(a => a.Name == "category").Select(a => int.TryParse(a.Value, CultureInfo.InvariantCulture, out var c) ? c : 0).Where(c => c > 0)],
        };
    }
}
