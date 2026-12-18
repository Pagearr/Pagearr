using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Profile language (Radarr), release profiles (Sonarr's must contain / must not contain) and preset profiles.</summary>
[Migration(6, "Profile language, release profiles and preset profiles")]
public sealed class Migration006Profiles : Migration
{
    private static readonly (string Name, int MediaType, string Formats, string Cutoff, int? MaxSizeMb)[] Presets =
    [
        ("Any Ebook", 1, "epub,azw3,azw,mobi,pdf,fb2,djvu,txt", "epub", 500),
        ("EPUB Only", 1, "epub", "epub", 500),
        ("Kindle", 1, "azw3,azw,mobi,epub", "azw3", 500),
        ("PDF", 1, "pdf,epub", "pdf", 1000),
        ("Comics", 1, "cbz,cbr,pdf", "cbz", 4000),
        ("Any Audiobook", 2, "m4b,mp3,m4a,aac,flac,ogg,opus,wma", "m4b", 10000),
        ("M4B Only", 2, "m4b", "m4b", 10000),
        ("MP3", 2, "mp3,m4b,m4a", "mp3", 10000),
        ("Lossless", 2, "flac,m4b", "flac", 30000),
    ];

    public override void Up()
    {
        Alter.Table("QualityProfiles").AddColumn("Language").AsString(10).NotNullable().WithDefaultValue("any");

        Create.Table("ReleaseProfiles")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Name").AsString(200).NotNullable()
            .WithColumn("Enabled").AsBoolean().NotNullable()
            .WithColumn("Required").AsString(4000).NotNullable()
            .WithColumn("Ignored").AsString(4000).NotNullable()
            .WithColumn("MediaType").AsInt32().Nullable()
            .WithColumn("IndexerId").AsInt32().NotNullable().WithDefaultValue(0);

        // Skips names the user already has, so an upgrade never fails on the unique name.
        foreach (var p in Presets)
        {
            Execute.Sql($"""
                INSERT INTO "QualityProfiles" ("Name", "MediaType", "Formats", "Cutoff", "UpgradeAllowed", "MaxSizeMb", "Language")
                SELECT '{p.Name}', {p.MediaType}, '{p.Formats}', '{p.Cutoff}', {(p.MediaType > 0 ? "TRUE" : "FALSE")}, {p.MaxSizeMb}, 'any'
                WHERE NOT EXISTS (SELECT 1 FROM "QualityProfiles" WHERE "Name" = '{p.Name}')
                """);
        }
    }

    public override void Down()
    {
        Delete.Table("ReleaseProfiles");
        Delete.Column("Language").FromTable("QualityProfiles");
    }
}
