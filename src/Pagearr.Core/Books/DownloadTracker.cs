using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.Jobs;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

public sealed record DownloadRecord
{
    public int Id { get; init; }

    public int BookId { get; init; }

    public int DownloadClientId { get; init; }

    public string DownloadId { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string? Indexer { get; init; }

    public DownloadProtocol Protocol { get; init; }

    public string? Format { get; init; }

    public long Size { get; init; }

    public DownloadStatus Status { get; init; }

    public string? Message { get; init; }

    public DateTime Grabbed { get; init; }

    public DateTime? Finished { get; init; }
}

public sealed record RemotePathMapping
{
    public int Id { get; init; }

    public string Host { get; init; } = string.Empty;

    public string RemotePath { get; init; } = string.Empty;

    public string LocalPath { get; init; } = string.Empty;
}

public sealed record BlocklistItem
{
    public int Id { get; init; }

    public int BookId { get; init; }

    public string BookTitle { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string? Indexer { get; init; }

    public DateTime Date { get; init; }

    public string? Reason { get; init; }
}

/// <summary>A tracked book download with live progress from the client, for the Queue page.</summary>
public sealed record BookQueueItem(
    int Id,
    int BookId,
    MediaType MediaType,
    string BookTitle,
    string AuthorName,
    string Title,
    string? Indexer,
    string Protocol,
    string Client,
    string Status,
    long Size,
    long Remaining,
    string? Message,
    DateTime Grabbed,
    long? BytesPerSecond,
    int? EtaSeconds,
    bool CanPause);

/// <summary>
/// Completed download handling, like Sonarr's CompletedDownloadService: polls the clients, imports finished
/// downloads into the book folder (hardlink when possible, else copy, so torrents keep seeding) and handles failures.
/// </summary>
public sealed class DownloadTracker(
    ProviderService providers,
    BookService books,
    DbConnectionFactory db,
    HistoryService history,
    NotificationService notifications,
    ConfigRepository config,
    ReleaseService releases,
    ImportService importer,
    ILogger<DownloadTracker> logger)
{
    private readonly Dictionary<int, DownloadClientItem> _live = [];

    public IReadOnlyList<DownloadRecord> Active()
    {
        using var connection = db.Open();
        return [.. connection.Query<DownloadRecord>("SELECT * FROM \"Downloads\" WHERE \"Status\" IN (1, 2, 5) ORDER BY \"Grabbed\"")
            .Select(d => d with { Grabbed = DateTime.SpecifyKind(d.Grabbed, DateTimeKind.Utc) })];
    }

    public IReadOnlyList<BookQueueItem> Queue()
    {
        var clients = providers.All(ProviderKind.DownloadClient).ToDictionary(c => c.Id);
        var bookList = books.All().ToDictionary(b => b.Id);
        lock (_live)
        {
            return [.. Active().Where(d => bookList.ContainsKey(d.BookId)).Select(d =>
            {
                var live = _live.GetValueOrDefault(d.Id);
                var book = bookList[d.BookId];
                var status = d.Status switch
                {
                    DownloadStatus.ImportBlocked => "importBlocked",
                    DownloadStatus.ImportPending => "importing",
                    _ => live?.Status.ToString().ToLowerInvariant() ?? "queued",
                };
                return new BookQueueItem(d.Id, d.BookId, book.MediaType, book.Title, book.AuthorName, d.Title, d.Indexer,
                    d.Protocol.ToString().ToLowerInvariant(), clients.GetValueOrDefault(d.DownloadClientId)?.Name ?? "?", status,
                    live?.TotalSize ?? d.Size, live?.RemainingSize ?? d.Size, d.Message ?? live?.Message, d.Grabbed,
                    live?.BytesPerSecond, (int?)live?.Eta?.TotalSeconds,
                    live is { Status: DownloadItemStatus.Queued or DownloadItemStatus.Downloading or DownloadItemStatus.Paused }
                        && clients.GetValueOrDefault(d.DownloadClientId)?.Provider is IDownloadClient { CanPause: true });
            })];
        }
    }

    /// <summary>Removes a download from the queue (and the client); optionally blocklists the release.</summary>
    public async Task<bool> RemoveAsync(int id, bool removeFromClient, bool blocklist, CancellationToken cancellationToken)
    {
        var download = Active().FirstOrDefault(d => d.Id == id);
        if (download is null)
        {
            return false;
        }

        if (removeFromClient && providers.Get(ProviderKind.DownloadClient, download.DownloadClientId) is { Provider: IDownloadClient client } definition)
        {
            try
            {
                await client.RemoveAsync(definition.Settings, download.DownloadId, deleteData: true, cancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
            {
                logger.LogWarning("Could not remove {Title} from {Client}: {Error}", download.Title, definition.Name, e.Message);
            }
        }

        if (blocklist)
        {
            Blocklist(download, "Removed from the queue by the user.");
        }

        SetStatus(download.Id, DownloadStatus.Removed, null);
        if (books.Get(download.BookId) is { } book)
        {
            history.Add(HistoryEventType.DownloadRemoved, book.MediaType, $"{book.AuthorName} - {book.Title}", book.Id,
                message: blocklist ? $"{download.Title} was removed from the queue and blocklisted." : $"{download.Title} was removed from the queue.");
        }

        return true;
    }

    /// <summary>Pauses or resumes a download in its client.</summary>
    public async Task<string?> SetPausedAsync(int id, bool paused, CancellationToken cancellationToken)
    {
        if (Active().FirstOrDefault(d => d.Id == id) is not { } download
            || providers.Get(ProviderKind.DownloadClient, download.DownloadClientId) is not { Provider: IDownloadClient client } definition)
        {
            return "This download is no longer in the queue.";
        }

        try
        {
            await (paused ? client.PauseAsync(definition.Settings, download.DownloadId, cancellationToken) : client.ResumeAsync(definition.Settings, download.DownloadId, cancellationToken));
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or NotSupportedException)
        {
            return e.Message;
        }

        lock (_live)
        {
            if (_live.TryGetValue(id, out var live))
            {
                _live[id] = live with { Status = paused ? DownloadItemStatus.Paused : DownloadItemStatus.Queued, BytesPerSecond = null, Eta = null };
            }
        }

        logger.LogInformation("{Action} {Title} in {Client}", paused ? "Paused" : "Resumed", download.Title, definition.Name);
        return null;
    }

    /// <summary>Puts a blocked import back so the next client check tries again (after the user fixed the cause).</summary>
    public bool RetryImport(int id)
    {
        if (Active().FirstOrDefault(d => d.Id == id && d.Status == DownloadStatus.ImportBlocked) is not { } download)
        {
            return false;
        }

        SetStatus(download.Id, DownloadStatus.Downloading, null);
        return true;
    }

    /// <summary>Media files in a finished download, for the manual import dialog.</summary>
    public (string? Source, IReadOnlyList<ImportFile> Files, string? Error) ManualImportFiles(int id)
    {
        var download = Active().FirstOrDefault(d => d.Id == id);
        var book = download is null ? null : books.Get(download.BookId);
        if (download is null || book is null)
        {
            return (null, [], "This download is no longer in the queue.");
        }

        DownloadClientItem? live;
        lock (_live)
        {
            live = _live.GetValueOrDefault(id);
        }

        var definition = providers.Get(ProviderKind.DownloadClient, download.DownloadClientId);
        var source = definition is null ? null : MapPath(definition, live?.OutputPath);
        if (source is null || (!File.Exists(source) && !Directory.Exists(source)))
        {
            return (source, [], live?.OutputPath is null
                ? "The download client has not reported where the files are yet."
                : $"Pagearr cannot see '{live.OutputPath}'. Mount the download folder into Pagearr at the same path, or add a remote path mapping.");
        }

        return (source, ImportService.Scan(source, book.MediaType), null);
    }

    /// <summary>Imports files the user chose from a download into a book (which may differ from the one grabbed).</summary>
    public async Task<string?> ManualImportAsync(int id, int bookId, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var (source, _, error) = ManualImportFiles(id);
        if (error is not null)
        {
            return error;
        }

        var book = books.Get(bookId);
        if (book is null)
        {
            return "Choose a book.";
        }

        // Only files from this download, so the API cannot be used to copy arbitrary files into the library.
        var available = ImportService.Scan(source!, book.MediaType).ToDictionary(f => f.Path, StringComparer.Ordinal);
        var chosen = paths.Select(p => available.GetValueOrDefault(p)).ToList();
        if (chosen.Any(f => f is null))
        {
            return "Some of the chosen files are not part of this download.";
        }

        var download = Active().First(d => d.Id == id);
        error = importer.Import(book, [.. chosen!], source!, download.Title, manual: true);
        if (error is not null)
        {
            SetStatus(download.Id, DownloadStatus.ImportBlocked, error);
            return error;
        }

        await FinishImportAsync(download, cancellationToken);
        return null;
    }

    public IReadOnlyList<RemotePathMapping> Mappings()
    {
        using var connection = db.Open();
        return [.. connection.Query<RemotePathMapping>("SELECT * FROM \"RemotePathMappings\" ORDER BY \"Host\", \"RemotePath\"")];
    }

    public (RemotePathMapping? Mapping, string? Error) AddMapping(string? host, string? remotePath, string? localPath)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(remotePath) || string.IsNullOrWhiteSpace(localPath))
        {
            return (null, "Host, remote path and local path are required.");
        }

        if (!System.IO.Path.IsPathFullyQualified(localPath) || !Directory.Exists(localPath))
        {
            return (null, $"Pagearr cannot see the local path {localPath}.");
        }

        using var connection = db.Open();
        var id = connection.ExecuteScalar<int>(
            "INSERT INTO \"RemotePathMappings\" (\"Host\", \"RemotePath\", \"LocalPath\") VALUES (@host, @remotePath, @localPath) RETURNING \"Id\"",
            new { host = host.Trim(), remotePath = remotePath.Trim(), localPath = localPath.Trim() });
        return (Mappings().First(m => m.Id == id), null);
    }

    public bool DeleteMapping(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"RemotePathMappings\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    public IReadOnlyList<BlocklistItem> BlocklistItems()
    {
        using var connection = db.Open();
        return [.. connection.Query<BlocklistItem>(
            "SELECT l.\"Id\", l.\"BookId\", b.\"Title\" AS \"BookTitle\", l.\"Title\", l.\"Indexer\", l.\"Date\", l.\"Reason\" FROM \"Blocklist\" l JOIN \"Books\" b ON b.\"Id\" = l.\"BookId\" ORDER BY l.\"Date\" DESC")
            .Select(i => i with { Date = DateTime.SpecifyKind(i.Date, DateTimeKind.Utc) })];
    }

    public bool DeleteBlocklistItem(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"Blocklist\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var options = config.DownloadClientOptions();
        foreach (var group in Active().Concat(ImportedAwaitingRemoval()).GroupBy(d => d.DownloadClientId))
        {
            if (providers.Get(ProviderKind.DownloadClient, group.Key) is not { Provider: IDownloadClient client } definition)
            {
                foreach (var d in group)
                {
                    SetStatus(d.Id, DownloadStatus.ImportBlocked, "The download client was deleted.");
                }

                continue;
            }

            IReadOnlyList<DownloadClientItem> items;
            try
            {
                items = await client.GetItemsAsync(definition.Settings, cancellationToken);
                providers.RecordSuccess(definition);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                providers.RecordFailure(definition, e.Message);
                continue;
            }

            foreach (var download in group)
            {
                var item = items.FirstOrDefault(i => string.Equals(i.DownloadId, download.DownloadId, StringComparison.OrdinalIgnoreCase));
                lock (_live)
                {
                    if (item is null)
                    {
                        _live.Remove(download.Id);
                    }
                    else
                    {
                        _live[download.Id] = item;
                    }
                }

                if (download.Status == DownloadStatus.Imported)
                {
                    if (item is null)
                    {
                        SetStatus(download.Id, DownloadStatus.Removed, "Removed from the download client.");
                    }
                    else
                    {
                        await RemoveIfDoneAsync(download, item, definition, client, cancellationToken);
                    }
                }
                else if (item is null)
                {
                    if (download.Grabbed < DateTime.UtcNow.AddHours(-1))
                    {
                        SetStatus(download.Id, DownloadStatus.ImportBlocked, $"Not found in {definition.Name} any more. Was it removed there?");
                    }
                }
                else if (item.Status == DownloadItemStatus.Failed)
                {
                    await FailAsync(download, item.Message ?? "The download client reported a failure.", definition, client, options, cancellationToken);
                }
                else if (item.Status == DownloadItemStatus.Completed && download.Status != DownloadStatus.ImportBlocked && options.EnableCompletedDownloadHandling)
                {
                    await ImportAsync(download, item, definition, client, cancellationToken);
                }
            }
        }
    }

    private async Task ImportAsync(DownloadRecord download, DownloadClientItem item, ProviderDefinition clientDefinition, IDownloadClient client, CancellationToken cancellationToken)
    {
        var book = books.Get(download.BookId);
        var profile = book is null ? null : books.Profile(book.QualityProfileId);
        if (book is null || profile is null)
        {
            SetStatus(download.Id, DownloadStatus.Removed, "The book was deleted.");
            return;
        }

        var source = MapPath(clientDefinition, item.OutputPath);
        if (source is null || (!File.Exists(source) && !Directory.Exists(source)))
        {
            Block(download, book,
                $"Pagearr cannot see '{item.OutputPath}'. Mount the download folder into Pagearr at the same path, or add a remote path mapping.");
            return;
        }

        var (chosen, error) = ImportService.Choose(ImportService.Scan(source, book.MediaType), book, profile);
        if (error is not null)
        {
            Block(download, book, error);
            return;
        }

        SetStatus(download.Id, DownloadStatus.ImportPending, null);
        error = importer.Import(book, chosen, source, download.Title, manual: false);
        if (error is not null)
        {
            Block(download, book, error);
            return;
        }

        await FinishImportAsync(download, cancellationToken, item, clientDefinition, client);
    }

    /// <summary>The import cannot go on without the user.</summary>
    private void Block(DownloadRecord download, Book book, string message)
    {
        SetStatus(download.Id, DownloadStatus.ImportBlocked, message);
        notifications.Notify(NotificationEvent.ManualInteraction, "Manual interaction required", $"{download.Title}\n{message}", book);
    }

    /// <summary>After an import: tell the client (post-import category) and remove it when it may be removed, like Sonarr.</summary>
    private async Task FinishImportAsync(DownloadRecord download, CancellationToken cancellationToken, DownloadClientItem? item = null, ProviderDefinition? clientDefinition = null, IDownloadClient? client = null)
    {
        SetStatus(download.Id, DownloadStatus.Imported, null);
        clientDefinition ??= providers.Get(ProviderKind.DownloadClient, download.DownloadClientId);
        client ??= clientDefinition?.Provider as IDownloadClient;
        if (clientDefinition is null || client is null)
        {
            return;
        }

        try
        {
            await client.MarkImportedAsync(clientDefinition.Settings, download.DownloadId, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning("Could not mark {Title} as imported in {Client}: {Error}", download.Title, clientDefinition.Name, e.Message);
        }

        // Like Sonarr: removal waits until the client says it can be removed (torrents: seed goal met); later checks retry.
        if (item is not null)
        {
            await RemoveIfDoneAsync(download with { Status = DownloadStatus.Imported }, item, clientDefinition, client, cancellationToken);
        }
    }

    private async Task RemoveIfDoneAsync(DownloadRecord download, DownloadClientItem item, ProviderDefinition clientDefinition, IDownloadClient client, CancellationToken cancellationToken)
    {
        if (!clientDefinition.RemoveCompletedDownloads || !(item.CanBeRemoved || download.Protocol == DownloadProtocol.Usenet))
        {
            return;
        }

        try
        {
            // Like Sonarr (RemoveItem(item, true)): the library has its own hardlink or copy, so the client's files go too.
            await client.RemoveAsync(clientDefinition.Settings, download.DownloadId, deleteData: true, cancellationToken);
            SetStatus(download.Id, DownloadStatus.Removed, "Imported and removed from the download client.");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning("Could not remove {Title} from {Client}: {Error}", download.Title, clientDefinition.Name, e.Message);
        }
    }

    private async Task FailAsync(DownloadRecord download, string reason, ProviderDefinition clientDefinition, IDownloadClient client, DownloadClientOptions options, CancellationToken cancellationToken)
    {
        SetStatus(download.Id, DownloadStatus.Failed, reason);
        Blocklist(download, reason);
        var book = books.Get(download.BookId);
        if (book is not null)
        {
            history.Add(HistoryEventType.DownloadFailed, book.MediaType, $"{book.AuthorName} - {book.Title}", book.Id, message: $"{download.Title}: {reason}");
            notifications.Notify(NotificationEvent.DownloadFailed, "Download failed", $"{download.Title}\n{reason}", book);
        }

        if (clientDefinition.RemoveFailedDownloads)
        {
            try
            {
                await client.RemoveAsync(clientDefinition.Settings, download.DownloadId, deleteData: true, cancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
            {
                logger.LogWarning("Could not remove failed {Title} from {Client}: {Error}", download.Title, clientDefinition.Name, e.Message);
            }
        }

        // Sonarr's "Redownload Failed": search again; the failed release is blocklisted now.
        if (book is { Monitored: true } && options.AutoRedownloadFailed)
        {
            await releases.SearchMissingAsync(book.Id, cancellationToken);
        }
    }

    private IReadOnlyList<DownloadRecord> ImportedAwaitingRemoval()
    {
        using var connection = db.Open();
        return [.. connection.Query<DownloadRecord>(
            "SELECT * FROM \"Downloads\" WHERE \"Status\" = 3 AND \"Protocol\" = 2 AND \"Finished\" > @since",
            new { since = DateTime.UtcNow.AddDays(-30) })];
    }

    private void Blocklist(DownloadRecord download, string reason)
    {
        using var connection = db.Open();
        connection.Execute("INSERT INTO \"Blocklist\" (\"BookId\", \"Title\", \"Indexer\", \"Date\", \"Reason\") VALUES (@BookId, @Title, @Indexer, @now, @reason)",
            new { download.BookId, download.Title, download.Indexer, now = DateTime.UtcNow, reason });
    }

    private void SetStatus(int id, DownloadStatus status, string? message)
    {
        using var connection = db.Open();
        var finished = status is DownloadStatus.Imported or DownloadStatus.Failed or DownloadStatus.Removed ? DateTime.UtcNow : (DateTime?)null;
        connection.Execute("UPDATE \"Downloads\" SET \"Status\" = @status, \"Message\" = @message, \"Finished\" = @finished WHERE \"Id\" = @id",
            new { id, status = (int)status, message, finished });
        if (finished is not null)
        {
            lock (_live)
            {
                _live.Remove(id);
            }
        }
    }

    /// <summary>Applies remote path mappings (client path → path inside Pagearr) for the client's host.</summary>
    private string? MapPath(ProviderDefinition client, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var host = (client.Settings.GetType().GetProperty("Host")?.GetValue(client.Settings) as string) ?? string.Empty;
        using var connection = db.Open();
        var mapping = connection.Query<(string Host, string RemotePath, string LocalPath)>(
                "SELECT \"Host\", \"RemotePath\", \"LocalPath\" FROM \"RemotePathMappings\"")
            .Where(m => string.Equals(m.Host, host, StringComparison.OrdinalIgnoreCase) && path.StartsWith(m.RemotePath, StringComparison.Ordinal))
            .OrderByDescending(m => m.RemotePath.Length)
            .FirstOrDefault();
        return mapping.RemotePath is null ? path : System.IO.Path.Combine(mapping.LocalPath, path[mapping.RemotePath.Length..].TrimStart('/', '\\'));
    }
}

public sealed class BookSearchTask(ReleaseService releases) : IPagearrTask
{
    public string Name => "BookSearch";

    public string DisplayName => "Search Missing Books";

    public TimeSpan DefaultInterval => TimeSpan.FromHours(6);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => releases.SearchMissingAsync(itemId, cancellationToken);
}

/// <summary>"Search All" on Wanted: every missing book now, also those the scheduled search looked for a moment ago.</summary>
public sealed class MissingBookSearchTask(ReleaseService releases) : IPagearrTask
{
    public string Name => "MissingBookSearch";

    public string DisplayName => "Search All Missing Books";

    public TimeSpan DefaultInterval => TimeSpan.Zero;

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => releases.SearchMissingAsync(null, cancellationToken, everyBook: true);
}

public sealed class RssSyncTask(ReleaseService releases) : IPagearrTask
{
    public string Name => "RssSync";

    public string DisplayName => "RSS Sync";

    public TimeSpan DefaultInterval => TimeSpan.FromMinutes(15);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => releases.RssSyncAsync(cancellationToken);
}

public sealed class CheckDownloadsTask(DownloadTracker tracker) : IPagearrTask
{
    public string Name => "CheckDownloads";

    public string DisplayName => "Check Download Clients";

    public TimeSpan DefaultInterval => TimeSpan.FromMinutes(1);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => tracker.CheckAsync(cancellationToken);
}
