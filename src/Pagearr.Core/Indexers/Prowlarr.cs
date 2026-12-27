using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

public sealed class ProwlarrSettings : IProviderSettings
{
    [Field(0, "URL", Type = FieldType.Url, Required = true, Placeholder = "http://prowlarr:9696")]
    public string BaseUrl { get; set; } = string.Empty;

    [Field(1, "API Key", Type = FieldType.Password, Required = true, HelpText = "Prowlarr > Settings > General")]
    public string ApiKey { get; set; } = string.Empty;

    [Field(2, "Indexer IDs", Advanced = true, HelpText = "Comma-separated Prowlarr indexer ids; empty = all")]
    public string IndexerIds { get; set; } = string.Empty;

    [Field(3, "Minimum Seeders", Type = FieldType.Number, Advanced = true, HelpText = "Minimum number of seeders required.")]
    public int MinimumSeeders { get; set; } = 1;

    [Field(4, "Seed Ratio", Type = FieldType.Number, Advanced = true, HelpText = "The ratio a torrent should reach before stopping, empty is download client's default. Ratio should be at least 1.0 and follow the indexers rules")]
    public double? SeedRatio { get; set; }

    [Field(5, "Seed Time", Type = FieldType.Number, Advanced = true, HelpText = "The time a torrent should be seeded before stopping, empty is download client's default")]
    public int? SeedTime { get; set; }
}

/// <summary>One entry searches all of Prowlarr's indexers, each on its own like Sonarr does, so one slow indexer cannot sink the search.</summary>
public sealed class Prowlarr(IHttpClientFactory http, ILogger<Prowlarr>? logger = null) : Provider<ProwlarrSettings>, IIndexer
{
    public override ProviderKind Kind => ProviderKind.Indexer;

    public override string DisplayName => "Prowlarr";

    public override string? InfoLink => "https://prowlarr.com";

    public override string? ProtocolName => null;

    /// <summary>How long one Prowlarr indexer may take before its results are skipped.</summary>
    public static TimeSpan IndexerTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (ProwlarrSettings)settings;
        var cats = string.Concat(BookCategories.For(criteria.MediaType).Select(c => $"&categories={c}"));
        var configured = s.IndexerIds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        IReadOnlyList<(string Id, string Name)> indexers = configured.Length > 0
            ? [.. configured.Select(i => (i, $"indexer {i}"))]
            : await EnabledIndexersAsync(s, rss: criteria.Query.Length == 0, cancellationToken);

        var results = await Task.WhenAll(indexers.Select(i => SearchOneAsync(s, i, $"/api/v1/search?query={Uri.EscapeDataString(criteria.Query)}&type=search&limit=100{cats}&indexerIds={Uri.EscapeDataString(i.Id)}", cancellationToken)));
        var failed = results.Where(r => r.Error is not null).ToList();
        if (failed.Count > 0 && failed.Count == results.Length)
        {
            throw new HttpRequestException("Every Prowlarr indexer failed: " + string.Join("; ", failed.Select(f => $"{f.Name}: {f.Error}")));
        }

        foreach (var f in failed)
        {
            logger?.LogWarning("Prowlarr indexer {Indexer} skipped: {Error}", f.Name, f.Error);
        }

        return [.. results.SelectMany(r => r.Releases)
            .Select(r => r.Protocol == DownloadProtocol.Torrent ? r with { MinimumSeeders = s.MinimumSeeders, SeedRatio = s.SeedRatio, SeedTimeMinutes = s.SeedTime } : r)];
    }

    protected override async Task<string?> TestAsync(ProwlarrSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            using var request = Request(settings, "/api/v1/system/status");
            using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
            return response.StatusCode == HttpStatusCode.Unauthorized ? "Prowlarr rejected the API key."
                : response.IsSuccessStatusCode ? null
                : $"Prowlarr returned {(int)response.StatusCode} {response.ReasonPhrase}.";
        }
        catch (HttpRequestException ex)
        {
            return ex.Message;
        }
    }

    private async Task<IReadOnlyList<(string Id, string Name)>> EnabledIndexersAsync(ProwlarrSettings s, bool rss, CancellationToken cancellationToken)
    {
        var list = await GetListAsync<IndexerResource>(s, "/api/v1/indexer", cancellationToken);

        // Prowlarr's sync profile decides whether an indexer may be used for RSS; some allow only a few requests a day.
        HashSet<int> withoutRss = rss
            ? [.. (await GetListAsync<AppProfileResource>(s, "/api/v1/appprofile", cancellationToken)).Where(p => !p.EnableRss).Select(p => p.Id)]
            : [];
        return [.. list.Where(i => i.Enable && (!rss || (i.SupportsRss && !withoutRss.Contains(i.AppProfileId)))).Select(i => (i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), i.Name ?? $"indexer {i.Id}"))];
    }

    private async Task<List<T>> GetListAsync<T>(ProwlarrSettings s, string path, CancellationToken cancellationToken)
    {
        using var request = Request(s, path);
        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Prowlarr returned {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<List<T>>(JsonSerializerOptions.Web, cancellationToken) ?? [];
    }

    private async Task<(string Name, IReadOnlyList<ReleaseInfo> Releases, string? Error)> SearchOneAsync(ProwlarrSettings s, (string Id, string Name) indexer, string path, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(IndexerTimeout);
        try
        {
            using var request = Request(s, path);
            using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return (indexer.Name, [], $"Prowlarr returned {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            var items = await response.Content.ReadFromJsonAsync<List<Item>>(JsonSerializerOptions.Web, timeout.Token) ?? [];
            return (indexer.Name, [.. items.Select(Map).OfType<ReleaseInfo>()], null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (indexer.Name, [], $"no answer within {IndexerTimeout.TotalSeconds:0} seconds");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return (indexer.Name, [], ex.Message);
        }
    }

    private static HttpRequestMessage Request(ProwlarrSettings s, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, s.BaseUrl.TrimEnd('/') + path);
        request.Headers.Add("X-Api-Key", s.ApiKey);
        return request;
    }

    private static ReleaseInfo? Map(Item i)
    {
        var download = i.DownloadUrl ?? i.MagnetUrl;
        if (string.IsNullOrWhiteSpace(download) || string.IsNullOrWhiteSpace(i.Title))
        {
            return null;
        }

        return new ReleaseInfo
        {
            Guid = i.Guid ?? download,
            Title = i.Title,
            DownloadUrl = download,
            InfoUrl = i.InfoUrl,
            Size = i.Size,
            PublishDate = i.PublishDate?.UtcDateTime,
            Protocol = string.Equals(i.Protocol, "usenet", StringComparison.OrdinalIgnoreCase) ? DownloadProtocol.Usenet : DownloadProtocol.Torrent,
            Seeders = i.Seeders,
            Peers = i.Seeders is { } se && i.Leechers is { } le ? se + le : null,
            Categories = [.. i.Categories?.Select(c => c.Id) ?? []],
            Indexer = i.Indexer ?? string.Empty,
        };
    }

    private sealed record Item(
        string? Guid,
        string? Title,
        long Size,
        DateTimeOffset? PublishDate,
        string? DownloadUrl,
        string? MagnetUrl,
        string? InfoUrl,
        string? Indexer,
        string? Protocol,
        int? Seeders,
        int? Leechers,
        List<Category>? Categories);

    private sealed record Category(int Id);

    private sealed record IndexerResource(int Id, string? Name, bool Enable, bool SupportsRss = true, int AppProfileId = 0);

    private sealed record AppProfileResource(int Id, bool EnableRss = true);
}
