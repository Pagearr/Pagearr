using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.History;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

public sealed record ManualImportRequest(int BookId, IReadOnlyList<string>? Paths);

/// <summary>A media file found in a download or watched folder, for the manual import dialog.</summary>
public sealed record ImportFile(string Path, string RelativePath, long Size, string Format);

/// <summary>
/// Moves files into a book's folder (hardlink when possible, else copy, so torrents keep seeding), like Sonarr's
/// ImportApprovedEpisodes. Shared by completed download handling, manual import and watched folders.
/// </summary>
public sealed class ImportService(BookService books, HistoryService history, NotificationService notifications, ConfigRepository config, RecycleBin recycleBin, ILogger<ImportService> logger)
{
    /// <summary>Media files of the book's type in a file or folder (recursive), hidden files skipped.</summary>
    public static IReadOnlyList<ImportFile> Scan(string source, MediaType mediaType)
    {
        var formats = BookService.KnownFormats.GetValueOrDefault(mediaType) ?? [];
        var root = File.Exists(source) ? System.IO.Path.GetDirectoryName(source)! : source;
        IEnumerable<FileInfo> files = File.Exists(source)
            ? [new FileInfo(source)]
            : Directory.Exists(source)
                ? new DirectoryInfo(source).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                : [];
        return [.. files
            .Where(f => !f.Name.StartsWith('.') && formats.Contains(f.Extension.TrimStart('.').ToLowerInvariant()))
            .OrderBy(f => BookNaming.SortKey(f.FullName), StringComparer.Ordinal)
            .Select(f => new ImportFile(f.FullName, System.IO.Path.GetRelativePath(root, f.FullName), f.Length, f.Extension.TrimStart('.').ToLowerInvariant()))];
    }

    /// <summary>
    /// What an automatic import would take: the best allowed format; every file of it for audiobooks (parts, chapters, discs),
    /// the largest one for ebooks. Refuses when the files are not an upgrade over what is on disk.
    /// </summary>
    public static (IReadOnlyList<ImportFile> Files, string? Error) Choose(IReadOnlyList<ImportFile> found, Book book, QualityProfile profile)
    {
        var allowed = found.Where(f => profile.Rank(f.Format) != int.MaxValue).ToList();
        if (allowed.Count == 0)
        {
            return ([], $"No {string.Join("/", profile.FormatList).ToUpperInvariant()} files found.");
        }

        var best = allowed.MinBy(f => profile.Rank(f.Format))!.Format;
        if (book.FileCount > 0 && profile.Rank(best) >= profile.Rank(book.Format))
        {
            return ([], $"{best.ToUpperInvariant()} is not an upgrade over the {book.Format?.ToUpperInvariant()} on disk.");
        }

        var chosen = allowed.Where(f => f.Format == best).ToList();
        return (book.MediaType == MediaType.Book ? [chosen.MaxBy(f => f.Size)!] : chosen, null);
    }

    /// <summary>Imports the files into the book folder with Pagearr's naming, replaces older files and records history.</summary>
    /// <param name="files">Same format expected; for ebooks only the largest is used.</param>
    /// <returns>An error message, or null when the import succeeded.</returns>
    public string? Import(Book book, IReadOnlyList<ImportFile> files, string sourceTitle, bool manual)
    {
        var label = $"{book.AuthorName} - {book.Title}";
        if (files.Count == 0)
        {
            return "Choose at least one file.";
        }

        var format = files[0].Format;
        if (files.Any(f => f.Format != format))
        {
            return "Choose files of one format.";
        }

        var chosen = book.MediaType == MediaType.Book ? [files.MaxBy(f => f.Size)!] : files.OrderBy(f => BookNaming.SortKey(f.Path), StringComparer.Ordinal).ToList();
        var imported = new List<(string Path, long Size, string Format)>();
        lock (books.FileLock(book.Id))
        {
            try
            {
                Directory.CreateDirectory(book.Path);
                var names = BookNaming.FileNamesFor(config.NamingOptions(), book, [.. chosen.Select(f => f.Path)]);
                var placed = chosen.Select((file, i) => (file.Path, Target: FileNames.Inside(book.Path, names[i]))).ToList();
                Place(placed, recycleBin.Delete, config.MediaManagementOptions().MinimumFreeSpaceMb);
                imported.AddRange(placed.Select(f => (f.Target, new FileInfo(f.Target).Length, format)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                history.Add(HistoryEventType.ImportFailed, book.MediaType, label, book.Id, message: $"{sourceTitle}: {e.Message}");
                notifications.Notify(NotificationEvent.ImportFailed, "Import failed", $"{label}\n{e.Message}", book.Tags);
                logger.LogWarning("Import of {Title} failed: {Error}", sourceTitle, e.Message);
                return $"Import failed: {e.Message}";
            }

            books.ReplaceFiles(book, imported);
        }

        history.Add(manual ? HistoryEventType.ManuallyImported : HistoryEventType.Imported, book.MediaType, label, book.Id, message: $"{sourceTitle} → {book.Path}");
        notifications.Notify(NotificationEvent.Import, "Imported", $"{label} ({format.ToUpperInvariant()})", book.Tags);
        logger.LogInformation("Imported {Count} file(s) for {Book} from {Source}", imported.Count, label, sourceTitle);
        return null;
    }

    /// <summary>
    /// Puts files in place: hardlink when source and target are on the same filesystem, otherwise copy. Every file is
    /// complete next to its target before any existing file is replaced, so a full disk never costs the old copy.
    /// </summary>
    /// <param name="replace">Called for an existing file about to be replaced (recycle bin).</param>
    /// <param name="minimumFreeMb">Space that must stay free when files have to be copied.</param>
    public static void Place(IReadOnlyList<(string Source, string Target)> files, Action<string>? replace = null, int minimumFreeMb = 0)
    {
        var spaceChecked = false;
        var staged = new List<(string Temp, string Target)>();
        try
        {
            foreach (var (source, target) in files.Where(f => !string.Equals(System.IO.Path.GetFullPath(f.Source), System.IO.Path.GetFullPath(f.Target), StringComparison.Ordinal)))
            {
                var temp = target + ".partial";
                File.Delete(temp);
                staged.Add((temp, target));
                var linked = OperatingSystem.IsWindows() ? CreateHardLink(temp, source, IntPtr.Zero) : link(source, temp) == 0;
                if (!linked)
                {
                    if (!spaceChecked)
                    {
                        DiskSpace.Ensure(System.IO.Path.GetDirectoryName(target)!, files.Skip(staged.Count - 1).Sum(f => new FileInfo(f.Source).Length), minimumFreeMb);
                        spaceChecked = true;
                    }

                    File.Copy(source, temp, overwrite: true);
                }
            }

            foreach (var (temp, target) in staged)
            {
                if (File.Exists(target))
                {
                    replace?.Invoke(target);
                }

                File.Move(temp, target, overwrite: true);
            }
        }
        finally
        {
            // Also after success: rename() leaves the temporary name when both already are the same file.
            foreach (var (temp, _) in staged)
            {
                TryDelete(temp);
            }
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
