using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Indexers;

public abstract class TorrentSiteSettings : IProviderSettings
{
    [Field(90, "Minimum Seeders", Type = FieldType.Number, HelpText = "Minimum number of seeders required.")]
    public int MinimumSeeders { get; set; } = 1;

    [Field(91, "Seed Ratio", Type = FieldType.Number, HelpText = "The ratio a torrent should reach before stopping, empty is download client's default. Ratio should be at least 1.0 and follow the indexers rules")]
    public double? SeedRatio { get; set; }

    [Field(92, "Seed Time", Type = FieldType.Number, HelpText = "The time a torrent should be seeded before stopping, empty is download client's default")]
    public int? SeedTime { get; set; }
}

/// <summary>A torrent site with its own search, asked directly instead of through Torznab.</summary>
public abstract class TorrentSite<TSettings> : Provider<TSettings>, IIndexer
    where TSettings : TorrentSiteSettings, new()
{
    public override ProviderKind Kind => ProviderKind.Indexer;

    public override string? ProtocolName => "torrent";

    public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var s = (TSettings)settings;
        return [.. (await FindAsync(s, criteria, cancellationToken))
            .Select(r => r with { MinimumSeeders = s.MinimumSeeders, SeedRatio = s.SeedRatio, SeedTimeMinutes = s.SeedTime })];
    }

    public virtual string? DownloadCookie(IProviderSettings settings, Uri url) => null;

    protected abstract Task<IEnumerable<ReleaseInfo>> FindAsync(TSettings s, SearchCriteria criteria, CancellationToken cancellationToken);

    protected override async Task<string?> TestAsync(TSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await FindAsync(settings, new(string.Empty, null, null, MediaType.Book), cancellationToken);
            return null;
        }
        catch (JsonException)
        {
            return "The site did not answer with a search result. Check the URL.";
        }
        catch (HttpRequestException ex)
        {
            return ex.Message;
        }
    }

    protected static string[] Split(string list) => list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    protected static DateTime? Date(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
}

public sealed class MyAnonamouseSettings : TorrentSiteSettings
{
    [Field(0, "URL", Type = FieldType.Url, Required = true, Advanced = true)]
    public string BaseUrl { get; set; } = "https://www.myanonamouse.net";

    [Field(1, "Session ID", Type = FieldType.Password, Required = true, HelpText = "The mam_id of a session made under Preferences > Security on the site. It must allow the IP address Pagearr uses.")]
    public string MamId { get; set; } = string.Empty;

    [Field(2, "Search Type", Type = FieldType.Select, SelectOptions = ["all:All torrents", "active:Only active", "fl:Freeleech", "fl-VIP:Freeleech or VIP", "VIP:VIP", "nVIP:Not VIP"])]
    public string SearchType { get; set; } = "all";
}

public sealed partial class MyAnonamouse(IHttpClientFactory http) : TorrentSite<MyAnonamouseSettings>
{
    // The site's own numbers for its ebook and audiobook categories, without comics, magazines and sheet music.
    private static readonly int[] Ebooks = [14, 60, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 80, 81, 82, 90, 91, 92, 94, 95, 96, 101, 102, 103, 104, 107, 109, 112, 115, 118, 120];
    private static readonly int[] Audiobooks = [13, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 83, 84, 85, 87, 88, 89, 97, 98, 99, 100, 106, 108, 111, 119];

    public override string DisplayName => "MyAnonamouse";

    public override string? InfoLink => "https://www.myanonamouse.net";

    public override string? DownloadCookie(IProviderSettings settings, Uri url)
    {
        var s = (MyAnonamouseSettings)settings;
        return IndexerFeed.SameHost(s.BaseUrl, url) ? $"mam_id={s.MamId}" : null;
    }

    protected override async Task<IEnumerable<ReleaseInfo>> FindAsync(MyAnonamouseSettings s, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var root = s.BaseUrl.TrimEnd('/');
        var audio = criteria.MediaType == MediaType.Audiobook;
        var query = Uri.EscapeDataString(NotWord().Replace(criteria.Query, " ").Trim());
        var cats = string.Concat((audio ? Audiobooks : Ebooks).Select((c, i) => $"&tor[cat][{i}]={c}"));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{root}/tor/js/loadSearchJSONbasic.php?tor[text]={query}&tor[searchType]={Uri.EscapeDataString(s.SearchType)}"
            + $"&tor[srchIn][title]=true&tor[srchIn][author]=true&tor[searchIn]=torrents&tor[sortType]=default&tor[startNumber]=0&perpage=100{cats}");
        request.Headers.TryAddWithoutValidation("Cookie", $"mam_id={s.MamId}");
        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException("MyAnonamouse rejected the session ID. It may have expired or belong to another IP address.", null, response.StatusCode);
        }

        IndexerFeed.EnsureSuccess(response);
        var result = await response.Content.ReadFromJsonAsync<Result>(JsonSerializerOptions.Web, cancellationToken);
        if (result?.Data is null)
        {
            return result?.Error?.StartsWith("Nothing returned", StringComparison.OrdinalIgnoreCase) == true
                ? []
                : throw new HttpRequestException($"Indexer error: {result?.Error ?? result?.Message ?? "no result"}");
        }

        return result.Data.Select(t => new ReleaseInfo
        {
            Guid = $"{root}/t/{t.Id}",
            InfoUrl = $"{root}/t/{t.Id}",
            Title = Title(t),
            DownloadUrl = $"{root}/tor/download.php?tid={t.Id}",
            Size = IndexerFeed.ParseSize(t.Size),
            PublishDate = Date(t.Added),
            Protocol = DownloadProtocol.Torrent,
            Seeders = t.Seeders,
            Peers = t.Seeders + t.Leechers,
            Categories = [audio ? BookCategories.Audiobook : BookCategories.Ebook],
        });
    }

    /// <summary>The site keeps author, language and format apart from the title; Pagearr reads them from the release name.</summary>
    private static string Title(Torrent t)
    {
        string[] authors = [];
        try
        {
            authors = [.. JsonSerializer.Deserialize<Dictionary<string, string>>(string.IsNullOrWhiteSpace(t.AuthorInfo) ? "{}" : t.AuthorInfo)!.Values.Take(5)];
        }
        catch (JsonException)
        {
            // An unreadable author only makes the match stricter.
        }

        var by = authors.Length > 0 ? $" by {string.Join(", ", authors)}" : string.Empty;
        var flags = string.Join(" / ", new[] { t.LanguageCode, t.Filetype?.ToUpperInvariant() }.Where(f => !string.IsNullOrWhiteSpace(f)));
        return WebUtility.HtmlDecode($"{t.Title}{by}{(flags.Length > 0 ? $" [{flags}]" : string.Empty)}");
    }

    [GeneratedRegex(@"\W+")]
    private static partial Regex NotWord();

    private sealed record Result(string? Error, string? Message, List<Torrent>? Data);

    // JsonElement: a title such as "1984" comes as a number.
    private sealed record Torrent(
        int Id,
        JsonElement Title,
        [property: JsonPropertyName("author_info")] string? AuthorInfo,
        [property: JsonPropertyName("lang_code")] string? LanguageCode,
        string? Filetype,
        string? Size,
        string? Added,
        int Seeders,
        int Leechers);
}

public sealed class FileListSettings : TorrentSiteSettings
{
    [Field(0, "URL", Type = FieldType.Url, Required = true, Advanced = true)]
    public string BaseUrl { get; set; } = "https://filelist.io";

    [Field(1, "Username", Required = true)]
    public string Username { get; set; } = string.Empty;

    [Field(2, "Passkey", Type = FieldType.Password, Required = true)]
    public string Passkey { get; set; } = string.Empty;

    [Field(3, "Categories", HelpText = "Comma-separated category numbers on the site. Leave blank to not use this indexer for books")]
    public string Categories { get; set; } = "29,16";

    [Field(4, "Audiobook Categories", HelpText = "Comma-separated category numbers on the site. Leave blank to not use this indexer for audiobooks")]
    public string AudiobookCategories { get; set; } = string.Empty;
}

public sealed class FileList(IHttpClientFactory http) : TorrentSite<FileListSettings>
{
    public override string DisplayName => "FileList.io";

    public override string? InfoLink => "https://filelist.io";

    protected override async Task<IEnumerable<ReleaseInfo>> FindAsync(FileListSettings s, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var cats = Split(criteria.MediaType == MediaType.Audiobook ? s.AudiobookCategories : s.Categories);
        if (cats.Length == 0)
        {
            return [];
        }

        var root = s.BaseUrl.TrimEnd('/');
        var action = criteria.Query.Length > 0 ? $"search-torrents&type=name&query={Uri.EscapeDataString(criteria.Query)}" : "latest-torrents";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{root}/api.php?action={action}&category={Uri.EscapeDataString(string.Join(',', cats))}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.Username.Trim()}:{s.Passkey.Trim()}")));
        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        IndexerFeed.EnsureSuccess(response);
        var torrents = await response.Content.ReadFromJsonAsync<List<Torrent>>(JsonSerializerOptions.Web, cancellationToken) ?? [];
        return torrents.Select(t => new ReleaseInfo
        {
            Guid = $"FileList-{t.Id}",
            Title = t.Name,
            DownloadUrl = $"{root}/download.php?id={t.Id}&passkey={Uri.EscapeDataString(s.Passkey.Trim())}",
            InfoUrl = $"{root}/details.php?id={t.Id}",
            Size = t.Size,
            PublishDate = Date(t.UploadDate),
            Protocol = DownloadProtocol.Torrent,
            Seeders = t.Seeders,
            Peers = t.Seeders + t.Leechers,
        });
    }

    private sealed record Torrent(int Id, string Name, long Size, int Seeders, int Leechers, [property: JsonPropertyName("upload_date")] string? UploadDate);
}

public sealed class NyaaSettings : TorrentSiteSettings
{
    [Field(0, "URL", Type = FieldType.Url, Required = true)]
    public string BaseUrl { get; set; } = "https://nyaa.si";

    [Field(1, "Categories", HelpText = "3_0 Literature, 3_1 English-translated. Leave blank to not use this indexer for books")]
    public string Categories { get; set; } = "3_0";

    [Field(2, "Audiobook Categories", HelpText = "3_0 Literature, 2_0 Audio. Leave blank to not use this indexer for audiobooks")]
    public string AudiobookCategories { get; set; } = "3_0,2_0";
}

public sealed partial class Nyaa(IHttpClientFactory http) : TorrentSite<NyaaSettings>
{
    public override string DisplayName => "Nyaa";

    public override string? InfoLink => "https://nyaa.si";

    protected override async Task<IEnumerable<ReleaseInfo>> FindAsync(NyaaSettings s, SearchCriteria criteria, CancellationToken cancellationToken)
    {
        var audio = criteria.MediaType == MediaType.Audiobook;
        var found = new List<ReleaseInfo>();
        foreach (var category in Split(audio ? s.AudiobookCategories : s.Categories))
        {
            var doc = await IndexerFeed.GetAsync(http, $"{s.BaseUrl.TrimEnd('/')}/?page=rss&f=0&c={Uri.EscapeDataString(category)}&q={Uri.EscapeDataString(criteria.Query)}", null, cancellationToken);
            found.AddRange(doc.Descendants("item").Select(i => IndexerFeed.Parse(i, DownloadProtocol.Torrent, plainRss: true)).OfType<ReleaseInfo>());
        }

        // Audiobooks have no category of their own; without this, ebooks and music would pass as audiobooks.
        return audio ? found.Where(r => AudiobookWords().IsMatch(r.Title)) : found;
    }

    [GeneratedRegex(@"\b(audio\s?books?|m4b)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AudiobookWords();
}
