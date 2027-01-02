using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Common;

namespace Pagearr.Core.Providers;

// ----- HTTP -----

/// <summary>
/// HTTP for integrations the admin configured (Prowlarr, qBittorrent, SABnzbd ...). These often run on
/// localhost or the LAN, so unlike <see cref="Http.ExternalHttp"/> loopback is allowed. Redirects are not
/// followed automatically; 60 s timeout per request.
/// </summary>
public static class ProviderHttp
{
    public const string ClientName = "providers";

    public static void Register(IServiceCollection services) =>
        services.AddHttpClient(ClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(60);
                client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Pagearr", BuildInfo.Version.Split('+')[0]));
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
                UseCookies = false,
            });
}

// ----- Indexers -----

public enum DownloadProtocol
{
    Usenet = 1,
    Torrent = 2,
}

public sealed record ReleaseInfo
{
    public required string Guid { get; init; }

    public required string Title { get; init; }

    /// <summary>http(s) URL of the .torrent/.nzb, or a magnet: link.</summary>
    public required string DownloadUrl { get; init; }

    /// <summary>Only http(s): the UI links to it, and indexers are untrusted.</summary>
    public string? InfoUrl
    {
        get;
        init => field = Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? value : null;
    }

    public long Size { get; init; }

    public DateTime? PublishDate { get; init; }

    public required DownloadProtocol Protocol { get; init; }

    public int? Seeders { get; init; }

    public int? Peers { get; init; }

    public IReadOnlyList<int> Categories { get; init; } = [];

    /// <summary>Indexer name as shown to the user (for Prowlarr: the underlying indexer).</summary>
    public string Indexer { get; init; } = string.Empty;

    /// <summary>Id of the Pagearr indexer definition that returned the release.</summary>
    public int IndexerId { get; init; }

    /// <summary>Seed goals from the indexer settings (torrents), passed to clients that support them.</summary>
    public double? SeedRatio { get; init; }

    public int? SeedTimeMinutes { get; init; }

    /// <summary>Minimum seeders from the indexer settings; releases below are rejected.</summary>
    public int MinimumSeeders { get; init; } = 1;

    /// <summary>Media type of the item the release was grabbed for; download clients pick their category by it.</summary>
    public MediaType? MediaType { get; init; }
}

/// <param name="Query">Free-text query, normally "Author Title".</param>
/// <param name="Query">Empty asks for the newest releases (RSS).</param>
public sealed record SearchCriteria(string Query, string? Author, string? Title, MediaType MediaType);

/// <summary>Newznab/Torznab category numbers used for books.</summary>
public static class BookCategories
{
    public const int Books = 7000;
    public const int Ebook = 7020;
    public const int Comics = 7030;
    public const int Audiobook = 3030;

    public static int[] For(MediaType mediaType) => mediaType == MediaType.Audiobook ? [Audiobook] : [Books, Ebook];
}

public interface IIndexer : IProvider
{
    Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken);

    /// <summary>Cookie the site needs to hand out this torrent file. Read when grabbing, so it is never stored with or shown in a release.</summary>
    string? DownloadCookie(IProviderSettings settings, Uri url) => null;
}

// ----- Download clients -----

public enum DownloadItemStatus
{
    Queued,
    Paused,
    Downloading,
    Completed,
    Failed,
    Warning,
}

/// <param name="DownloadId">qBittorrent: lower-case info hash. SABnzbd: nzo_id.</param>
/// <param name="OutputPath">Path as the download client sees it (remote path mappings are applied by Pagearr).</param>
/// <param name="CanBeRemoved">Torrents: the seed goal is met (or the client stopped seeding), so removing is safe. Usenet: true when completed.</param>
/// <param name="BytesPerSecond">Current download speed, when the client reports it.</param>
/// <param name="Eta">Time left as the client estimates it.</param>
public sealed record DownloadClientItem(
    string DownloadId,
    string Title,
    string? Category,
    long TotalSize,
    long RemainingSize,
    DownloadItemStatus Status,
    string? OutputPath,
    string? Message,
    bool CanBeRemoved = false,
    long? BytesPerSecond = null,
    TimeSpan? Eta = null);

/// <summary>The client already has this download for something else. Not a fault in the client, so it is not paused.</summary>
public sealed class DuplicateDownloadException(string message) : Exception(message);

public interface IDownloadClient : IProvider
{
    DownloadProtocol Protocol { get; }

    /// <summary>
    /// Sends a release. <paramref name="file"/> is the .torrent/.nzb content fetched by Pagearr, or null for magnet links.
    /// Returns the client's download id.
    /// </summary>
    Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken);

    /// <summary>Items in Pagearr's category only.</summary>
    Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken);

    Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken);

    /// <summary>Called after a successful import (qBittorrent moves it to the post-import category). Default: nothing.</summary>
    Task MarkImportedAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>False for clients without a queue to pause (Blackhole).</summary>
    bool CanPause => true;

    Task PauseAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("This download client cannot pause downloads.");

    Task ResumeAsync(IProviderSettings settings, string downloadId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("This download client cannot resume downloads.");
}

/// <summary>Shared by download client settings: the category (or folder) Pagearr uses and tracks.</summary>
public interface IDownloadClientSettings : IProviderSettings
{
    string Category { get; }

    /// <summary>Optional category for audiobooks; empty uses <see cref="Category"/>.</summary>
    string AudiobookCategory { get; }

    string CategoryFor(MediaType? mediaType) =>
        mediaType == MediaType.Audiobook && !string.IsNullOrWhiteSpace(AudiobookCategory) ? AudiobookCategory : Category;

    /// <summary>Every category Pagearr tracks (without post-import).</summary>
    IReadOnlyList<string> AllCategories =>
        string.IsNullOrWhiteSpace(AudiobookCategory) || string.Equals(AudiobookCategory, Category, StringComparison.OrdinalIgnoreCase) ? [Category] : [Category, AudiobookCategory];
}

// ----- Notifications -----

public enum NotificationEvent
{
    Grab,
    Import,
    DownloadFailed,
    HealthIssue,
    Added,
    ImportFailed,
    Rename,
    Deleted,
    HealthRestored,
    ManualInteraction,
}

/// <param name="Book">The book it is about, null for health and tests.</param>
public sealed record NotificationMessage(NotificationEvent Event, string Title, string Body, Books.Book? Book = null);

public interface INotification : IProvider
{
    Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken);
}

/// <summary>Event switches shared by all notification settings (as in Sonarr's Connect).</summary>
public abstract class NotificationSettingsBase : IProviderSettings
{
    [Field(100, "On Grab", Type = FieldType.Checkbox, HelpText = "A release was sent to a download client.")]
    public bool OnGrab { get; set; } = true;

    [Field(101, "On Import", Type = FieldType.Checkbox, HelpText = "A book, audiobook or episode was imported.")]
    public bool OnImport { get; set; } = true;

    [Field(102, "On Download Failure", Type = FieldType.Checkbox)]
    public bool OnDownloadFailed { get; set; } = true;

    [Field(103, "On Health Issue", Type = FieldType.Checkbox)]
    public bool OnHealthIssue { get; set; }

    [Field(104, "On Added", Type = FieldType.Checkbox, HelpText = "Something new was added to the library.")]
    public bool OnAdded { get; set; }

    [Field(105, "On Import Failure", Type = FieldType.Checkbox, HelpText = "A finished download or watched file could not be imported.")]
    public bool OnImportFailed { get; set; } = true;

    [Field(106, "On Rename", Type = FieldType.Checkbox, HelpText = "Files were renamed to the naming format.")]
    public bool OnRename { get; set; }

    [Field(107, "On Delete", Type = FieldType.Checkbox, HelpText = "A book or one of its files was deleted.")]
    public bool OnDeleted { get; set; }

    [Field(108, "On Health Restored", Type = FieldType.Checkbox, HelpText = "A problem from On Health Issue is solved.")]
    public bool OnHealthRestored { get; set; }

    [Field(109, "On Manual Interaction Required", Type = FieldType.Checkbox, HelpText = "A download waits in the queue until you do something.")]
    public bool OnManualInteraction { get; set; }

    public bool Wants(NotificationEvent e) => e switch
    {
        NotificationEvent.Grab => OnGrab,
        NotificationEvent.Import => OnImport,
        NotificationEvent.DownloadFailed => OnDownloadFailed,
        NotificationEvent.HealthIssue => OnHealthIssue,
        NotificationEvent.Added => OnAdded,
        NotificationEvent.ImportFailed => OnImportFailed,
        NotificationEvent.Rename => OnRename,
        NotificationEvent.Deleted => OnDeleted,
        NotificationEvent.HealthRestored => OnHealthRestored,
        NotificationEvent.ManualInteraction => OnManualInteraction,
        _ => false,
    };

    public virtual IEnumerable<(string Field, string Message)> Validate() => [];
}

// ----- Metadata -----

public sealed record AuthorMetadata(string ForeignId, string Name);

/// <param name="ForeignId">Provider-prefixed id, e.g. "openlibrary:OL45804W".</param>
public sealed record BookMetadata(
    string ForeignId,
    string Title,
    IReadOnlyList<AuthorMetadata> Authors,
    int? Year,
    IReadOnlyList<string> Isbns,
    string? Description,
    string? CoverUrl,
    string? Language,
    string? Series,
    string Source)
{
    /// <summary>Other titles of the same book in the same language (Sonarr: alternate titles).</summary>
    public IReadOnlyList<string> AlternateTitles { get; init; } = [];

    /// <summary>Day of the first edition; null when only the year is known.</summary>
    public DateOnly? ReleaseDate { get; init; }

    public IReadOnlyList<string> Narrators { get; init; } = [];

    public int? RuntimeMinutes { get; init; }

    /// <summary>Place in the series, such as "2" or "2.5"; only set when the books of a series are listed.</summary>
    public string? SeriesPosition { get; init; }
}

public enum WorkSource
{
    Author = 1,
    Series = 2,

    /// <summary>A reading list; the id is its address.</summary>
    List = 3,
}

public interface IMetadataProvider : IProvider
{
    /// <summary>Start of the author ids whose books this provider can list; null when it cannot list them.</summary>
    string? AuthorPrefix => null;

    /// <summary>The only media type it has; it is asked before general sources for that type.</summary>
    MediaType? OnlyFor => null;

    Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken);

    /// <summary>Full details for an id this provider returned; null when unknown.</summary>
    Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken);

    /// <summary>The real books of an author (provider id), series (name) or reading list (address), without translations, collections and duplicates; null when unknown.</summary>
    Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken);
}
