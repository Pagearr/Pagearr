using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Sonarr's tags, custom formats with scores per profile, delay profiles and pending releases.</summary>
[Migration(10, "Tags, custom formats and delay profiles")]
public sealed class Migration010TagsAndFormats : Migration
{
    private static readonly string[] Tagged = ["Books", "Providers", "ReleaseProfiles", "Follows"];

    public override void Up()
    {
        foreach (var table in Tagged)
        {
            Alter.Table(table).AddColumn("Tags").AsString(1000).NotNullable().WithDefaultValue(string.Empty);
        }

        Create.Table("CustomFormats")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Name").AsString(200).NotNullable().Unique()
            .WithColumn("Conditions").AsString(int.MaxValue).NotNullable();

        Alter.Table("QualityProfiles")
            .AddColumn("FormatScores").AsString(int.MaxValue).NotNullable().WithDefaultValue(string.Empty)
            .AddColumn("MinFormatScore").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("CutoffFormatScore").AsInt32().NotNullable().WithDefaultValue(0);

        Create.Table("DelayProfiles")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("PreferredProtocol").AsInt32().NotNullable()
            .WithColumn("EnableUsenet").AsBoolean().NotNullable()
            .WithColumn("EnableTorrent").AsBoolean().NotNullable()
            .WithColumn("UsenetDelay").AsInt32().NotNullable()
            .WithColumn("TorrentDelay").AsInt32().NotNullable()
            .WithColumn("BypassIfHighestQuality").AsBoolean().NotNullable()
            .WithColumn("Tags").AsString(1000).NotNullable().WithDefaultValue(string.Empty);

        Create.Table("PendingReleases")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("BookId").AsInt32().NotNullable().ForeignKey("FK_PendingReleases_Books", "Books", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("Title").AsString(1000).NotNullable()
            .WithColumn("Release").AsString(int.MaxValue).NotNullable()
            .WithColumn("Added").AsDateTime().NotNullable();
    }

    public override void Down()
    {
        Delete.Table("PendingReleases");
        Delete.Table("DelayProfiles");
        Delete.Column("FormatScores").Column("MinFormatScore").Column("CutoffFormatScore").FromTable("QualityProfiles");
        Delete.Table("CustomFormats");
        foreach (var table in Tagged)
        {
            Delete.Column("Tags").FromTable(table);
        }
    }
}
