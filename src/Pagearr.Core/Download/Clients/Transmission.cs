using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class TransmissionSettings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 9091;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "URL Base", Advanced = true, HelpText = "Adds a prefix to the transmission rpc url, eg http://[host]:[port]/[urlBase]rpc, defaults to '/transmission/'")]
    public string UrlBase { get; set; } = "/transmission/";

    [Field(5, "Username")]
    public string Username { get; set; } = string.Empty;

    [Field(6, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = string.Empty;

    [Field(7, "Category", HelpText = "Adding a category specific to Pagearr avoids conflicts with unrelated downloads. Creates a [category] subdirectory in the output directory and sets it as label.")]
    public string Category { get; set; } = "pagearr";

    [Field(8, "Audiobook Category", HelpText = "Optional. Category for audiobooks, so they download to their own folder. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(9, "Directory", Advanced = true, HelpText = "Optional location to put downloads in, leave blank to use the default Transmission location")]
    public string Directory { get; set; } = string.Empty;

    [Field(10, "Priority", Type = FieldType.Select, SelectOptions = ["0:Last", "1:First"], HelpText = "Priority to use when grabbing")]
    public string Priority { get; set; } = "0";

    [Field(11, "Add Paused", Type = FieldType.Checkbox)]
    public bool AddPaused { get; set; }

    public IEnumerable<(string Field, string Message)> Validate()
    {
        if (Port is < 1 or > 65535)
        {
            yield return (nameof(Port), "Port must be between 1 and 65535.");
        }
    }
}

public sealed class Transmission(IHttpClientFactory http) : Provider<TransmissionSettings>, IDownloadClient
{
    private readonly ConcurrentDictionary<string, string> _sessions = new();

    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "Transmission";

    public override string? InfoLink => "https://transmissionbt.com";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (TransmissionSettings)settings;
        var args = new Dictionary<string, object?> { ["paused"] = s.AddPaused };
        if (file is not null)
        {
            args["metainfo"] = Convert.ToBase64String(file);
        }
        else
        {
            args["filename"] = release.DownloadUrl;
        }

        var category = ((IDownloadClientSettings)s).CategoryFor(release.MediaType);
        if (!string.IsNullOrWhiteSpace(category))
        {
            args["labels"] = new[] { category };
            var root = s.Directory.Trim();
            if (root.Length == 0)
            {
                root = Str(await RpcAsync(s, "session-get", null, cancellationToken), "download-dir") ?? string.Empty;
            }

            if (root.Length > 0)
            {
                args["download-dir"] = root.TrimEnd('/', '\\') + "/" + category;
            }
        }
        else if (s.Directory.Trim().Length > 0)
        {
            args["download-dir"] = s.Directory.Trim();
        }

        var res = await RpcAsync(s, "torrent-add", args, cancellationToken);
        var duplicate = !res.TryGetProperty("torrent-added", out var added);
        if (duplicate && !res.TryGetProperty("torrent-duplicate", out added))
        {
            throw new InvalidOperationException("Transmission refused the torrent.");
        }

        var hash = (Str(added, "hashString") ?? throw new InvalidOperationException("Transmission returned no torrent hash.")).ToLowerInvariant();
        if (duplicate && (await GetItemsAsync(s, cancellationToken)).All(i => i.DownloadId != hash))
        {
            // A failed import removes the download with its files, which must never hit someone else's torrent.
            throw new DuplicateDownloadException("Transmission already has this torrent outside Pagearr's categories, so Pagearr does not touch it.");
        }

        if (s.Priority == "1")
        {
            await RpcAsync(s, "queue-move-top", new Dictionary<string, object?> { ["ids"] = new[] { hash } }, cancellationToken);
        }

        var goals = new Dictionary<string, object?> { ["ids"] = new[] { hash } };
        if (release.SeedRatio is { } ratio)
        {
            goals["seedRatioLimit"] = ratio;
            goals["seedRatioMode"] = 1;
        }

        if (release.SeedTimeMinutes is { } minutes)
        {
            goals["seedIdleLimit"] = minutes;
            goals["seedIdleMode"] = 1;
        }

        if (goals.Count > 1)
        {
            await RpcAsync(s, "torrent-set", goals, cancellationToken);
        }

        return hash;
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (TransmissionSettings)settings;
        var res = await RpcAsync(s, "torrent-get", new Dictionary<string, object?>
        {
            ["fields"] = new[] { "hashString", "name", "downloadDir", "totalSize", "leftUntilDone", "status", "errorString", "error", "labels", "isFinished", "percentDone", "rateDownload", "eta" },
        }, cancellationToken);
        var items = new List<DownloadClientItem>();
        if (!res.TryGetProperty("torrents", out var torrents) || torrents.ValueKind != JsonValueKind.Array)
        {
            return items;
        }

        foreach (var t in torrents.EnumerateArray())
        {
            var dir = Str(t, "downloadDir") ?? string.Empty;
            var labels = t.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Array
                ? l.EnumerateArray().Select(x => x.GetString()).ToList()
                : [];
            var category = ((IDownloadClientSettings)s).AllCategories.FirstOrDefault(c =>
                labels.Contains(c, StringComparer.OrdinalIgnoreCase)
                || dir.Replace('\\', '/').TrimEnd('/').EndsWith("/" + c, StringComparison.OrdinalIgnoreCase));
            if (category is null)
            {
                continue;
            }

            var status = (int)Long(t, "status");
            var error = (int)Long(t, "error");
            var percent = t.TryGetProperty("percentDone", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
            var name = Str(t, "name") ?? string.Empty;
            var mapped = MapStatus(status, error, percent);
            var finished = t.TryGetProperty("isFinished", out var f) && f.ValueKind == JsonValueKind.True;
            items.Add(new DownloadClientItem(
                (Str(t, "hashString") ?? string.Empty).ToLowerInvariant(),
                name,
                category,
                Long(t, "totalSize"),
                Long(t, "leftUntilDone"),
                mapped,
                dir.TrimEnd('/', '\\') + "/" + name,
                error > 0 ? Str(t, "errorString") : null,
                finished || (status == 0 && percent >= 1),
                Long(t, "rateDownload") is > 0 and var rate ? rate : null,
                Eta(t, "eta")));
        }

        return items;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken) =>
        await RpcAsync((TransmissionSettings)settings, "torrent-remove", new Dictionary<string, object?>
        {
            ["ids"] = new[] { downloadId },
            ["delete-local-data"] = deleteData,
        }, cancellationToken);

    public async Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        await RpcAsync((TransmissionSettings)settings, "torrent-stop", new Dictionary<string, object?> { ["ids"] = new[] { downloadId } }, cancellationToken);

    public async Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        await RpcAsync((TransmissionSettings)settings, "torrent-start", new Dictionary<string, object?> { ["ids"] = new[] { downloadId } }, cancellationToken);

    private static TimeSpan? Eta(JsonElement t, string field) =>
        t.TryGetProperty(field, out var e) && e.ValueKind == JsonValueKind.Number && e.GetDouble() is > 0 and < 365 * 86400 and var seconds ? TimeSpan.FromSeconds(seconds) : null;

    protected override async Task<string?> TestAsync(TransmissionSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await RpcAsync(settings, "session-get", null, cancellationToken);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    internal static DownloadItemStatus MapStatus(int status, int error, double percentDone)
    {
        if (error > 0)
        {
            return DownloadItemStatus.Warning; // tracker or local disk problems, not a bad release
        }

        return status switch
        {
            0 => percentDone >= 1 ? DownloadItemStatus.Completed : DownloadItemStatus.Paused,
            1 or 2 or 3 => DownloadItemStatus.Queued,
            5 or 6 => DownloadItemStatus.Completed,
            _ => DownloadItemStatus.Downloading,
        };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    /// <summary>Calls one RPC method; on 409 stores the session id and retries once. Returns the "arguments" object.</summary>
    private async Task<JsonElement> RpcAsync(TransmissionSettings s, string method, Dictionary<string, object?>? arguments, CancellationToken ct)
    {
        var baseUrl = ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase);
        var key = $"{baseUrl}|{s.Username}";
        var client = http.CreateClient(ProviderHttp.ClientName);
        var json = JsonSerializer.Serialize(new Dictionary<string, object?> { ["method"] = method, ["arguments"] = arguments ?? [] });
        _sessions.TryGetValue(key, out var sid);

        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/rpc")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (!string.IsNullOrEmpty(sid))
            {
                req.Headers.TryAddWithoutValidation("X-Transmission-Session-Id", sid);
            }

            if (s.Username.Length > 0)
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username}:{s.Password}")));
            }

            using var res = await client.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Conflict && attempt == 0 && res.Headers.TryGetValues("X-Transmission-Session-Id", out var ids))
            {
                sid = ids.First();
                _sessions[key] = sid;
                continue;
            }

            if (res.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new InvalidOperationException("Wrong username or password.");
            }

            if (!res.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Transmission answered HTTP {(int)res.StatusCode}");
            }

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var result = Str(doc.RootElement, "result");
            if (result != "success")
            {
                throw new InvalidOperationException($"Transmission reports: {result}");
            }

            return doc.RootElement.TryGetProperty("arguments", out var a) ? a.Clone() : default;
        }
    }
}
