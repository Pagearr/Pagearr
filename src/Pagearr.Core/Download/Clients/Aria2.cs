using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class Aria2Settings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 6800;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "RPC Path", Advanced = true)]
    public string UrlBase { get; set; } = "jsonrpc";

    [Field(5, "Secret Token", Type = FieldType.Password, HelpText = "The value of rpc-secret.")]
    public string Secret { get; set; } = string.Empty;

    [Field(6, "Category", Required = true, HelpText = "Folder for Pagearr's downloads inside the directory. Pagearr only touches downloads there.")]
    public string Category { get; set; } = "pagearr";

    [Field(7, "Audiobook Category", HelpText = "Optional. Folder for audiobooks. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(8, "Directory", Advanced = true, HelpText = "Optional location to put downloads in, leave blank to use the default aria2 location")]
    public string Directory { get; set; } = string.Empty;

    public IEnumerable<(string Field, string Message)> Validate() => ClientUrl.ValidatePort(Port);
}

/// <summary>aria2 over JSON-RPC. It has no categories, so the folder tells which downloads are Pagearr's. It cannot delete files.</summary>
public sealed class Aria2(IHttpClientFactory http) : Provider<Aria2Settings>, IDownloadClient
{
    private static readonly string[] Keys = ["gid", "status", "totalLength", "completedLength", "downloadSpeed", "infoHash", "dir", "bittorrent", "errorMessage", "files", "followedBy"];

    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "aria2";

    public override string? InfoLink => "https://aria2.github.io";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (Aria2Settings)settings;
        var hash = file is not null ? TorrentInfo.InfoHash(file) : TorrentInfo.MagnetHash(release.DownloadUrl);
        var known = (await AllAsync(s, cancellationToken)).Where(d => Hash(d) == hash).ToList();
        foreach (var old in known.Where(d => CategoryOf(s, d) is not null && Text(d, "status") is "error" or "removed"))
        {
            // aria2 remembers these, but they do not download any more.
            await CallAsync(s, "aria2.removeDownloadResult", [Text(old, "gid")!], cancellationToken);
        }

        if (known.FirstOrDefault(d => Text(d, "status") is not ("error" or "removed")) is { } existing)
        {
            // A failed import removes the download, which must never hit someone else's torrent.
            return CategoryOf(s, existing) is not null ? hash : throw new DuplicateDownloadException("aria2 already has this torrent outside Pagearr's folders, so Pagearr does not touch it.");
        }

        var root = s.Directory.Trim();
        if (root.Length == 0)
        {
            root = Text(await CallAsync(s, "aria2.getGlobalOption", [], cancellationToken), "dir") ?? string.Empty;
        }

        var options = new Dictionary<string, string> { ["dir"] = root.TrimEnd('/', '\\') + "/" + ((IDownloadClientSettings)s).CategoryFor(release.MediaType) };
        if (release.SeedRatio is { } ratio)
        {
            options["seed-ratio"] = ratio.ToString(CultureInfo.InvariantCulture);
        }

        if (release.SeedTimeMinutes is { } minutes)
        {
            options["seed-time"] = minutes.ToString(CultureInfo.InvariantCulture);
        }

        await (file is not null
            ? CallAsync(s, "aria2.addTorrent", [Convert.ToBase64String(file), Array.Empty<string>(), options], cancellationToken)
            : CallAsync(s, "aria2.addUri", [new[] { release.DownloadUrl }, options], cancellationToken));
        return hash;
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (Aria2Settings)settings;
        var items = new List<DownloadClientItem>();
        foreach (var d in await AllAsync(s, cancellationToken))
        {
            if (Hash(d) is not { } hash || CategoryOf(s, d) is not { } category || d["followedBy"] is not null || Text(d, "status") == "removed")
            {
                continue; // followedBy: a magnet link whose real download is its own entry
            }

            var metadata = Text(d["files"]?.AsArray().FirstOrDefault(), "path")?.StartsWith("[METADATA]", StringComparison.Ordinal) == true;
            var (total, done, rate) = (Number(d, "totalLength"), Number(d, "completedLength"), Number(d, "downloadSpeed"));
            var name = Text(d["bittorrent"]?["info"], "name");
            var status = Text(d, "status");
            items.Add(new DownloadClientItem(
                hash,
                name ?? hash,
                category,
                total,
                total - done,
                metadata && status is "active" or "complete" ? DownloadItemStatus.Queued : status switch
                {
                    "complete" => DownloadItemStatus.Completed,
                    "active" => total > 0 && done == total ? DownloadItemStatus.Completed : DownloadItemStatus.Downloading,
                    "waiting" => DownloadItemStatus.Queued,
                    "paused" => DownloadItemStatus.Paused,
                    _ => DownloadItemStatus.Warning, // disk or network problems, not a bad release
                },
                name is null || metadata ? null : Text(d, "dir")!.TrimEnd('/', '\\') + "/" + name,
                Text(d, "errorMessage"),
                status == "complete" && !metadata,
                rate > 0 ? rate : null,
                rate > 0 ? TimeSpan.FromSeconds((total - done) / rate) : null));
        }

        return items;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken)
    {
        var s = (Aria2Settings)settings;
        foreach (var d in (await AllAsync(s, cancellationToken)).Where(d => Hash(d) == downloadId && CategoryOf(s, d) is not null))
        {
            var stopped = Text(d, "status") is "complete" or "error" or "removed";
            await CallAsync(s, stopped ? "aria2.removeDownloadResult" : "aria2.forceRemove", [Text(d, "gid")!], cancellationToken);
        }
    }

    public Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) => EachAsync((Aria2Settings)settings, "aria2.forcePause", downloadId, cancellationToken);

    public Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) => EachAsync((Aria2Settings)settings, "aria2.unpause", downloadId, cancellationToken);

    protected override async Task<string?> TestAsync(Aria2Settings settings, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(settings, "aria2.getVersion", [], cancellationToken);
            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    private async Task EachAsync(Aria2Settings s, string method, string downloadId, CancellationToken cancellationToken)
    {
        foreach (var d in (await AllAsync(s, cancellationToken)).Where(d => Hash(d) == downloadId && CategoryOf(s, d) is not null && Text(d, "status") is "active" or "waiting" or "paused"))
        {
            await CallAsync(s, method, [Text(d, "gid")!], cancellationToken);
        }
    }

    private static string? Text(JsonNode? node, string key) => node?[key]?.GetValue<string>();

    // aria2 sends numbers as text.
    private static long Number(JsonNode node, string key) => long.TryParse(Text(node, key), CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static string? Hash(JsonNode download) => Text(download, "infoHash")?.ToLowerInvariant();

    private static string? CategoryOf(Aria2Settings s, JsonNode download) =>
        ((IDownloadClientSettings)s).AllCategories.FirstOrDefault(c => (Text(download, "dir") ?? string.Empty).Replace('\\', '/').TrimEnd('/').EndsWith("/" + c, StringComparison.OrdinalIgnoreCase));

    private async Task<IReadOnlyList<JsonNode>> AllAsync(Aria2Settings s, CancellationToken cancellationToken)
    {
        var all = new List<JsonNode>();
        foreach (var (method, args) in new (string, object[])[] { ("aria2.tellActive", [Keys]), ("aria2.tellWaiting", [0, 1000, Keys]), ("aria2.tellStopped", [0, 1000, Keys]) })
        {
            all.AddRange(((await CallAsync(s, method, args, cancellationToken)) as JsonArray ?? []).OfType<JsonNode>());
        }

        return all;
    }

    private async Task<JsonNode?> CallAsync(Aria2Settings s, string method, object[] args, CancellationToken cancellationToken)
    {
        object[] parameters = s.Secret.Length > 0 ? ["token:" + s.Secret, .. args] : args;
        // Not PostAsJsonAsync: it sends chunks without a length, which aria2 answers with "Parse error".
        using var content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = "pagearr", method, @params = parameters }), Encoding.UTF8, "application/json");
        using var response = await http.CreateClient(ProviderHttp.ClientName).PostAsync(ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase), content, cancellationToken);
        try
        {
            // Errors come with HTTP 400 and the reason in the body.
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return json?["error"] is { } error
                ? throw new InvalidOperationException(Text(error, "message") is "Unauthorized" ? "Wrong secret token." : $"aria2 reports: {Text(error, "message")}")
                : json?["result"];
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"aria2 answered HTTP {(int)response.StatusCode} without JSON. Check the RPC path.");
        }
    }
}
