using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class NzbgetSettings : IDownloadClientSettings
{
    [Field(1, "Host", Required = true)]
    public string Host { get; set; } = "localhost";

    [Field(2, "Port", Type = FieldType.Number)]
    public int Port { get; set; } = 6789;

    [Field(3, "Use SSL", Type = FieldType.Checkbox)]
    public bool UseSsl { get; set; }

    [Field(4, "URL Base", Advanced = true, HelpText = "Adds a prefix to the nzbget url, such as http://[host]:[port]/[urlBase]/jsonrpc")]
    public string UrlBase { get; set; } = string.Empty;

    [Field(5, "Username")]
    public string Username { get; set; } = "nzbget";

    [Field(6, "Password", Type = FieldType.Password)]
    public string Password { get; set; } = "tegbzn6789";

    [Field(7, "Category", HelpText = "Pagearr only tracks downloads in this category")]
    public string Category { get; set; } = "pagearr";

    [Field(8, "Audiobook Category", HelpText = "Optional. Category for audiobooks, so they download to their own folder. Empty uses Category.")]
    public string AudiobookCategory { get; set; } = string.Empty;

    [Field(9, "Priority", Type = FieldType.Select, SelectOptions = ["-100:Very Low", "-50:Low", "0:Normal", "50:High", "100:Very High", "900:Force"])]
    public int Priority { get; set; }

    [Field(10, "Add Paused", Type = FieldType.Checkbox)]
    public bool AddPaused { get; set; }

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

public sealed class Nzbget(IHttpClientFactory http) : Provider<NzbgetSettings>, IDownloadClient
{
    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "NZBGet";

    public override string? InfoLink => "https://nzbget.com";

    public override string? ProtocolName => "usenet";

    public DownloadProtocol Protocol => DownloadProtocol.Usenet;

    public async Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (NzbgetSettings)settings;
        if (file is null)
        {
            throw new InvalidOperationException("NZBGet needs an NZB file.");
        }

        using var doc = await RpcAsync(s, "append",
        [
            release.Title + ".nzb", Convert.ToBase64String(file), ((IDownloadClientSettings)s).CategoryFor(release.MediaType), s.Priority, false, s.AddPaused, string.Empty, 0, "SCORE",
            new[] { new Dictionary<string, string> { ["*Unpack:"] = "yes" } },
        ], cancellationToken);
        var id = doc.RootElement.ValueKind == JsonValueKind.Number ? doc.RootElement.GetInt32() : 0;
        return id > 0 ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : throw new InvalidOperationException("NZBGet refused the NZB.");
    }

    public async Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (NzbgetSettings)settings;
        var items = new List<DownloadClientItem>();
        using (var q = await RpcAsync(s, "listgroups", [0], cancellationToken))
        {
            foreach (var e in Entries(q.RootElement).Where(e => IsOurs(s, Str(e, "Category"))))
            {
                var status = Str(e, "Status") ?? string.Empty;
                items.Add(new DownloadClientItem(
                    Id(e),
                    Str(e, "NZBName") ?? string.Empty,
                    Str(e, "Category"),
                    Size(e, "FileSize"),
                    Size(e, "RemainingSize"),
                    status switch
                    {
                        "PAUSED" => DownloadItemStatus.Paused,
                        "QUEUED" => DownloadItemStatus.Queued,
                        _ => DownloadItemStatus.Downloading,
                    },
                    null,
                    null));
            }
        }

        using (var h = await RpcAsync(s, "history", [false], cancellationToken))
        {
            foreach (var e in Entries(h.RootElement).Where(e => IsOurs(s, Str(e, "Category"))))
            {
                var status = Str(e, "Status") ?? string.Empty;
                var ok = status.StartsWith("SUCCESS", StringComparison.OrdinalIgnoreCase);
                var failed = status.StartsWith("FAILURE", StringComparison.OrdinalIgnoreCase) || status.StartsWith("DELETED", StringComparison.OrdinalIgnoreCase);
                var warning = status.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase);
                var size = Size(e, "FileSize");
                items.Add(new DownloadClientItem(
                    Id(e),
                    Str(e, "Name") ?? string.Empty,
                    Str(e, "Category"),
                    size,
                    0,
                    ok ? DownloadItemStatus.Completed : warning ? DownloadItemStatus.Warning : failed ? DownloadItemStatus.Failed : DownloadItemStatus.Downloading,
                    Str(e, "DestDir"),
                    failed ? status : null,
                    ok));
            }
        }

        return items;
    }

    public async Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken)
    {
        var s = (NzbgetSettings)settings;
        if (!int.TryParse(downloadId, out var id))
        {
            return;
        }

        bool inQueue;
        using (var q = await RpcAsync(s, "listgroups", [0], cancellationToken))
        {
            inQueue = Entries(q.RootElement).Any(e => Id(e) == downloadId);
        }

        var command = inQueue
            ? (deleteData ? "GroupFinalDelete" : "GroupDelete")
            : (deleteData ? "HistoryFinalDelete" : "HistoryDelete");
        using var _ = await RpcAsync(s, "editqueue", [command, string.Empty, new[] { id }], cancellationToken);
    }

    public Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) => EditAsync((NzbgetSettings)settings, "GroupPause", downloadId, cancellationToken);

    public Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) => EditAsync((NzbgetSettings)settings, "GroupResume", downloadId, cancellationToken);

    private async Task EditAsync(NzbgetSettings s, string command, string downloadId, CancellationToken ct)
    {
        if (int.TryParse(downloadId, out var id))
        {
            using var _ = await RpcAsync(s, "editqueue", [command, string.Empty, new[] { id }], ct);
        }
    }

    protected override async Task<string?> TestAsync(NzbgetSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var v = await RpcAsync(settings, "version", [], cancellationToken);
            using var c = await RpcAsync(settings, "config", [], cancellationToken);
            var names = Entries(c.RootElement)
                .Where(e => Str(e, "Name") is { } n && n.StartsWith("Category", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".Name", StringComparison.OrdinalIgnoreCase))
                .Select(e => Str(e, "Value"))
                .ToList();
            var missing = ((IDownloadClientSettings)settings).AllCategories.FirstOrDefault(cat => !names.Contains(cat, StringComparer.OrdinalIgnoreCase));
            return missing is null ? null : $"Category '{missing}' does not exist in NZBGet. Add it under Settings > Categories.";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    private static IEnumerable<JsonElement> Entries(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : [];

    private static bool IsOurs(NzbgetSettings s, string? category) =>
        ((IDownloadClientSettings)s).AllCategories.Any(c => string.Equals(category, c, StringComparison.OrdinalIgnoreCase));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Id(JsonElement e) =>
        e.TryGetProperty("NZBID", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    /// <summary>Bytes from the Lo/Hi pair (unsigned 32-bit halves), falling back to the MB field.</summary>
    private static long Size(JsonElement e, string prefix) =>
        e.TryGetProperty(prefix + "Hi", out _) || e.TryGetProperty(prefix + "Lo", out _)
            ? (Num(e, prefix + "Hi") << 32) + (Num(e, prefix + "Lo") & 0xFFFFFFFFL)
            : Num(e, prefix + "MB") * 1024 * 1024;

    private async Task<JsonDocument> RpcAsync(NzbgetSettings s, string method, object?[] args, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{ClientUrl.Base(s.Host, s.Port, s.UseSsl, s.UrlBase)}/jsonrpc")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { method, @params = args }), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username}:{s.Password}")));
        using var res = await http.CreateClient(ProviderHttp.ClientName).SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException("Wrong username or password.");
        }

        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"NZBGet answered HTTP {(int)res.StatusCode}");
        }

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
        {
            throw new InvalidOperationException($"NZBGet: {Str(err, "message") ?? "unknown error"}");
        }

        return JsonDocument.Parse(doc.RootElement.TryGetProperty("result", out var r) ? r.GetRawText() : "null");
    }
}
