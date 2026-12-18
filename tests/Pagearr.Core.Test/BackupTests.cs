using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Pagearr.Common;
using Pagearr.Core.Backup;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Test;

public class BackupTests
{
    [Test]
    public void Backup_restores_after_restart()
    {
        var folders = new AppFolders(Directory.CreateTempSubdirectory("pagearr-backup-").FullName);
        var options = new DatabaseOptions(DatabaseType.Sqlite, $"Data Source={folders.MainDatabasePath};Pooling=False");
        MigrationService.Migrate(options);
        var db = new DbConnectionFactory(options);
        var config = new ConfigRepository(db);
        var backups = new BackupService(folders, db, NullLogger<BackupService>.Instance);

        config.Set("Marker", "before");
        var backup = backups.Create("manual");
        config.Set("Marker", "after");

        using (var zip = File.OpenRead(backups.Find(backup.Name)!))
        {
            Assert.That(backups.StageRestore(zip), Is.Null);
        }

        Assert.That(BackupService.ApplyPendingRestore(folders), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(config.Get("Marker"), Is.EqualTo("before"));
            Assert.That(Directory.GetFiles(folders.ConfigDir, "pagearr.db.before-restore-*"), Has.Length.EqualTo(1));
            Assert.That(BackupService.ApplyPendingRestore(folders), Is.False, "applied only once");
        });
    }

    [Test]
    public void Rejects_files_that_are_not_backups()
    {
        var folders = new AppFolders(Directory.CreateTempSubdirectory("pagearr-backup-").FullName);
        var options = new DatabaseOptions(DatabaseType.Sqlite, $"Data Source={folders.MainDatabasePath};Pooling=False");
        var backups = new BackupService(folders, new DbConnectionFactory(options), NullLogger<BackupService>.Instance);

        using var notZip = new MemoryStream("hello"u8.ToArray());
        Assert.That(backups.StageRestore(notZip), Does.StartWith("Could not read the backup"));
    }
}
