using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Watched folders: Pagearr imports books and audiobooks that other tools drop into them.</summary>
[Migration(7, "Watched folders")]
public sealed class Migration007WatchFolders : Migration
{
    public override void Up()
    {
        Create.Table("WatchFolders")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Path").AsString(1000).NotNullable().Unique()
            .WithColumn("MediaType").AsInt32().NotNullable();

        // One row per file or folder seen, so nothing is imported twice and unmatched items wait for the user.
        Create.Table("WatchedItems")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("WatchFolderId").AsInt32().NotNullable().ForeignKey("FK_WatchedItems_WatchFolders", "WatchFolders", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("Path").AsString(1000).NotNullable().Unique()
            .WithColumn("Fingerprint").AsString(100).NotNullable()
            .WithColumn("Status").AsInt32().NotNullable()
            .WithColumn("BookId").AsInt32().Nullable()
            .WithColumn("Message").AsString(2000).Nullable()
            .WithColumn("Date").AsDateTime().NotNullable();
    }

    public override void Down()
    {
        Delete.Table("WatchedItems");
        Delete.Table("WatchFolders");
    }
}
