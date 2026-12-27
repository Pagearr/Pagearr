using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class RTorrentSettings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 8080;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "URL Path", HelpText = "Path to the XML-RPC endpoint, usually RPC2. With ruTorrent often plugins/httprpc/action.php.")]
    public string UrlBase { get; set; } = "RPC2";

    [Field(5, "Username")]
    public string Username { get; set; } = string.Empty;

    [Field(6, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = string.Empty;

    [Field(7, "Category", Required = true, HelpText = "Label for Pagearr's torrents. Pagearr only touches torrents with this label.")]
    public string Category { get; set; } = "pagearr";

    [Field(8, "Audiobook Category", HelpText = "Optional. Label for audiobooks. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(9, "Directory", Advanced = true, HelpText = "Optional location to put downloads in, leave blank to use the default rTorrent location")]
    public string Directory { get; set; } = string.Empty;

    [Field(10, "Add Stopped", Type = FieldType.Checkbox)]
    public bool AddStopped { get; set; }

    public IEnumerable<(string Field, string Message)> Validate() => ClientUrl.ValidatePort(Port);
}

/// <summary>rTorrent over XML-RPC, also behind ruTorrent. It cannot delete files, only forget the torrent.</summary>
public sealed class RTorrent(IHttpClientFactory http) : Provider<RTorrentSettings>, IDownloadClient
{
    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "rTorrent";

    public override string? InfoLink => "https://github.com/rakshasa/rtorrent";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (RTorrentSettings)settings;
        var hash = file is not null ? TorrentInfo.InfoHash(file) : TorrentInfo.MagnetHash(release.DownloadUrl);
        if (await LabelAsync(s, hash, cancellationToken) is { } existing)
        {
            // A failed import removes the download, which must never hit someone else's torrent.
            return ((IDownloadClientSettings)s).AllCategories.Contains(existing, StringComparer.OrdinalIgnoreCase)
                ? hash
                : throw new DuplicateDownloadException("rTorrent already has this torrent outside Pagearr's categories, so Pagearr does not touch it.");
        }

        var args = new List<object> { string.Empty, file is not null ? file : release.DownloadUrl };
        args.Add("d.custom1.set=" + Quote(((IDownloadClientSettings)s).CategoryFor(release.MediaType)));
        if (s.Directory.Trim().Length > 0)
        {
            args.Add("d.directory.set=" + Quote(s.Directory.Trim()));
        }

        // rTorrent has no seed goal per torrent, so it is kept with the torrent and read back in GetItems.
        if (release.SeedRatio is { } ratio)
        {
            args.Add($"d.custom.set=pagearr_ratio,{ratio.ToString(CultureInfo.InvariantCulture)}");
        }

        if (release.SeedTimeMinutes is { } minutes)
        {
            args.Add($"d.custom.set=pagearr_minutes,{minutes.ToString(CultureInfo.InvariantCulture)}");
        }

        await CallAsync(s, (file is not null, s.AddStopped) switch
        {
            (true, true) => "load.raw",
            (true, false) => "load.raw_start",
            (false, true) => "load.normal",
            _ => "load.start",
        }, args, cancellationToken);

        // It is loaded in the background, and a torrent rTorrent dislikes is dropped without a word.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (await LabelAsync(s, hash, cancellationToken) is not null)
            {
                return hash;
            }

            await Task.Delay(500, cancellationToken);
        }

        throw new InvalidOperationException("rTorrent did not add the torrent. See the rTorrent log.");
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (RTorrentSettings)settings;
        var result = await CallAsync(s, "d.multicall2",
        [
            string.Empty, "main", "d.hash=", "d.name=", "d.base_path=", "d.custom1=", "d.size_bytes=", "d.left_bytes=", "d.down.rate=",
            "d.ratio=", "d.is_active=", "d.complete=", "d.hashing=", "d.timestamp.finished=", "d.custom=pagearr_ratio", "d.custom=pagearr_minutes",
        ], cancellationToken);
        var items = new List<DownloadClientItem>();
        foreach (var row in Rows(result))
        {
            var category = ((IDownloadClientSettings)s).AllCategories.FirstOrDefault(c => string.Equals(c, Uri.UnescapeDataString(row[3]), StringComparison.OrdinalIgnoreCase));
            if (category is null)
            {
                continue;
            }

            var (size, left, rate) = (Long(row[4]), Long(row[5]), Long(row[6]));
            var active = row[8] == "1";
            var complete = row[9] == "1";
            var finished = Long(row[11]);
            var seeded = (double.TryParse(row[12], CultureInfo.InvariantCulture, out var ratio) && Long(row[7]) / 1000.0 >= ratio)
                || (long.TryParse(row[13], CultureInfo.InvariantCulture, out var minutes) && finished > 0 && DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(finished) >= TimeSpan.FromMinutes(minutes));
            items.Add(new DownloadClientItem(
                row[0].ToLowerInvariant(),
                row[1],
                category,
                size,
                left,
                complete ? DownloadItemStatus.Completed : row[10] != "0" ? DownloadItemStatus.Queued : active ? DownloadItemStatus.Downloading : DownloadItemStatus.Paused,
                row[2].Length > 0 ? row[2] : null,
                null,
                complete && (seeded || !active),
                rate > 0 ? rate : null,
                rate > 0 ? TimeSpan.FromSeconds(left / rate) : null));
        }

        return items;
    }

    public Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken) =>
        CallAsync((RTorrentSettings)settings, "d.erase", [downloadId.ToUpperInvariant()], cancellationToken);

    public Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        CallAsync((RTorrentSettings)settings, "d.stop", [downloadId.ToUpperInvariant()], cancellationToken);

    public Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        CallAsync((RTorrentSettings)settings, "d.start", [downloadId.ToUpperInvariant()], cancellationToken);

    protected override async Task<string?> TestAsync(RTorrentSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(settings, "system.client_version", [], cancellationToken);
            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    private static long Long(string text) => long.TryParse(text, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>A value inside an rTorrent command.</summary>
    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>The label of a torrent, null when rTorrent does not have it.</summary>
    private async Task<string?> LabelAsync(RTorrentSettings s, string hash, CancellationToken cancellationToken)
    {
        var rows = Rows(await CallAsync(s, "d.multicall2", [string.Empty, "main", "d.hash=", "d.custom1="], cancellationToken));
        return rows.FirstOrDefault(r => string.Equals(r[0], hash, StringComparison.OrdinalIgnoreCase)) is { } row ? Uri.UnescapeDataString(row[1]) : null;
    }

    private static IEnumerable<string[]> Rows(XElement? result) =>
        (result?.Element("array")?.Element("data")?.Elements("value") ?? [])
            .Select(row => row.Element("array")!.Element("data")!.Elements("value").Select(v => v.Value).ToArray());

    /// <summary>Calls one method and returns the "value" element of the answer.</summary>
    private async Task<XElement?> CallAsync(RTorrentSettings s, string method, IReadOnlyList<object> args, CancellationToken cancellationToken)
    {
        var body = new XElement("methodCall",
            new XElement("methodName", method),
            new XElement("params", args.Select(a => new XElement("param", new XElement("value", a is byte[] bytes ? new XElement("base64", Convert.ToBase64String(bytes)) : new XElement("string", a))))));
        using var request = new HttpRequestMessage(HttpMethod.Post, ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase))
        {
            Content = new StringContent("<?xml version=\"1.0\"?>" + body.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml"),
        };
        if (s.Username.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username}:{s.Password}")));
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(response.StatusCode == HttpStatusCode.Unauthorized ? "Wrong username or password." : $"rTorrent answered HTTP {(int)response.StatusCode}. Check the URL path.");
        }

        try
        {
            using var reader = XmlReader.Create(new StringReader(await response.Content.ReadAsStringAsync(cancellationToken)), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root;
            if (root?.Element("fault") is { } fault)
            {
                throw new InvalidOperationException($"rTorrent reports: {fault.Descendants("string").FirstOrDefault()?.Value ?? fault.Value}");
            }

            return root?.Element("params")?.Element("param")?.Element("value");
        }
        catch (XmlException)
        {
            throw new InvalidOperationException("The answer was not from rTorrent. Check the URL path.");
        }
    }
}
