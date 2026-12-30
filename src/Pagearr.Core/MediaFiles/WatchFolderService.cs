using System.Globalization;
using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.Jobs;
using Pagearr.Core.RootFolders;

namespace Pagearr.Core.MediaFiles;

public sealed record WatchFolder
{
    public int Id { get; init; }

    public string Path { get; init; } = string.Empty;

    public MediaType MediaType { get; init; }

    public bool Accessible { get; init; }
}

public enum WatchedItemStatus
{
    /// <summary>No single book matched, or the import failed: waits for manual import.</summary>
    Pending = 1,
    Imported = 2,

    /// <summary>Skipped on purpose (not an upgrade, or dismissed by the user); seen again only when the files change.</summary>
    Ignored = 3,
}

public sealed record WatchedItem
{
    public int Id { get; init; }

    public int WatchFolderId { get; init; }

    public string Path { get; init; } = string.Empty;

    public string Fingerprint { get; init; } = string.Empty;

    public WatchedItemStatus Status { get; init; }

    public int? BookId { get; init; }

    public string? Message { get; init; }

    public DateTime Date { get; init; }

    public MediaType MediaType { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Watched folders, like a drop folder: books and audiobooks that another tool (or the user) puts there are matched against
/// the library and imported. Each top-level file or folder is one item. Items still being written are left alone.
/// </summary>
public sealed class WatchFolderService(DbConnectionFactory db, BookService books, ImportService importer, HistoryService history, RootFolderService rootFolders, ILogger<WatchFolderService> logger)
{
    /// <summary>A download is treated as finished once nothing in it changed for this long.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(1);

    private static readonly string[] IncompleteMarkers = [".part", ".partial", ".!qb", ".!ut", ".crdownload", ".tmp", ".nzb", "_unpack_", "_failed_"];

    private readonly SemaphoreSlim _scan = new(1, 1);
    private volatile bool _rescan;

    public event Action? FoldersChanged;

    public IReadOnlyList<WatchFolder> Folders()
    {
        using var connection = db.Open();
        return [.. connection.Query<WatchFolder>("SELECT \"Id\", \"Path\", \"MediaType\" FROM \"WatchFolders\" ORDER BY \"Path\"")
            .Select(f => f with { Accessible = Directory.Exists(f.Path) })];
    }

    public (WatchFolder? Folder, string? Error) Add(string? path, MediaType mediaType)
    {
        if (mediaType is not (MediaType.Book or MediaType.Audiobook))
        {
            return (null, "Watched folders are for books or audiobooks.");
        }

        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
        {
            return (null, "Enter an absolute path, e.g. /data/downloads/books. In Docker this is the path inside the container.");
        }

        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        if (!Directory.Exists(full))
        {
            return (null, $"Folder '{full}' does not exist. In Docker, check that it is mounted as a volume.");
        }

        if (rootFolders.All().FirstOrDefault(r => RootFolderService.SamePath(r.Path, full) || RootFolderService.IsInside(full, r.Path) || RootFolderService.IsInside(r.Path, full)) is { } root)
        {
            return (null, $"A watched folder cannot overlap the root folder '{root.Path}'; Pagearr would import its own library.");
        }

        if (Folders().Any(f => RootFolderService.SamePath(f.Path, full)))
        {
            return (null, "This folder is already watched.");
        }

        using (var connection = db.Open())
        {
            connection.Execute("INSERT INTO \"WatchFolders\" (\"Path\", \"MediaType\") VALUES (@full, @mediaType)", new { full, mediaType = (int)mediaType });
        }

        FoldersChanged?.Invoke();
        return (Folders().First(f => RootFolderService.SamePath(f.Path, full)), null);
    }

    /// <summary>Stops watching. Files in the folder are never touched.</summary>
    public bool Delete(int id)
    {
        using var connection = db.Open();
        connection.Execute("DELETE FROM \"WatchedItems\" WHERE \"WatchFolderId\" = @id", new { id });
        var deleted = connection.Execute("DELETE FROM \"WatchFolders\" WHERE \"Id\" = @id", new { id }) == 1;
        FoldersChanged?.Invoke();
        return deleted;
    }

    /// <summary>Items that wait for the user (no match, several matches or a failed import), newest first.</summary>
    public IReadOnlyList<WatchedItem> Pending()
    {
        using var connection = db.Open();
        return [.. connection.Query<WatchedItem>(
                "SELECT i.*, f.\"MediaType\" FROM \"WatchedItems\" i JOIN \"WatchFolders\" f ON f.\"Id\" = i.\"WatchFolderId\" WHERE i.\"Status\" = 1 ORDER BY i.\"Date\" DESC")
            .Where(i => File.Exists(i.Path) || Directory.Exists(i.Path))
            .Select(i => i with { Date = DateTime.SpecifyKind(i.Date, DateTimeKind.Utc) })];
    }

    public IReadOnlyList<ImportFile>? Files(int itemId) =>
        Pending().FirstOrDefault(i => i.Id == itemId) is { } item ? ImportService.Scan(item.Path, item.MediaType) : null;

    /// <summary>Imports files the user chose from a pending item into a book.</summary>
    public string? Import(int itemId, int bookId, IReadOnlyList<string> paths)
    {
        var item = Pending().FirstOrDefault(i => i.Id == itemId);
        var book = books.Get(bookId);
        if (item is null)
        {
            return "This item is no longer waiting for import.";
        }

        if (book is null || book.MediaType != item.MediaType)
        {
            return item.MediaType == MediaType.Book ? "Choose a book from your library." : "Choose an audiobook from your library.";
        }

        // Only files inside this item, so the API cannot be used to copy arbitrary files into the library.
        var available = ImportService.Scan(item.Path, item.MediaType).ToDictionary(f => f.Path, StringComparer.Ordinal);
        var chosen = paths.Select(p => available.GetValueOrDefault(p)).ToList();
        if (chosen.Count == 0 || chosen.Any(f => f is null))
        {
            return "Choose files from this item.";
        }

        var error = importer.Import(book, [.. chosen!], item.Path, item.Name, manual: true);
        SetStatus(item.Id, error is null ? WatchedItemStatus.Imported : WatchedItemStatus.Pending, book.Id, error);
        return error;
    }

    /// <summary>Dismisses a pending item; it comes back only if its files change.</summary>
    public bool Ignore(int itemId)
    {
        if (Pending().All(i => i.Id != itemId))
        {
            return false;
        }

        SetStatus(itemId, WatchedItemStatus.Ignored, null, "Dismissed by the user.");
        return true;
    }

    /// <summary>
    /// Asks for a scan. A queued scan command is merged with one that is already running, so this also makes
    /// a running scan go round once more and pick up what changed meanwhile.
    /// </summary>
    public void RequestScan(TaskManager tasks)
    {
        _rescan = true;
        tasks.Push("ScanWatchFolders", trigger: "event");
    }

    public async Task ScanAsync(CancellationToken cancellationToken)
    {
        await _scan.WaitAsync(cancellationToken);
        try
        {
            do
            {
                _rescan = false;
                ScanOnce(cancellationToken);
            }
            while (_rescan);
        }
        finally
        {
            _scan.Release();
        }
    }

    private void ScanOnce(CancellationToken cancellationToken)
    {
        foreach (var folder in Folders())
        {
            if (!folder.Accessible)
            {
                logger.LogWarning("Watched folder {Path} is not available", folder.Path);
                continue;
            }

            foreach (var (entry, name) in Entries(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Process(folder, entry, name);
            }
        }
    }

    private void Process(WatchFolder folder, FileSystemInfo entry, string itemName)
    {
        var files = ImportService.Scan(entry.FullName, folder.MediaType);
        if (files.Count == 0 || Fingerprint(entry) is not { } fingerprint)
        {
            return; // nothing to import, or still being written
        }

        using (var connection = db.Open())
        {
            var seen = connection.QuerySingleOrDefault<string>("SELECT \"Fingerprint\" FROM \"WatchedItems\" WHERE \"Path\" = @path", new { path = entry.FullName });
            if (seen == fingerprint)
            {
                return;
            }
        }

        var name = BookService.CleanTitle(itemName);
        var library = books.All(folder.MediaType);
        var candidates = library.Where(b => ReleaseTitle.Matches(name, b)).ToList();
        if (candidates.Count == 0)
        {
            // Drop folders often hold just the title; accept that only when one book fits.
            candidates = [.. library.Where(b => ReleaseTitle.Matches(name, b.Title, string.Empty))];
        }

        if (candidates.Count != 1)
        {
            var message = candidates.Count == 0
                ? "No book in the library matches this name. Add the book first, or import it manually."
                : $"Matches {candidates.Count} books ({string.Join(", ", candidates.Take(3).Select(b => b.Title))}). Choose one in a manual import.";
            Save(folder, entry.FullName, fingerprint, WatchedItemStatus.Pending, null, message);
            history.Add(HistoryEventType.ImportUnmatched, folder.MediaType, itemName, message: message);
            logger.LogInformation("Watched item {Name} needs a manual import: {Message}", entry.Name, message);
            return;
        }

        var book = candidates[0];
        var profile = books.Profile(book.QualityProfileId);
        var (chosen, error) = profile is null ? ([], "The book has no quality profile.") : ImportService.Choose(files, book, profile);
        if (error is not null)
        {
            // Already in the library at the same or better format: a duplicate, not a problem.
            var duplicate = book.FileCount > 0;
            Save(folder, entry.FullName, fingerprint, duplicate ? WatchedItemStatus.Ignored : WatchedItemStatus.Pending, book.Id, error);
            logger.LogInformation("Watched item {Name} not imported: {Error}", entry.Name, error);
            return;
        }

        error = importer.Import(book, chosen, entry.FullName, entry.Name, manual: false);
        Save(folder, entry.FullName, fingerprint, error is null ? WatchedItemStatus.Imported : WatchedItemStatus.Pending, book.Id, error);
    }

    /// <summary>
    /// Top-level files and folders, without hidden ones. A folder with only subfolders is read as Author/Title,
    /// so each subfolder is an item named "Author - Title".
    /// </summary>
    private static IEnumerable<(FileSystemInfo Entry, string Name)> Entries(WatchFolder folder)
    {
        foreach (var entry in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos().Where(e => !e.Name.StartsWith('.')))
        {
            if (entry is DirectoryInfo dir && !dir.EnumerateFiles().Any(f => !f.Name.StartsWith('.')) && dir.EnumerateDirectories().Any())
            {
                foreach (var child in dir.EnumerateDirectories().Where(d => !d.Name.StartsWith('.')))
                {
                    yield return (child, $"{dir.Name} - {child.Name}");
                }
            }
            else
            {
                yield return (entry, entry is FileInfo ? System.IO.Path.GetFileNameWithoutExtension(entry.Name) : entry.Name);
            }
        }
    }

    /// <summary>Total size and newest write time; null while anything looks incomplete or changed within <see cref="SettleTime"/>.</summary>
    internal static string? Fingerprint(FileSystemInfo entry)
    {
        IReadOnlyList<FileInfo> files = entry is FileInfo file
            ? [file]
            : [.. ((DirectoryInfo)entry).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })];
        if (files.Count == 0 || files.Any(f => IncompleteMarkers.Any(m => f.Name.Contains(m, StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        var newest = files.Max(f => f.LastWriteTimeUtc);
        if (newest > DateTime.UtcNow - SettleTime)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{files.Sum(f => f.Length)}:{newest.Ticks}");
    }

    private void Save(WatchFolder folder, string path, string fingerprint, WatchedItemStatus status, int? bookId, string? message)
    {
        using var connection = db.Open();
        var updated = connection.Execute(
            "UPDATE \"WatchedItems\" SET \"Fingerprint\" = @fingerprint, \"Status\" = @status, \"BookId\" = @bookId, \"Message\" = @message, \"Date\" = @now WHERE \"Path\" = @path",
            new { path, fingerprint, status = (int)status, bookId, message, now = DateTime.UtcNow });
        if (updated == 0)
        {
            connection.Execute(
                "INSERT INTO \"WatchedItems\" (\"WatchFolderId\", \"Path\", \"Fingerprint\", \"Status\", \"BookId\", \"Message\", \"Date\") VALUES (@id, @path, @fingerprint, @status, @bookId, @message, @now)",
                new { id = folder.Id, path, fingerprint, status = (int)status, bookId, message, now = DateTime.UtcNow });
        }
    }

    private void SetStatus(int id, WatchedItemStatus status, int? bookId, string? message)
    {
        using var connection = db.Open();
        connection.Execute("UPDATE \"WatchedItems\" SET \"Status\" = @status, \"BookId\" = @bookId, \"Message\" = @message, \"Date\" = @now WHERE \"Id\" = @id",
            new { id, status = (int)status, bookId, message, now = DateTime.UtcNow });
    }
}

/// <summary>Scans watched folders. Runs every 15 minutes and, through <see cref="WatchFolderMonitor"/>, soon after files appear.</summary>
public sealed class ScanWatchFoldersTask(WatchFolderService watchFolders) : IPagearrTask
{
    public string Name => "ScanWatchFolders";

    public string DisplayName => "Scan Watched Folders";

    public TimeSpan DefaultInterval => TimeSpan.FromMinutes(15);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => watchFolders.ScanAsync(cancellationToken);
}
