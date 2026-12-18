using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

[Migration(3, "Root folders, podcasts, episodes and history")]
public sealed class Migration003MediaFoundation : Migration
{
    public override void Up()
    {
        Create.Table("RootFolders")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Path").AsString(1000).NotNullable().Unique()
            .WithColumn("MediaType").AsInt32().NotNullable();

        Create.Table("Podcasts")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Title").AsString(500).NotNullable()
            .WithColumn("FeedUrl").AsString(2000).NotNullable().Unique()
            .WithColumn("WebsiteUrl").AsString(2000).Nullable()
            .WithColumn("Author").AsString(500).Nullable()
            .WithColumn("Description").AsString(int.MaxValue).Nullable()
            .WithColumn("Language").AsString(50).Nullable()
            .WithColumn("ImageUrl").AsString(2000).Nullable()
            .WithColumn("Path").AsString(1000).NotNullable()
            .WithColumn("Monitored").AsBoolean().NotNullable()
            .WithColumn("MonitorNewEpisodes").AsBoolean().NotNullable()
            .WithColumn("KeepEpisodes").AsInt32().NotNullable().WithDefaultValue(0)
            .WithColumn("Added").AsDateTime().NotNullable()
            .WithColumn("LastRefresh").AsDateTime().Nullable()
            .WithColumn("LastRefreshError").AsString(int.MaxValue).Nullable();

        Create.Table("Episodes")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("PodcastId").AsInt32().NotNullable()
                .ForeignKey("FK_Episodes_Podcasts", "Podcasts", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("Guid").AsString(1000).NotNullable()
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("Description").AsString(int.MaxValue).Nullable()
            .WithColumn("PublishDate").AsDateTime().Nullable()
            .WithColumn("DurationSeconds").AsInt32().Nullable()
            .WithColumn("EnclosureUrl").AsString(2000).Nullable()
            .WithColumn("EnclosureType").AsString(100).Nullable()
            .WithColumn("EnclosureLength").AsInt64().Nullable()
            .WithColumn("Monitored").AsBoolean().NotNullable()
            .WithColumn("FilePath").AsString(1000).Nullable()
            .WithColumn("FileSize").AsInt64().Nullable()
            .WithColumn("DownloadedAt").AsDateTime().Nullable()
            .WithColumn("DownloadError").AsString(int.MaxValue).Nullable()
            .WithColumn("DownloadAttempts").AsInt32().NotNullable().WithDefaultValue(0)
            .WithColumn("LastAttempt").AsDateTime().Nullable();

        Create.Index("IX_Episodes_PodcastId_Guid").OnTable("Episodes")
            .OnColumn("PodcastId").Ascending().OnColumn("Guid").Ascending().WithOptions().Unique();
        Create.Index("IX_Episodes_PublishDate").OnTable("Episodes").OnColumn("PublishDate");

        Create.Table("History")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Date").AsDateTime().NotNullable()
            .WithColumn("EventType").AsInt32().NotNullable()
            .WithColumn("MediaType").AsInt32().NotNullable()
            .WithColumn("ItemId").AsInt32().Nullable()
            .WithColumn("ParentId").AsInt32().Nullable()
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("Message").AsString(int.MaxValue).Nullable();

        Create.Index("IX_History_Date").OnTable("History").OnColumn("Date");
    }

    public override void Down()
    {
        Delete.Table("History");
        Delete.Table("Episodes");
        Delete.Table("Podcasts");
        Delete.Table("RootFolders");
    }
}
