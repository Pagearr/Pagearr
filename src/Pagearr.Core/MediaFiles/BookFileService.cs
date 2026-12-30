using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.Jobs;
using Pagearr.Core.RootFolders;

namespace Pagearr.Core.MediaFiles;

public sealed record RenamePreview(int BookFileId, string ExistingPath, string NewPath);

/// <summary>Keeps book files and the database in step: renames to the naming format and rescans the disk (Sonarr: RenameEpisodeFileService and DiskScanService).</summary>
public sealed class BookFileService(
    BookService books,
    RootFolderService rootFolders,
    HistoryService history,
    ConfigRepository config,
    NotificationService notifications,
    MetadataFileService metadataFiles,
    DbConnectionFactory db,
    ILogger<BookFileService> logger)
{
    private const string TemporaryExtension = ".renaming";

    /// <summary>Files whose name differs from the naming format.</summary>
    public IReadOnlyList<RenamePreview> Preview(Book book)
    {
        var options = config.NamingOptions();
        if (!options.RenameBooks)
        {
            return [];
        }

        return [.. books.Files(book.Id)
            .GroupBy(f => f.Format)
            // Two ebooks of one format are different editions, not parts; no name fits both.
            .Where(g => book.MediaType == MediaType.Audiobook || g.Count() == 1)
            .SelectMany(g =>
            {
                var files = g.OrderBy(f => BookNaming.SortKey(f.Path), StringComparer.Ordinal).ToList();
                var names = BookNaming.FileNamesFor(options, book, [.. files.Select(f => f.Path)]);
                return files.Select((f, i) => new RenamePreview(f.Id, f.Path, FileNames.Inside(book.Path, names[i])));
            })
            .Where(p => p.ExistingPath != p.NewPath)];
    }

    /// <summary>Renames the book's files. All of them or none: a failure puts every file back.</summary>
    public void Rename(Book book)
    {
        lock (books.FileLock(book.Id))
        {
            var changes = Preview(book);
            if (changes.Count == 0)
            {
                return;
            }

            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var sources = changes.Select(c => c.ExistingPath).ToHashSet(comparer);
            if (changes.FirstOrDefault(c => File.Exists(c.NewPath) && !sources.Contains(c.NewPath)) is { } taken)
            {
                throw new IOException($"'{taken.NewPath}' already exists.");
            }

            // Two steps, so files can swap names.
            var done = new Stack<(string From, string To)>();
            try
            {
                foreach (var change in changes)
                {
                    Move(change.ExistingPath, change.NewPath + TemporaryExtension);
                }

                foreach (var change in changes)
                {
                    Move(change.NewPath + TemporaryExtension, change.NewPath);
                }

                using var connection = db.Open();
                using var transaction = connection.BeginTransaction();
                foreach (var change in changes)
                {
                    // Paths may be unique per row, and files can swap them.
                    connection.Execute("UPDATE \"BookFiles\" SET \"Path\" = @path WHERE \"Id\" = @BookFileId", new { path = change.NewPath + TemporaryExtension, change.BookFileId }, transaction);
                }

                foreach (var change in changes)
                {
                    connection.Execute("UPDATE \"BookFiles\" SET \"Path\" = @NewPath WHERE \"Id\" = @BookFileId", new { change.NewPath, change.BookFileId }, transaction);
                }

                transaction.Commit();
            }
            catch
            {
                while (done.TryPop(out var move))
                {
                    try
                    {
                        File.Move(move.To, move.From);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        logger.LogError("Could not move {To} back to {From}: {Error}", move.To, move.From, e.Message);
                    }
                }

                throw;
            }

            BookService.DeleteEmptyFolders(book.Path, includeRoot: false);
            notifications.Notify(Providers.NotificationEvent.Rename, "Files renamed", $"{book.AuthorName} - {book.Title}", book);
            foreach (var change in changes)
            {
                history.Add(HistoryEventType.FileRenamed, book.MediaType, $"{book.AuthorName} - {book.Title}", book.Id, message: $"{change.ExistingPath} → {change.NewPath}");
            }

            void Move(string from, string to)
            {
                File.Move(from, to);
                done.Push((from, to));
            }
        }
    }

    /// <summary>Moves files that were matched to the wrong book (Sonarr: Manage Episodes). All of them or none.</summary>
    /// <returns>What is wrong with the request, or null when the files were moved.</returns>
    public string? MoveTo(Book target, Book source, IReadOnlyList<int> fileIds)
    {
        if (source.Id == target.Id || source.MediaType != target.MediaType)
        {
            return "Choose another book of the same media type.";
        }

        var label = $"{target.AuthorName} - {target.Title}";
        var done = new Stack<(BookFile File, string To)>();
        // Always the lowest id first, so two moves in opposite directions cannot wait for each other.
        lock (books.FileLock(Math.Min(source.Id, target.Id)))
        {
            lock (books.FileLock(Math.Max(source.Id, target.Id)))
            {
                var files = books.Files(source.Id).Where(f => fileIds.Contains(f.Id)).ToList();
                if (files.Count == 0 || files.Count != fileIds.Distinct().Count())
                {
                    return "Some of the files no longer belong to this book. Reload the page.";
                }

                var names = files.Select(f => Path.GetFileName(f.Path)).ToList();
                if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count || names.FirstOrDefault(n => File.Exists(FileNames.Inside(target.Path, n))) is not null)
                {
                    return "A file with the same name is already there. Rename or delete it first.";
                }

                try
                {
                    FilePermissions.CreateFolder(target.Path, config.MediaManagementOptions().ChmodFolder, logger);
                    foreach (var file in files)
                    {
                        var to = FileNames.Inside(target.Path, Path.GetFileName(file.Path));
                        File.Move(file.Path, to);
                        done.Push((file, to));
                    }

                    using var connection = db.Open();
                    using var transaction = connection.BeginTransaction();
                    foreach (var (file, to) in done)
                    {
                        connection.Execute("UPDATE \"BookFiles\" SET \"BookId\" = @bookId, \"Path\" = @to WHERE \"Id\" = @Id", new { bookId = target.Id, to, file.Id }, transaction);
                    }

                    transaction.Commit();
                }
                catch (Exception e)
                {
                    foreach (var (file, to) in done)
                    {
                        try
                        {
                            File.Move(to, file.Path);
                        }
                        catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                        {
                            logger.LogError("Could not move {To} back to {From}: {Error}", to, file.Path, undo.Message);
                        }
                    }

                    if (e is IOException or UnauthorizedAccessException)
                    {
                        return e.Message;
                    }

                    throw;
                }

                BookService.DeleteEmptyFolders(source.Path, includeRoot: false);
            }
        }

        foreach (var (file, to) in done)
        {
            history.Add(HistoryEventType.FileRenamed, target.MediaType, label, target.Id, message: $"Moved from {source.AuthorName} - {source.Title}: {file.Path} → {to}");
        }

        try
        {
            Rename(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Moved the files to {Book}, but could not rename them: {Error}", label, e.Message);
        }

        return null;
    }

    /// <summary>Finds files that were deleted from, changed on or added to the disk outside Pagearr.</summary>
    public void Rescan(int? bookId)
    {
        var all = books.All();
        foreach (var book in all.Where(b => bookId is null || b.Id == bookId))
        {
            try
            {
                lock (books.FileLock(book.Id))
                {
                    Rescan(book, all);
                }
            }
            catch (Exception e) when (bookId is null && e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Skipped {Path}: {Error}", book.Path, e.Message);
            }
        }
    }

    private void Rescan(Book book, IReadOnlyList<Book> all)
    {
        var known = books.Files(book.Id);
        var missing = known.Where(f => !File.Exists(f.Path)).ToList();
        foreach (var file in missing)
        {
            EnsureReadable(file.Path);
        }

        var nested = all.Where(b => b.Id != book.Id && RootFolderService.IsInside(b.Path, book.Path)).Select(b => b.Path).ToList();
        var profile = books.Profile(book.QualityProfileId);
        var found = Directory.Exists(book.Path)
            ? BookService.ScanFiles(book.Path, book.MediaType)
                .Where(f => !Path.GetRelativePath(book.Path, f.Path).Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith('.')))
                .Where(f => !nested.Any(n => RootFolderService.IsInside(f.Path, n)))
                .ToList()
            : [];

        // After looking for the files: an unmounted disk leaves an empty or missing root folder, and nothing was deleted then.
        var root = rootFolders.All().FirstOrDefault(r => RootFolderService.IsInside(book.Path, r.Path))
            ?? throw new IOException($"'{book.Path}' is not in a root folder.");
        if (!Directory.Exists(root.Path) || !Directory.EnumerateFileSystemEntries(root.Path).Any())
        {
            throw new IOException($"Root folder '{root.Path}' is missing or empty.");
        }

        var label = $"{book.AuthorName} - {book.Title}";
        var added = new List<string>();
        using (var connection = db.Open())
        {
            foreach (var file in missing)
            {
                connection.Execute("DELETE FROM \"BookFiles\" WHERE \"Id\" = @Id", new { file.Id });
            }

            foreach (var (path, size, format) in found)
            {
                if (known.FirstOrDefault(k => k.Path == path) is { } existing)
                {
                    if (existing.Size != size)
                    {
                        connection.Execute("UPDATE \"BookFiles\" SET \"Size\" = @size WHERE \"Id\" = @Id", new { size, existing.Id });
                    }
                }
                // Formats outside the profile (a readme.txt next to an epub) must not make a missing book look downloaded.
                else if (profile is not null && profile.Rank(format) != int.MaxValue
                    && connection.Execute(
                        "INSERT INTO \"BookFiles\" (\"BookId\", \"Path\", \"Size\", \"Format\", \"DateAdded\") SELECT @Id, @path, @size, @format, @now " +
                        "WHERE NOT EXISTS (SELECT 1 FROM \"BookFiles\" WHERE \"Path\" = @path)",
                        new { book.Id, path, size, format, now = DateTime.UtcNow }) == 1)
                {
                    added.Add(path);
                }
            }
        }

        foreach (var file in missing)
        {
            history.Add(HistoryEventType.FileDeleted, book.MediaType, label, book.Id, message: $"Missing from disk: {file.Path}");
        }

        if (added.Count > 0)
        {
            history.Add(HistoryEventType.Imported, book.MediaType, label, book.Id, message: $"Found on disk: {string.Join(", ", added.Select(Path.GetFileName))}");
        }

        if (missing.Count + added.Count > 0)
        {
            logger.LogInformation("Rescanned {Book}: {Missing} file(s) gone, {Added} new", label, missing.Count, added.Count);
        }

        // A folder that also holds other books would be read as one book by media servers.
        if (nested.Count == 0 && known.Count - missing.Count + added.Count > 0)
        {
            metadataFiles.Write(book);
        }
    }

    /// <summary>File.Exists is also false without permission; listing the closest existing folder throws then.</summary>
    private static void EnsureReadable(string path)
    {
        var folder = Path.GetDirectoryName(path);
        while (folder is not null && !Directory.Exists(folder))
        {
            folder = Path.GetDirectoryName(folder);
        }

        if (folder is not null)
        {
            _ = Directory.EnumerateFileSystemEntries(folder).Any();
        }
    }
}

public sealed class RenameFilesTask(BookService books, BookFileService files) : IPagearrTask
{
    public string Name => "RenameFiles";

    public string DisplayName => "Rename Files";

    public TimeSpan DefaultInterval => TimeSpan.Zero;

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        // One book at a time, chosen by the user after the preview.
        files.Rename(itemId is { } id && books.Get(id) is { } book ? book : throw new InvalidOperationException("Book not found."));
        return Task.CompletedTask;
    }
}

public sealed class RescanBooksTask(BookFileService files) : IPagearrTask
{
    public string Name => "RescanBooks";

    public string DisplayName => "Rescan Books";

    public TimeSpan DefaultInterval => TimeSpan.FromHours(12);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        files.Rescan(itemId);
        return Task.CompletedTask;
    }
}
