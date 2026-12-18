using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

[Migration(4, "Providers, books and downloads")]
public sealed class Migration004Providers : Migration
{
    public override void Up()
    {
        Create.Table("Providers")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Kind").AsInt32().NotNullable()
            .WithColumn("Name").AsString(200).NotNullable()
            .WithColumn("Implementation").AsString(100).NotNullable()
            .WithColumn("Settings").AsString(int.MaxValue).NotNullable()
            .WithColumn("Enabled").AsBoolean().NotNullable()
            .WithColumn("Priority").AsInt32().NotNullable()
            .WithColumn("LastError").AsString(int.MaxValue).Nullable()
            .WithColumn("LastFailure").AsDateTime().Nullable()
            .WithColumn("FailureCount").AsInt32().NotNullable().WithDefaultValue(0)
            .WithColumn("DisabledUntil").AsDateTime().Nullable();

        // Open Library needs no account, so book search works out of the box.
        Insert.IntoTable("Providers").Row(new
        {
            Kind = 4,
            Name = "Open Library",
            Implementation = "OpenLibrary",
            Settings = "{}",
            Enabled = true,
            Priority = 1,
            FailureCount = 0,
        });

        Create.Table("QualityProfiles")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Name").AsString(200).NotNullable().Unique()
            .WithColumn("MediaType").AsInt32().NotNullable()
            .WithColumn("Formats").AsString(1000).NotNullable()
            .WithColumn("Cutoff").AsString(20).NotNullable()
            .WithColumn("UpgradeAllowed").AsBoolean().NotNullable()
            .WithColumn("MinSizeMb").AsInt32().Nullable()
            .WithColumn("MaxSizeMb").AsInt32().Nullable();

        Insert.IntoTable("QualityProfiles").Row(new { Name = "Ebook", MediaType = 1, Formats = "epub,azw3,mobi,pdf", Cutoff = "epub", UpgradeAllowed = true, MaxSizeMb = 500 });
        Insert.IntoTable("QualityProfiles").Row(new { Name = "Audiobook", MediaType = 2, Formats = "m4b,mp3,m4a,flac,ogg", Cutoff = "m4b", UpgradeAllowed = true, MaxSizeMb = 10000 });

        Create.Table("Authors")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Name").AsString(500).NotNullable()
            .WithColumn("ForeignId").AsString(200).Nullable().Unique()
            .WithColumn("Added").AsDateTime().NotNullable();

        Create.Table("Books")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("AuthorId").AsInt32().NotNullable().ForeignKey("FK_Books_Authors", "Authors", "Id")
            .WithColumn("MediaType").AsInt32().NotNullable()
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("ForeignId").AsString(200).NotNullable()
            .WithColumn("Isbn").AsString(20).Nullable()
            .WithColumn("Year").AsInt32().Nullable()
            .WithColumn("Description").AsString(int.MaxValue).Nullable()
            .WithColumn("Language").AsString(50).Nullable()
            .WithColumn("Series").AsString(500).Nullable()
            .WithColumn("ImageUrl").AsString(2000).Nullable()
            .WithColumn("Path").AsString(1000).NotNullable()
            .WithColumn("Monitored").AsBoolean().NotNullable()
            .WithColumn("QualityProfileId").AsInt32().NotNullable().ForeignKey("FK_Books_QualityProfiles", "QualityProfiles", "Id")
            .WithColumn("Added").AsDateTime().NotNullable()
            .WithColumn("LastSearch").AsDateTime().Nullable();

        Create.Index("IX_Books_ForeignId_MediaType").OnTable("Books")
            .OnColumn("ForeignId").Ascending().OnColumn("MediaType").Ascending().WithOptions().Unique();

        Create.Table("BookFiles")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("BookId").AsInt32().NotNullable().ForeignKey("FK_BookFiles_Books", "Books", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("Path").AsString(1000).NotNullable().Unique()
            .WithColumn("Size").AsInt64().NotNullable()
            .WithColumn("Format").AsString(20).NotNullable()
            .WithColumn("DateAdded").AsDateTime().NotNullable();

        Create.Table("Downloads")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("BookId").AsInt32().NotNullable().ForeignKey("FK_Downloads_Books", "Books", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("DownloadClientId").AsInt32().NotNullable()
            .WithColumn("DownloadId").AsString(200).NotNullable()
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("Indexer").AsString(200).Nullable()
            .WithColumn("Protocol").AsInt32().NotNullable()
            .WithColumn("Format").AsString(20).Nullable()
            .WithColumn("Size").AsInt64().NotNullable()
            .WithColumn("Status").AsInt32().NotNullable()
            .WithColumn("Message").AsString(int.MaxValue).Nullable()
            .WithColumn("Grabbed").AsDateTime().NotNullable()
            .WithColumn("Finished").AsDateTime().Nullable();

        Create.Index("IX_Downloads_Client_DownloadId").OnTable("Downloads")
            .OnColumn("DownloadClientId").Ascending().OnColumn("DownloadId").Ascending();

        Create.Table("Blocklist")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("BookId").AsInt32().NotNullable().ForeignKey("FK_Blocklist_Books", "Books", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("Indexer").AsString(200).Nullable()
            .WithColumn("Date").AsDateTime().NotNullable()
            .WithColumn("Reason").AsString(int.MaxValue).Nullable();

        Create.Table("RemotePathMappings")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Host").AsString(500).NotNullable()
            .WithColumn("RemotePath").AsString(1000).NotNullable()
            .WithColumn("LocalPath").AsString(1000).NotNullable();
    }

    public override void Down()
    {
        Delete.Table("RemotePathMappings");
        Delete.Table("Blocklist");
        Delete.Table("Downloads");
        Delete.Table("BookFiles");
        Delete.Table("Books");
        Delete.Table("Authors");
        Delete.Table("QualityProfiles");
        Delete.Table("Providers");
    }
}
