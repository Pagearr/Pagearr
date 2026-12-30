using System.IO.Compression;
using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.Jobs;

namespace Pagearr.Core.Backup;

public sealed record BackupFile(string Name, string Type, long Size, DateTime Time);

/// <summary>
/// Zipped copies of the SQLite database, like Sonarr's System > Backup. Restoring stages the database
/// and swaps it in on the next start, before migrations run, so the running app is never changed
/// underneath itself.
/// </summary>
public sealed class BackupService(AppFolders folders, DbConnectionFactory db, ILogger<BackupService> logger)
{
    private const string DatabaseEntry = "pagearr.db";

    public string Folder => Path.Combine(folders.ConfigDir, "Backups");

    public bool Supported => db.Options.Type == DatabaseType.Sqlite;

    public IReadOnlyList<BackupFile> All()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(Folder, "*.zip", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(f => new BackupFile(f.Name, f.Directory!.Name, f.Length, f.LastWriteTimeUtc))
            .OrderByDescending(f => f.Time)];
    }

    public string? Find(string name) =>
        All().FirstOrDefault(b => b.Name == name) is { } backup ? Path.Combine(Folder, backup.Type, backup.Name) : null;

    public BackupFile Create(string type)
    {
        if (!Supported)
        {
            throw new InvalidOperationException("Pagearr only backs up SQLite databases. Back up PostgreSQL with pg_dump.");
        }

        var folder = Path.Combine(Folder, type);
        Directory.CreateDirectory(folder);
        var stamp = DateTime.UtcNow.ToString("yyyy.MM.dd_HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
        var zipPath = Path.Combine(folder, $"pagearr_backup_v{BuildInfo.Version.Split('+')[0]}_{stamp}.zip");
        var copy = Path.Combine(folder, $"backup-{Guid.NewGuid():N}.db");

        try
        {
            using (var connection = db.Open())
            {
                // Consistent copy of a live database, including anything still in the WAL.
                connection.Execute("VACUUM INTO @copy", new { copy });
            }

            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(copy, DatabaseEntry, CompressionLevel.Optimal);
        }
        finally
        {
            File.Delete(copy);
        }

        logger.LogInformation("Created {Type} backup {Path}", type, zipPath);
        var info = new FileInfo(zipPath);
        return new BackupFile(info.Name, type, info.Length, info.LastWriteTimeUtc);
    }

    public int Cleanup(int retentionDays)
    {
        var removed = 0;
        foreach (var backup in All().Where(b => b.Type != "manual" && b.Time < DateTime.UtcNow.AddDays(-retentionDays)))
        {
            File.Delete(Path.Combine(Folder, backup.Type, backup.Name));
            removed++;
        }

        return removed;
    }

    public bool Delete(string name)
    {
        var path = Find(name);
        if (path is null)
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    /// <summary>Validates a backup zip and stages its database for the next start. Returns an error or null.</summary>
    public string? StageRestore(Stream zipStream)
    {
        if (!Supported)
        {
            return "Restore is only available for SQLite databases.";
        }

        try
        {
            using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
            var entry = zip.GetEntry(DatabaseEntry);
            if (entry is null)
            {
                return "This is not a Pagearr backup (no pagearr.db inside).";
            }

            // Zip bomb guard: the declared size can lie, so the copy is counted too.
            const long MaxDatabase = 4L * 1024 * 1024 * 1024;
            if (entry.Length > MaxDatabase)
            {
                return "The database in this backup is larger than 4 GB.";
            }

            var staged = RestorePath(folders);
            using (var source = entry.Open())
            using (var target = File.Create(staged + ".partial"))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    total += read;
                    if (total > MaxDatabase)
                    {
                        target.Close();
                        File.Delete(staged + ".partial");
                        return "The database in this backup is larger than 4 GB.";
                    }

                    target.Write(buffer, 0, read);
                }
            }
            using (var check = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={staged}.partial;Mode=ReadOnly;Pooling=False"))
            {
                check.Open();
                if (check.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'VersionInfo'") == 0)
                {
                    File.Delete(staged + ".partial");
                    return "The backup does not contain a Pagearr database.";
                }
            }

            File.Move(staged + ".partial", staged, overwrite: true);
            logger.LogWarning("Backup staged for restore; it is applied when Pagearr restarts");
            return null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            return $"Could not read the backup: {e.Message}";
        }
    }

    public static string RestorePath(AppFolders folders) => Path.Combine(folders.ConfigDir, "restore.db");

    /// <summary>Called at startup before migrations. Keeps the replaced database next to it.</summary>
    public static bool ApplyPendingRestore(AppFolders folders)
    {
        var staged = RestorePath(folders);
        if (!File.Exists(staged))
        {
            return false;
        }

        var current = folders.MainDatabasePath;
        if (File.Exists(current))
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            File.Move(current, $"{current}.before-restore-{stamp}");
        }

        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            File.Delete(current + suffix);
        }

        File.Move(staged, current);
        return true;
    }
}

public sealed class BackupTask(BackupService backups, ConfigRepository config) : IPagearrTask
{
    public string Name => "Backup";

    public string DisplayName => "Backup";

    public TimeSpan DefaultInterval => TimeSpan.FromDays(7);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        if (backups.Supported)
        {
            backups.Create(itemId is null ? "scheduled" : "manual");
            backups.Cleanup(config.BackupOptions().RetentionDays);
        }

        return Task.CompletedTask;
    }
}
