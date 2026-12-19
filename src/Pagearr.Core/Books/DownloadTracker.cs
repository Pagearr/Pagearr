using System.Runtime.InteropServices;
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
    DateTime Grabbed);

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
        var clients = providers.All(ProviderKind.DownloadClient).ToDictionary(c => c.Id, c => c.Name);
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
                    d.Protocol.ToString().ToLowerInvariant(), clients.GetValueOrDefault(d.DownloadClientId, "?"), status,
                    live?.TotalSize ?? d.Size, live?.RemainingSize ?? d.Size, d.Message ?? live?.Message, d.Grabbed);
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
        return true;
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
            SetStatus(download.Id, DownloadStatus.ImportBlocked,
                $"Pagearr cannot see '{item.OutputPath}'. Mount the download folder into Pagearr at the same path, or add a remote path mapping.");
            return;
        }

        var files = (File.Exists(source) ? [source] : Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            .Select(f => (Path: f, Format: System.IO.Path.GetExtension(f).TrimStart('.').ToLowerInvariant()))
            .Where(f => profile.Rank(f.Format) != int.MaxValue && !System.IO.Path.GetFileName(f.Path).StartsWith('.'))
            .ToList();
        if (files.Count == 0)
        {
            SetStatus(download.Id, DownloadStatus.ImportBlocked, $"No {string.Join("/", profile.FormatList).ToUpperInvariant()} files in the download.");
            return;
        }

        // Ebooks: one file in the best format. Audiobooks: every file of the best format (multi-part books).
        var best = files.MinBy(f => profile.Rank(f.Format)).Format;
        var chosen = files.Where(f => f.Format == best).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (book.MediaType == MediaType.Book)
        {
            chosen = [chosen.MaxBy(f => new FileInfo(f.Path).Length)];
        }

        if (book.FileCount > 0 && profile.Rank(best) >= profile.Rank(book.Format))
        {
            SetStatus(download.Id, DownloadStatus.ImportBlocked, $"{best.ToUpperInvariant()} is not an upgrade over the {book.Format?.ToUpperInvariant()} on disk.");
            return;
        }

        SetStatus(download.Id, DownloadStatus.ImportPending, null);
        var imported = new List<(string Path, long Size, string Format)>();
        try
        {
            Directory.CreateDirectory(book.Path);
            var baseName = FileNames.Clean($"{book.AuthorName} - {book.Title}");
            for (var i = 0; i < chosen.Count; i++)
            {
                var name = chosen.Count == 1 ? $"{baseName}.{best}" : $"{baseName} - Part {i + 1:D2}.{best}";
                var target = FileNames.Inside(book.Path, name);
                Transfer(chosen[i].Path, target);
                imported.Add((target, new FileInfo(target).Length, best));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var file in imported)
            {
                TryDelete(file.Path);
            }

            SetStatus(download.Id, DownloadStatus.ImportBlocked, $"Import failed: {e.Message}");
            logger.LogWarning("Import of {Title} failed: {Error}", download.Title, e.Message);
            return;
        }

        books.ReplaceFiles(book, imported);
        SetStatus(download.Id, DownloadStatus.Imported, null);
        var label = $"{book.AuthorName} - {book.Title}";
        history.Add(HistoryEventType.Imported, book.MediaType, label, book.Id, message: $"{download.Title} → {book.Path}");
        notifications.Notify(NotificationEvent.Import, "Imported", $"{label} ({best.ToUpperInvariant()})");
        logger.LogInformation("Imported {Count} file(s) for {Book}", imported.Count, label);

        try
        {
            await client.MarkImportedAsync(clientDefinition.Settings, download.DownloadId, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning("Could not mark {Title} as imported in {Client}: {Error}", download.Title, clientDefinition.Name, e.Message);
        }

        // Like Sonarr: removal waits until the client says it can be removed (torrents: seed goal met).
        await RemoveIfDoneAsync(download with { Status = DownloadStatus.Imported }, item, clientDefinition, client, cancellationToken);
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
            notifications.Notify(NotificationEvent.DownloadFailed, "Download failed", $"{download.Title}\n{reason}");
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

    /// <summary>Hardlink when source and target are on the same filesystem, otherwise copy via a temporary file.</summary>
    private static void Transfer(string source, string target)
    {
        if (File.Exists(target))
        {
            File.Delete(target);
        }

        var linked = OperatingSystem.IsWindows() ? CreateHardLink(target, source, IntPtr.Zero) : link(source, target) == 0;
        if (!linked)
        {
            var temp = target + ".partial";
            File.Copy(source, temp, overwrite: true);
            File.Move(temp, target, overwrite: true);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("libc", SetLastError = true)]
#pragma warning disable SA1300, IDE1006 // libc function name
    private static extern int link(string oldPath, string newPath);
#pragma warning restore SA1300, IDE1006
}

public sealed class BookSearchTask(ReleaseService releases) : IPagearrTask
{
    public string Name => "BookSearch";

    public string DisplayName => "Search Missing Books";

    public TimeSpan DefaultInterval => TimeSpan.FromHours(6);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => releases.SearchMissingAsync(itemId, cancellationToken);
}

public sealed class CheckDownloadsTask(DownloadTracker tracker) : IPagearrTask
{
    public string Name => "CheckDownloads";

    public string DisplayName => "Check Download Clients";

    public TimeSpan DefaultInterval => TimeSpan.FromMinutes(1);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => tracker.CheckAsync(cancellationToken);
}
