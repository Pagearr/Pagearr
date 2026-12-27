using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

[Migration(14, "Auto tagging")]
public sealed class Migration014AutoTags : Migration
{
    public override void Up() =>
        Create.Table("AutoTags")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Name").AsString(200).NotNullable()
            .WithColumn("Tags").AsString(1000).NotNullable()
            .WithColumn("RemoveTags").AsBoolean().NotNullable()
            .WithColumn("MediaType").AsInt32().Nullable()
            .WithColumn("QualityProfileId").AsInt32().Nullable()
            .WithColumn("Author").AsString(500).NotNullable()
            .WithColumn("Series").AsString(500).NotNullable()
            .WithColumn("Title").AsString(500).NotNullable()
            .WithColumn("Language").AsString(10).NotNullable()
            .WithColumn("YearFrom").AsInt32().Nullable()
            .WithColumn("YearTo").AsInt32().Nullable();

    public override void Down() => Delete.Table("AutoTags");
}
