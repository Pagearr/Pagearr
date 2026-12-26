using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Followed authors and series, and the works each one has already decided about.</summary>
[Migration(9, "Follow authors and series")]
public sealed class Migration009Follows : Migration
{
    public override void Up()
    {
        Create.Table("Follows")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Kind").AsInt32().NotNullable()
            .WithColumn("ForeignId").AsString(500).NotNullable()
            .WithColumn("Name").AsString(500).NotNullable()
            .WithColumn("MediaType").AsInt32().NotNullable()
            .WithColumn("RootFolderId").AsInt32().NotNullable()
            .WithColumn("QualityProfileId").AsInt32().NotNullable()
            .WithColumn("NewOnly").AsBoolean().NotNullable()
            .WithColumn("Added").AsDateTime().NotNullable()
            .WithColumn("LastRefresh").AsDateTime().Nullable()
            .WithColumn("LastError").AsString(int.MaxValue).Nullable();
        Create.Index("IX_Follows_Unique").OnTable("Follows")
            .OnColumn("Kind").Ascending().OnColumn("ForeignId").Ascending().OnColumn("MediaType").Ascending().WithOptions().Unique();

        Create.Table("FollowWorks")
            .WithColumn("FollowId").AsInt32().NotNullable().ForeignKey("FK_FollowWorks_Follows", "Follows", "Id").OnDelete(System.Data.Rule.Cascade)
            .WithColumn("ForeignId").AsString(200).NotNullable();
        Create.Index("IX_FollowWorks_Unique").OnTable("FollowWorks")
            .OnColumn("FollowId").Ascending().OnColumn("ForeignId").Ascending().WithOptions().Unique();
    }

    public override void Down()
    {
        Delete.Table("FollowWorks");
        Delete.Table("Follows");
    }
}
