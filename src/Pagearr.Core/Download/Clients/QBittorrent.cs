using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class QBittorrentSettings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 8080;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "URL Base", Advanced = true, Placeholder = "/qbittorrent")]
    public string UrlBase { get; set; } = string.Empty;

    [Field(5, "Username")]
    public string Username { get; set; } = string.Empty;

    [Field(6, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = string.Empty;

    [Field(7, "Category", HelpText = "Pagearr only tracks downloads in this category")]
    public string Category { get; set; } = "pagearr";

    [Field(8, "Remove Completed Downloads", Type = FieldType.Checkbox, HelpText = "Remove torrents after import. Off keeps seeding.")]
    public bool RemoveCompletedDownloads { get; set; }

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

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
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
                form.Add(new StringContent(s.Category), "category");
                return form;
            };
        }
        else
        {
            hash = TorrentInfo.MagnetHash(release.DownloadUrl);
            content = () => new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["urls"] = release.DownloadUrl,
                ["category"] = s.Category,
            });
        }

        var body = await SendAsync(s, HttpMethod.Post, "/api/v2/torrents/add", content, cancellationToken);
        if (body.Trim() == "Fails.")
        {
            throw new InvalidOperationException("qBittorrent refused the torrent.");
        }

        return hash;
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (QBittorrentSettings)settings;
        var body = await SendAsync(s, HttpMethod.Get, $"/api/v2/torrents/info?category={Uri.EscapeDataString(s.Category)}", null, cancellationToken);
        using var doc = JsonDocument.Parse(body);
        var items = new List<DownloadClientItem>();
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            var state = Str(t, "state") ?? string.Empty;
            var path = Str(t, "content_path");
            items.Add(new DownloadClientItem(
                (Str(t, "hash") ?? string.Empty).ToLowerInvariant(),
                Str(t, "name") ?? string.Empty,
                Str(t, "category"),
                Long(t, "size"),
                Long(t, "amount_left"),
                MapState(state),
                string.IsNullOrEmpty(path) ? Str(t, "save_path") : path,
                MapState(state) == DownloadItemStatus.Failed ? $"qBittorrent reports: {state}" : null));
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

    protected override async Task<string?> TestAsync(QBittorrentSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(settings, HttpMethod.Get, "/api/v2/app/version", null, cancellationToken);
            var cats = await SendAsync(settings, HttpMethod.Get, "/api/v2/torrents/categories", null, cancellationToken);
            using var doc = JsonDocument.Parse(cats);
            if (!doc.RootElement.TryGetProperty(settings.Category, out _))
            {
                await SendAsync(settings, HttpMethod.Post, "/api/v2/torrents/createCategory", () => new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["category"] = settings.Category,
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
        "error" or "missingFiles" => DownloadItemStatus.Failed,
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
    private async Task<string> SendAsync(QBittorrentSettings s, HttpMethod method, string path, Func<HttpContent>? content, CancellationToken ct)
    {
        var baseUrl = ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase);
        var key = $"{baseUrl}|{s.Username}";
        var client = http.CreateClient(ProviderHttp.ClientName);
        if (!_sessions.TryGetValue(key, out var sid))
        {
            sid = await LoginAsync(client, s, baseUrl, key, ct);
        }

        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, baseUrl + path) { Content = content?.Invoke() };
            req.Headers.Referrer = new Uri(baseUrl);
            if (sid.Length > 0)
            {
                req.Headers.TryAddWithoutValidation("Cookie", $"SID={sid}");
            }

            using var res = await client.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Forbidden && attempt == 0)
            {
                sid = await LoginAsync(client, s, baseUrl, key, ct);
                continue;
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

        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"qBittorrent answered HTTP {(int)res.StatusCode}");
        }

        var body = (await res.Content.ReadAsStringAsync(ct)).Trim();
        if (body != "Ok.")
        {
            throw new InvalidOperationException("Wrong username or password.");
        }

        var sid = string.Empty;
        if (res.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var c in cookies)
            {
                if (c.StartsWith("SID=", StringComparison.Ordinal))
                {
                    sid = c[4..].Split(';')[0];
                }
            }
        }

        _sessions[key] = sid;
        return sid;
    }
}
