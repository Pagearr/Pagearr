using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Sonarr's alternate titles; null means not looked up yet.</summary>
[Migration(11, "Alternate titles")]
public sealed class Migration011AlternateTitles : Migration
{
    public override void Up() => Alter.Table("Books").AddColumn("AlternateTitles").AsString(int.MaxValue).Nullable();

    public override void Down() => Delete.Column("AlternateTitles").FromTable("Books");
}
