using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class QBittorrentSettings : IDownloadClientSettings
{
    [Field(0, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(1, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 8080;

    [Field(2, "Use SSL", Type = FieldType.Checkbox, HelpText = "Use secure connection. See Options -> Web UI -> 'Use HTTPS instead of HTTP' in qBittorrent.")]
    public bool UseSsl { get; set; }

    [Field(3, "URL Base", Advanced = true, Placeholder = "/qbittorrent", HelpText = "Adds a prefix to the qBittorrent url, such as http://[host]:[port]/[urlBase]/api")]
    public string UrlBase { get; set; } = string.Empty;

    [Field(4, "Username")]
    public string Username { get; set; } = string.Empty;

    [Field(5, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = string.Empty;

    [Field(6, "Category", HelpText = "Adding a category specific to Pagearr avoids conflicts with unrelated non-Pagearr downloads. Using a category is optional, but strongly recommended.")]
    public string Category { get; set; } = "pagearr";

    [Field(7, "Audiobook Category", HelpText = "Optional. Category for audiobooks, so they download to their own folder. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(8, "Post-Import Category", Advanced = true, HelpText = "Category for Pagearr to set after it has imported the download. Pagearr will not remove torrents in that category even if seeding finished. Leave blank to keep same category.")]
    public string PostImportCategory { get; set; } = string.Empty;

    [Field(9, "Priority", Type = FieldType.Select, SelectOptions = ["0:Last", "1:First"], HelpText = "Priority to use when grabbing")]
    public int Priority { get; set; }

    [Field(10, "Initial State", Type = FieldType.Select, SelectOptions = ["0:Start", "1:Force Start", "2:Pause"], HelpText = "Initial state for torrents added to qBittorrent. Note that Forced Torrents do not abide by seed restrictions")]
    public int InitialState { get; set; }

    [Field(11, "Sequential Order", Type = FieldType.Checkbox, HelpText = "Download in sequential order (qBittorrent 4.1.0+)")]
    public bool SequentialOrder { get; set; }

    [Field(12, "First and Last First", Type = FieldType.Checkbox, HelpText = "Download first and last pieces first (qBittorrent 4.1.0+)")]
    public bool FirstAndLast { get; set; }

    [Field(13, "Content Layout", Type = FieldType.Select, SelectOptions = ["0:Default", "1:Original", "2:Create subfolder"], HelpText = "Whether to use qBittorrent's configured content layout, the original layout from the torrent or always create a subfolder (qBittorrent 4.3.2+)")]
    public int ContentLayout { get; set; }

    public IEnumerable<(string Field, string Message)> Validate()
    {
        if (Port is < 1 or > 65535)
        {
            yield return (nameof(Port), "Port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(Category))
        {
            yield return (nameof(Category), "Category is required.");
        }
    }
}

public sealed class QBittorrent(IHttpClientFactory http) : Provider<QBittorrentSettings>, IDownloadClient
{
    private readonly ConcurrentDictionary<string, string> _sessions = new();

    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "qBittorrent";

    public override string? InfoLink => "https://www.qbittorrent.org";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
        var fields = new List<KeyValuePair<string, string>> { new("category", ((IDownloadClientSettings)s).CategoryFor(release.MediaType)) };
        if (s.InitialState == 2)
        {
            // qBittorrent 4.x uses "paused", 5.x renamed it to "stopped".
            fields.Add(new("paused", "true"));
            fields.Add(new("stopped", "true"));
        }

        if (s.SequentialOrder)
        {
            fields.Add(new("sequentialDownload", "true"));
        }

        if (s.FirstAndLast)
        {
            fields.Add(new("firstLastPiecePrio", "true"));
        }

        if (s.ContentLayout is 1 or 2)
        {
            fields.Add(new("contentLayout", s.ContentLayout == 1 ? "Original" : "Subfolder"));
        }

        if (release.SeedRatio is { } ratio)
        {
            fields.Add(new("ratioLimit", ratio.ToString(CultureInfo.InvariantCulture)));
        }

        if (release.SeedTimeMinutes is { } minutes)
        {
            fields.Add(new("seedingTimeLimit", minutes.ToString(CultureInfo.InvariantCulture)));
        }

        string hash;
        Func<HttpContent> content;
        if (file is not null)
        {
            hash = TorrentInfo.InfoHash(file);
            content = () =>
            {
                var form = new MultipartFormDataContent();
                var part = new ByteArrayContent(file);
                part.Headers.ContentType = new("application/x-bittorrent");
                form.Add(part, "torrents", "release.torrent");
                foreach (var (k, v) in fields)
                {
                    form.Add(new StringContent(v), k);
                }

                return form;
            };
        }
        else
        {
            hash = TorrentInfo.MagnetHash(release.DownloadUrl);
            content = () => new FormUrlEncodedContent([.. fields, new("urls", release.DownloadUrl)]);
        }

        // qBittorrent refuses a torrent it already has: 5.2+ with HTTP 409, older versions with "Fails.".
        var body = await SendAsync(s, HttpMethod.Post, "/api/v2/torrents/add", content, cancellationToken, conflict: "Fails.");
        if (body.Trim() == "Fails.")
        {
            await AdoptAsync(s, hash, ((IDownloadClientSettings)s).CategoryFor(release.MediaType), cancellationToken);
        }

        if (s.Priority == 1)
        {
            await PostHashesAsync(s, "/api/v2/torrents/topPrio", hash, null, cancellationToken);
        }

        if (s.InitialState == 1)
        {
            await PostHashesAsync(s, "/api/v2/torrents/setForceStart", hash, ("value", "true"), cancellationToken);
        }

        return hash;
    }

    /// <summary>
    /// Uses a torrent that is already there, typically still seeding after its book was deleted. Only from Pagearr's own
    /// categories: a failed import removes the download with its files, which must never hit someone else's torrent.
    /// </summary>
    private async Task AdoptAsync(QBittorrentSettings s, string hash, string category, CancellationToken cancellationToken)
    {
        using var doc = JsonDocument.Parse(await SendAsync(s, HttpMethod.Get, $"/api/v2/torrents/info?hashes={hash}", null, cancellationToken));
        if (doc.RootElement.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("qBittorrent refused the torrent.");
        }

        var current = Str(doc.RootElement[0], "category") ?? string.Empty;
        if (current.Length == 0 || (current != s.PostImportCategory && !((IDownloadClientSettings)s).AllCategories.Contains(current)))
        {
            throw new DuplicateDownloadException($"qBittorrent already has this torrent {(current.Length == 0 ? "without a category" : $"in the category '{current}'")}, which Pagearr does not manage.");
        }

        if (current != category)
        {
            await PostHashesAsync(s, "/api/v2/torrents/setCategory", hash, ("category", category), cancellationToken);
        }
    }

    public async Task MarkImportedAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
        if (s.PostImportCategory.Length == 0 || ((IDownloadClientSettings)s).AllCategories.Contains(s.PostImportCategory))
        {
            return;
        }

        try
        {
            await SendAsync(s, HttpMethod.Post, "/api/v2/torrents/createCategory", () => new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["category"] = s.PostImportCategory,
            }), cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // 409 means the category already exists.
        }

        await PostHashesAsync(s, "/api/v2/torrents/setCategory", downloadId, ("category", s.PostImportCategory), cancellationToken);
    }

    private Task PostHashesAsync(QBittorrentSettings s, string path, string hash, (string Key, string Value)? extra, CancellationToken ct) =>
        SendAsync(s, HttpMethod.Post, path, () => new FormUrlEncodedContent(new Dictionary<string, string>(extra is { } e ? [new(e.Key, e.Value)] : [])
        {
            ["hashes"] = hash,
        }), ct);

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
        var categories = new List<string>(((IDownloadClientSettings)s).AllCategories);
        if (s.PostImportCategory.Length > 0 && !categories.Contains(s.PostImportCategory))
        {
            categories.Add(s.PostImportCategory);
        }

        var items = new List<DownloadClientItem>();
        foreach (var category in categories)
        {
            var body = await SendAsync(s, HttpMethod.Get, $"/api/v2/torrents/info?category={Uri.EscapeDataString(category)}", null, cancellationToken);
            using var doc = JsonDocument.Parse(body);
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                var state = Str(t, "state") ?? string.Empty;
                var path = Str(t, "content_path");
                var status = MapState(state);
                items.Add(new DownloadClientItem(
                    (Str(t, "hash") ?? string.Empty).ToLowerInvariant(),
                    Str(t, "name") ?? string.Empty,
                    Str(t, "category"),
                    Long(t, "size"),
                    Long(t, "amount_left"),
                    status,
                    string.IsNullOrEmpty(path) ? Str(t, "save_path") : path,
                    status == DownloadItemStatus.Warning ? $"qBittorrent reports: {state}" : null,
                    state is "pausedUP" or "stoppedUP" && !(s.PostImportCategory.Length > 0 && Str(t, "category") == s.PostImportCategory),
                    Long(t, "dlspeed") is > 0 and var rate ? rate : null,
                    Long(t, "eta") is > 0 and < 8640000 and var eta ? TimeSpan.FromSeconds(eta) : null));
            }
        }

        return items;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
        await SendAsync(s, HttpMethod.Post, "/api/v2/torrents/delete", () => new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["hashes"] = downloadId,
            ["deleteFiles"] = deleteData ? "true" : "false",
        }), cancellationToken);
    }

    // qBittorrent 5 renamed pause/resume to stop/start; older versions answer 404 to the new names.
    public Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        PostEitherAsync((QBittorrentSettings)settings, "/api/v2/torrents/stop", "/api/v2/torrents/pause", downloadId, cancellationToken);

    public Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        PostEitherAsync((QBittorrentSettings)settings, "/api/v2/torrents/start", "/api/v2/torrents/resume", downloadId, cancellationToken);

    private async Task PostEitherAsync(QBittorrentSettings s, string path, string legacyPath, string hash, CancellationToken ct)
    {
        try
        {
            await PostHashesAsync(s, path, hash, null, ct);
        }
        catch (InvalidOperationException)
        {
            await PostHashesAsync(s, legacyPath, hash, null, ct);
        }
    }

    protected override async Task<string?> TestAsync(QBittorrentSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(settings, HttpMethod.Get, "/api/v2/app/version", null, cancellationToken);
            var cats = await SendAsync(settings, HttpMethod.Get, "/api/v2/torrents/categories", null, cancellationToken);
            using var doc = JsonDocument.Parse(cats);
            foreach (var category in ((IDownloadClientSettings)settings).AllCategories.Where(c => !doc.RootElement.TryGetProperty(c, out _)))
            {
                await SendAsync(settings, HttpMethod.Post, "/api/v2/torrents/createCategory", () => new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["category"] = category,
                }), cancellationToken);
            }

            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    internal static DownloadItemStatus MapState(string state) => state switch
    {
        // Like Sonarr: disk and permission problems are not the release's fault, so it is not removed and blocklisted.
        "error" or "missingFiles" => DownloadItemStatus.Warning,
        "uploading" or "stalledUP" or "queuedUP" or "pausedUP" or "stoppedUP" or "forcedUP" or "checkingUP" => DownloadItemStatus.Completed,
        "pausedDL" or "stoppedDL" => DownloadItemStatus.Paused,
        "queuedDL" or "checkingDL" or "metaDL" or "allocating" or "checkingResumeData" => DownloadItemStatus.Queued,
        _ => DownloadItemStatus.Downloading,
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    /// <summary>Sends an authenticated request; on 403 logs in again once and retries. Returns the body.</summary>
    private async Task<string> SendAsync(QBittorrentSettings s, HttpMethod method, string path, Func<HttpContent>? content, CancellationToken ct, string? conflict = null)
    {
        var baseUrl = ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase);
        var key = $"{baseUrl}|{s.Username}|{s.Password}";
        var client = http.CreateClient(ProviderHttp.ClientName);
        // Like Sonarr: no credentials means qBittorrent bypasses auth for us (localhost or whitelisted subnet).
        var anonymous = string.IsNullOrWhiteSpace(s.Username) && string.IsNullOrWhiteSpace(s.Password);
        if (!_sessions.TryGetValue(key, out var sid))
        {
            sid = anonymous ? string.Empty : await LoginAsync(client, s, baseUrl, key, ct);
        }

        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, baseUrl + path) { Content = content?.Invoke() };
            req.Headers.Referrer = new Uri(baseUrl);
            if (sid.Length > 0)
            {
                req.Headers.TryAddWithoutValidation("Cookie", sid);
            }

            using var res = await client.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Forbidden && anonymous)
            {
                throw new InvalidOperationException("qBittorrent requires a login. Enter username and password, or allow Pagearr's address under qBittorrent's \"Bypass authentication for clients in whitelisted IP subnets\".");
            }

            if (res.StatusCode == HttpStatusCode.Forbidden && attempt == 0)
            {
                sid = await LoginAsync(client, s, baseUrl, key, ct);
                continue;
            }

            if (res.StatusCode == HttpStatusCode.Conflict && conflict is not null)
            {
                return conflict;
            }

            if (!res.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"qBittorrent answered HTTP {(int)res.StatusCode}");
            }

            return await res.Content.ReadAsStringAsync(ct);
        }
    }

    private async Task<string> LoginAsync(HttpClient client, QBittorrentSettings s, string baseUrl, string key, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/v2/auth/login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = s.Username,
                ["password"] = s.Password,
            }),
        };
        req.Headers.Referrer = new Uri(baseUrl);
        using var res = await client.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new InvalidOperationException("IP banned by qBittorrent after too many failed logins.");
        }

        // Up to 5.1: 200 with "Ok." or "Fails.". From 5.2: 204 or 401, and the cookie is QBT_SID_<port>.
        if (!res.IsSuccessStatusCode && res.StatusCode != HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException($"qBittorrent answered HTTP {(int)res.StatusCode}");
        }

        var body = (await res.Content.ReadAsStringAsync(ct)).Trim();
        if (res.StatusCode != HttpStatusCode.NoContent && body != "Ok.")
        {
            throw new InvalidOperationException("Wrong username or password.");
        }

        var sid = string.Empty;
        if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var c in cookies)
            {
                if (c.StartsWith("SID=", StringComparison.Ordinal) || c.StartsWith("QBT_SID", StringComparison.Ordinal))
                {
                    sid = c.Split(';')[0];
                }
            }
        }

        _sessions[key] = sid;
        return sid;
    }
}
