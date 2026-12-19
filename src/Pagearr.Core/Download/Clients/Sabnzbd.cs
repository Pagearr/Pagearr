using System.Globalization;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class SabnzbdSettings : IDownloadClientSettings
{
    [Field(0, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(1, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 8080;

    [Field(2, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(3, "URL Base", Advanced = true, HelpText = "Adds a prefix to the Sabnzbd url, such as http://[host]:[port]/[urlBase]/api")]
    public string UrlBase { get; set; } = string.Empty;

    [Field(4, "API Key", Type = FieldType.Password, Required = true, HelpText = "SABnzbd > Config > General")]
    public string ApiKey { get; set; } = string.Empty;

    [Field(5, "Username")]
    public string Username { get; set; } = string.Empty;

    [Field(6, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = string.Empty;

    [Field(7, "Category", HelpText = "Pagearr only tracks downloads in this category")]
    public string Category { get; set; } = "pagearr";

    [Field(8, "Audiobook Category", HelpText = "Optional. Category for audiobooks, so they download to their own folder. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(9, "Priority", Type = FieldType.Select, SelectOptions = ["-100:Default", "-2:Paused", "-1:Low", "0:Normal", "1:High", "2:Force"], HelpText = "Priority to use when grabbing")]
    public int Priority { get; set; } = -100;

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

public sealed class Sabnzbd(IHttpClientFactory http) : Provider<SabnzbdSettings>, IDownloadClient
{
    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "SABnzbd";

    public override string? InfoLink => "https://sabnzbd.org";

    public override string? ProtocolName => "usenet";

    public DownloadProtocol Protocol => DownloadProtocol.Usenet;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (SabnzbdSettings)settings;
        if (file is null)
        {
            throw new InvalidOperationException("SABnzbd needs an NZB file.");
        }

        var name = string.Concat(release.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".nzb";
        using var doc = await ApiAsync(s, $"mode=addfile&cat={Uri.EscapeDataString(((IDownloadClientSettings)s).CategoryFor(release.MediaType))}{(s.Priority != -100 ? $"&priority={s.Priority}" : string.Empty)}", () =>
        {
            var form = new MultipartFormDataContent();
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = new("application/x-nzb");
            form.Add(part, "name", name);
            form.Add(new StringContent(release.Title), "nzbname");
            return form;
        }, cancellationToken);
        if (doc.RootElement.TryGetProperty("nzo_ids", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0)
        {
            return ids[0].GetString() ?? throw new InvalidOperationException("SABnzbd returned no download id.");
        }

        throw new InvalidOperationException("SABnzbd returned no download id.");
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (SabnzbdSettings)settings;
        var items = new List<DownloadClientItem>();
        using (var q = await ApiAsync(s, "mode=queue", null, cancellationToken))
        {
            // SABnzbd downloads one job at a time and reports the speed for the whole queue.
            var speed = q.RootElement.TryGetProperty("queue", out var queue) && double.TryParse(Str(queue, "kbpersec"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kb)
                ? (long)(kb * 1024)
                : (long?)null;
            foreach (var slot in Slots(q.RootElement, "queue"))
            {
                if (!IsOurs(s, Str(slot, "cat")))
                {
                    continue;
                }

                var status = Str(slot, "status");
                items.Add(new DownloadClientItem(
                    Str(slot, "nzo_id") ?? string.Empty,
                    Str(slot, "filename") ?? string.Empty,
                    Str(slot, "cat"),
                    Mb(slot, "mb"),
                    Mb(slot, "mbleft"),
                    status switch
                    {
                        "Paused" => DownloadItemStatus.Paused,
                        "Downloading" => DownloadItemStatus.Downloading,
                        _ => DownloadItemStatus.Queued,
                    },
                    null,
                    null,
                    BytesPerSecond: status == "Downloading" ? speed : null,
                    Eta: TimeLeft(Str(slot, "timeleft"))));
            }
        }

        using (var h = await ApiAsync(s, "mode=history&limit=100", null, cancellationToken))
        {
            foreach (var slot in Slots(h.RootElement, "history"))
            {
                if (!IsOurs(s, Str(slot, "category")))
                {
                    continue;
                }

                var status = Str(slot, "status");
                var size = slot.TryGetProperty("bytes", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt64() : 0;
                var done = status == "Completed";
                var failed = status == "Failed";
                items.Add(new DownloadClientItem(
                    Str(slot, "nzo_id") ?? string.Empty,
                    Str(slot, "name") ?? string.Empty,
                    Str(slot, "category"),
                    size,
                    done ? 0 : size,
                    done ? DownloadItemStatus.Completed : failed ? DownloadItemStatus.Failed : DownloadItemStatus.Downloading,
                    done ? Str(slot, "storage") : null,
                    failed ? Str(slot, "fail_message") : null,
                    done));
            }
        }

        return items;
    }

    public async Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        (await ApiAsync((SabnzbdSettings)settings, $"mode=queue&name=pause&value={Uri.EscapeDataString(downloadId)}", null, cancellationToken)).Dispose();

    public async Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        (await ApiAsync((SabnzbdSettings)settings, $"mode=queue&name=resume&value={Uri.EscapeDataString(downloadId)}", null, cancellationToken)).Dispose();

    /// <summary>SABnzbd "timeleft" is h:mm:ss (hours can exceed 24) or d:hh:mm:ss.</summary>
    public static TimeSpan? TimeLeft(string? value)
    {
        var parts = value?.Split(':');
        if (parts is not { Length: 3 or 4 } || !parts.All(p => int.TryParse(p, out _)))
        {
            return null;
        }

        var n = parts.Select(int.Parse).ToArray();
        var eta = n.Length == 4 ? new TimeSpan(n[0], n[1], n[2], n[3]) : new TimeSpan(n[0], n[1], n[2]);
        return eta > TimeSpan.Zero ? eta : null;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken)
    {
        var s = (SabnzbdSettings)settings;
        var id = Uri.EscapeDataString(downloadId);
        bool inHistory;
        using (var h = await ApiAsync(s, "mode=history&limit=1000", null, cancellationToken))
        {
            inHistory = Slots(h.RootElement, "history").Any(x => Str(x, "nzo_id") == downloadId);
        }

        var cmd = inHistory
            ? $"mode=history&name=delete&value={id}&del_files={(deleteData ? 1 : 0)}"
            : $"mode=queue&name=delete&value={id}&del_files=1";
        using var _ = await ApiAsync(s, cmd, null, cancellationToken);
    }

    protected override async Task<string?> TestAsync(SabnzbdSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var v = await ApiAsync(settings, "mode=version", null, cancellationToken, withKey: false);
            using var q = await ApiAsync(settings, "mode=queue&limit=1", null, cancellationToken);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains("API Key", StringComparison.OrdinalIgnoreCase) ? "SABnzbd rejected the API key." : ex.Message;
        }
    }

    private static IEnumerable<JsonElement> Slots(JsonElement root, string section) =>
        root.TryGetProperty(section, out var sec) && sec.TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Array
            ? slots.EnumerateArray()
            : [];

    private static bool IsOurs(SabnzbdSettings s, string? category) =>
        ((IDownloadClientSettings)s).AllCategories.Any(c => string.Equals(category, c, StringComparison.OrdinalIgnoreCase));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Mb(JsonElement e, string name) =>
        double.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)(d * 1024 * 1024) : 0;

    private async Task<JsonDocument> ApiAsync(SabnzbdSettings s, string query, Func<HttpContent>? content, CancellationToken ct, bool withKey = true)
    {
        var url = $"{ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase)}/api?{query}{(withKey ? "&apikey=" + Uri.EscapeDataString(s.ApiKey) : string.Empty)}&output=json{(s.Username.Length > 0 ? $"&ma_username={Uri.EscapeDataString(s.Username)}&ma_password={Uri.EscapeDataString(s.Password)}" : string.Empty)}";
        using var req = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, url) { Content = content?.Invoke() };
        using var res = await http.CreateClient(ProviderHttp.ClientName).SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode && !body.TrimStart().StartsWith('{'))
        {
            throw new InvalidOperationException($"SABnzbd answered HTTP {(int)res.StatusCode}");
        }

        var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.False)
        {
            var error = Str(doc.RootElement, "error") ?? "unknown error";
            doc.Dispose();
            throw new InvalidOperationException($"SABnzbd: {error}");
        }

        return doc;
    }
}
