using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class DelugeSettings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 8112;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "URL Base", Advanced = true, HelpText = "Adds a prefix to the deluge json url, see http://[host]:[port]/[urlBase]/json")]
    public string UrlBase { get; set; } = string.Empty;

    [Field(5, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = "deluge";

    [Field(6, "Category", HelpText = "Adding a category specific to Pagearr avoids conflicts with unrelated downloads. Requires the Label plugin.")]
    public string Category { get; set; } = "pagearr";

    [Field(7, "Audiobook Category", HelpText = "Optional. Category for audiobooks, so they download to their own folder. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(8, "Post-Import Category", Advanced = true, HelpText = "Category for Pagearr to set after it has imported the download. Leave blank to disable.")]
    public string PostImportCategory { get; set; } = string.Empty;

    [Field(9, "Priority", Type = FieldType.Select, SelectOptions = ["0:Last", "1:First"], HelpText = "Priority to use when grabbing")]
    public string Priority { get; set; } = "0";

    [Field(10, "Add Paused", Type = FieldType.Checkbox)]
    public bool AddPaused { get; set; }

    public IEnumerable<(string Field, string Message)> Validate()
    {
        if (Port is < 1 or > 65535)
        {
            yield return (nameof(Port), "Port must be between 1 and 65535.");
        }
    }
}

public sealed class Deluge(IHttpClientFactory http) : Provider<DelugeSettings>, IDownloadClient
{
    private static readonly string[] Fields =
    [
        "name", "hash", "state", "progress", "total_size", "total_done", "save_path", "message", "is_finished", "ratio", "stop_ratio", "stop_at_ratio", "label", "download_payload_rate", "eta",
    ];

    private readonly ConcurrentDictionary<string, string> _sessions = new();
    private int _id;

    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "Deluge";

    public override string? InfoLink => "https://deluge-torrent.org";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (DelugeSettings)settings;
        var options = new Dictionary<string, object?> { ["add_paused"] = s.AddPaused };
        var hash = (file is not null ? TorrentInfo.InfoHash(file) : TorrentInfo.MagnetHash(release.DownloadUrl)).ToLowerInvariant();
        string? added = null;
        try
        {
            added = Str(file is not null
                ? await CallAsync(s, "core.add_torrent_file", ["release.torrent", Convert.ToBase64String(file), options], cancellationToken)
                : await CallAsync(s, "core.add_torrent_magnet", [release.DownloadUrl, options], cancellationToken));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already", StringComparison.OrdinalIgnoreCase))
        {
            // Deluge 2 answers with an error for a torrent it has, Deluge 1 with no hash.
        }

        if (added is null)
        {
            await CheckOwnAsync(s, hash, cancellationToken);
        }

        hash = (added ?? hash).ToLowerInvariant();

        var category = ((IDownloadClientSettings)s).CategoryFor(release.MediaType);
        if (!string.IsNullOrWhiteSpace(category))
        {
            await SetLabelAsync(s, hash, category, cancellationToken);
        }

        if (s.Priority == "1")
        {
            await CallAsync(s, "core.queue_top", [new[] { hash }], cancellationToken);
        }

        if (release.SeedRatio is { } ratio)
        {
            await CallAsync(s, "core.set_torrent_options", [new[] { hash }, new Dictionary<string, object?> { ["stop_at_ratio"] = true, ["stop_ratio"] = ratio }], cancellationToken);
        }

        return hash;
    }

    /// <summary>A failed import removes the download with its files, which must never hit someone else's torrent.</summary>
    private async Task CheckOwnAsync(DelugeSettings s, string hash, CancellationToken ct)
    {
        var found = await CallAsync(s, "core.get_torrents_status", [new Dictionary<string, object?> { ["id"] = new[] { hash } }, new[] { "label" }], ct);
        if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty(hash, out var torrent))
        {
            throw new InvalidOperationException("Deluge refused the torrent.");
        }

        var label = Str(torrent, "label") ?? string.Empty;
        if (label.Length == 0 || !((IDownloadClientSettings)s).AllCategories.Append(s.PostImportCategory).Contains(label, StringComparer.OrdinalIgnoreCase))
        {
            throw new DuplicateDownloadException($"Deluge already has this torrent {(label.Length == 0 ? "without a label" : $"with the label '{label}'")}, which Pagearr does not manage.");
        }
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (DelugeSettings)settings;
        var filter = new Dictionary<string, object?>();
        var categories = ((IDownloadClientSettings)s).AllCategories;
        if (categories.Count == 1 && !string.IsNullOrWhiteSpace(s.Category))
        {
            filter["label"] = s.Category.ToLowerInvariant();
        }

        var res = await CallAsync(s, "web.update_ui", [Fields, filter], cancellationToken);
        var items = new List<DownloadClientItem>();
        if (!res.TryGetProperty("torrents", out var torrents) || torrents.ValueKind != JsonValueKind.Object)
        {
            return items;
        }

        foreach (var prop in torrents.EnumerateObject())
        {
            var t = prop.Value;
            if (categories.Count > 1 && !categories.Contains(Str(t, "label") ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                continue; // two labels: the Deluge filter takes only one, so filter here
            }

            var state = Str(t, "state") ?? string.Empty;
            var finished = t.TryGetProperty("is_finished", out var f) && f.ValueKind == JsonValueKind.True;
            var total = Long(t, "total_size");
            var name = Str(t, "name") ?? string.Empty;
            var status = MapState(state, finished);
            items.Add(new DownloadClientItem(
                (Str(t, "hash") ?? prop.Name).ToLowerInvariant(),
                name,
                Str(t, "label"),
                total,
                Math.Max(0, total - Long(t, "total_done")),
                status,
                (Str(t, "save_path") ?? string.Empty).TrimEnd('/', '\\') + "/" + name,
                status == DownloadItemStatus.Warning ? Str(t, "message") : null,
                state == "Paused" && finished,
                Long(t, "download_payload_rate") is > 0 and var rate ? rate : null,
                Eta(t, "eta")));
        }

        return items;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken) =>
        await CallAsync((DelugeSettings)settings, "core.remove_torrent", [downloadId, deleteData], cancellationToken);

    public async Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        await CallAsync((DelugeSettings)settings, "core.pause_torrent", [new[] { downloadId }], cancellationToken);

    public async Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        await CallAsync((DelugeSettings)settings, "core.resume_torrent", [new[] { downloadId }], cancellationToken);

    private static TimeSpan? Eta(JsonElement t, string field) =>
        t.TryGetProperty(field, out var e) && e.ValueKind == JsonValueKind.Number && e.GetDouble() is > 0 and < 365 * 86400 and var seconds ? TimeSpan.FromSeconds(seconds) : null;

    public async Task MarkImportedAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken)
    {
        var s = (DelugeSettings)settings;
        if (!string.IsNullOrWhiteSpace(s.PostImportCategory))
        {
            await SetLabelAsync(s, downloadId, s.PostImportCategory, cancellationToken);
        }
    }

    protected override async Task<string?> TestAsync(DelugeSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(settings, "web.connected", [], cancellationToken);
            if (!string.IsNullOrWhiteSpace(settings.Category))
            {
                var plugins = await CallAsync(settings, "core.get_enabled_plugins", [], cancellationToken);
                if (plugins.ValueKind != JsonValueKind.Array || !plugins.EnumerateArray().Any(p => p.GetString() == "Label"))
                {
                    return "Enable the Label plugin in Deluge, or leave Category empty.";
                }
            }

            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    internal static DownloadItemStatus MapState(string state, bool isFinished) => state switch
    {
        "Error" => DownloadItemStatus.Warning, // usually the disk, not a bad release
        "Paused" => isFinished ? DownloadItemStatus.Completed : DownloadItemStatus.Paused,
        "Queued" or "Checking" or "Allocating" or "Moving" => DownloadItemStatus.Queued,
        "Seeding" => DownloadItemStatus.Completed,
        _ => DownloadItemStatus.Downloading,
    };

    private static string? Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? Str(v) : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private async Task SetLabelAsync(DelugeSettings s, string hash, string label, CancellationToken ct)
    {
        label = label.ToLowerInvariant();
        try
        {
            await CallAsync(s, "label.add", [label], ct);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("exist", StringComparison.OrdinalIgnoreCase))
        {
            // Label already exists; nothing to do.
        }

        await CallAsync(s, "label.set_torrent", [hash, label], ct);
    }

    /// <summary>Calls one JSON-RPC method with the session cookie; on "Not authenticated" logs in again once. Returns "result".</summary>
    private async Task<JsonElement> CallAsync(DelugeSettings s, string method, object?[] args, CancellationToken ct)
    {
        var baseUrl = ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase);
        var client = http.CreateClient(ProviderHttp.ClientName);
        if (!_sessions.TryGetValue($"{baseUrl}|{s.Password}", out var cookie))
        {
            cookie = await LoginAsync(client, s, baseUrl, ct);
        }

        for (var attempt = 0; ; attempt++)
        {
            var (root, _) = await PostAsync(client, baseUrl, cookie, method, args, ct);
            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e : (JsonElement?)null;
            if (error is { } err)
            {
                if (attempt == 0 && err.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt32() == 1)
                {
                    cookie = await LoginAsync(client, s, baseUrl, ct);
                    continue;
                }

                throw new InvalidOperationException($"Deluge reports: {Str(err, "message") ?? "unknown error"}");
            }

            return root.TryGetProperty("result", out var r) ? r : default;
        }
    }

    private async Task<string> LoginAsync(HttpClient client, DelugeSettings s, string baseUrl, CancellationToken ct)
    {
        var (root, setCookie) = await PostAsync(client, baseUrl, null, "auth.login", [s.Password], ct);
        if (!(root.TryGetProperty("result", out var ok) && ok.ValueKind == JsonValueKind.True) || setCookie is null)
        {
            throw new InvalidOperationException("Wrong password.");
        }

        _sessions[$"{baseUrl}|{s.Password}"] = setCookie;

        // The web UI must be connected to a daemon before core.* calls work.
        var connected = (await PostAsync(client, baseUrl, setCookie, "web.connected", [], ct)).Root;
        if (!(connected.TryGetProperty("result", out var c) && c.ValueKind == JsonValueKind.True))
        {
            var hosts = (await PostAsync(client, baseUrl, setCookie, "web.get_hosts", [], ct)).Root;
            if (!hosts.TryGetProperty("result", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0
                || list[0].ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("Deluge has no daemon to connect to.");
            }

            await PostAsync(client, baseUrl, setCookie, "web.connect", [list[0][0].GetString()], ct);
        }

        return setCookie;
    }

    private async Task<(JsonElement Root, string? Cookie)> PostAsync(HttpClient client, string baseUrl, string? cookie, string method, object?[] args, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["method"] = method, ["params"] = args, ["id"] = Interlocked.Increment(ref _id) });
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/json") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (cookie is not null)
        {
            req.Headers.TryAddWithoutValidation("Cookie", $"_session_id={cookie}");
        }

        using var res = await client.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Deluge answered HTTP {(int)res.StatusCode}");
        }

        string? setCookie = null;
        if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var c in cookies)
            {
                if (c.StartsWith("_session_id=", StringComparison.Ordinal))
                {
                    setCookie = c["_session_id=".Length..].Split(';')[0];
                }
            }
        }

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return (doc.RootElement.Clone(), setCookie);
    }
}
