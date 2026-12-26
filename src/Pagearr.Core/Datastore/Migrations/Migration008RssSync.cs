using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Sonarr's per-indexer RSS switch.</summary>
[Migration(8, "RSS sync")]
public sealed class Migration008RssSync : Migration
{
    public override void Up()
    {
        Alter.Table("Providers").AddColumn("EnableRss").AsBoolean().NotNullable().WithDefaultValue(true);

        // Whoever turned automatic search off does not expect automatic grabs from the feed either.
        Execute.Sql("UPDATE \"Providers\" SET \"EnableRss\" = \"EnableAutomaticSearch\"");
    }

    public override void Down() => Delete.Column("EnableRss").FromTable("Providers");
}
