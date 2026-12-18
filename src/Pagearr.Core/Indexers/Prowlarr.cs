using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

/// <summary>One entry searches all of Prowlarr's indexers.</summary>
public sealed class Prowlarr(IHttpClientFactory http) : Provider<ProwlarrSettings>, IIndexer
{
    public override ProviderKind Kind => ProviderKind.Indexer;

    public override string DisplayName => "Prowlarr";

    public override string? InfoLink => "https://prowlarr.com";

    public override string? ProtocolName => null;

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (ProwlarrSettings)settings;
        var cats = string.Concat(BookCategories.For(criteria.MediaType).Select(c => $"&categories={c}"));
        var ids = string.IsNullOrWhiteSpace(s.IndexerIds)
            ? string.Empty
            : string.Concat(s.IndexerIds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(i => $"&indexerIds={Uri.EscapeDataString(i)}"));
        using var request = Request(s, $"/api/v1/search?query={Uri.EscapeDataString(criteria.Query)}&type=search&limit=100{cats}{ids}");
        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Prowlarr returned {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }

        var items = await response.Content.ReadFromJsonAsync<List<Item>>(JsonSerializerOptions.Web, cancellationToken) ?? [];
        return [.. items.Select(Map).OfType<ReleaseInfo>()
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
}
