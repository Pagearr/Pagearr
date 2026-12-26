using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>"yyyy-MM-dd" as text: a release date is a day, not a moment in some time zone.</summary>
[Migration(12, "Release dates")]
public sealed class Migration012ReleaseDate : Migration
{
    public override void Up() => Alter.Table("Books").AddColumn("ReleaseDate").AsString(10).Nullable();

    public override void Down() => Delete.Column("ReleaseDate").FromTable("Books");
}
