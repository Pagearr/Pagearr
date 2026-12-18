using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

[Migration(2, "Local users")]
public sealed class Migration002Users : Migration
{
    public override void Up()
    {
        Create.Table("Users")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Username").AsString(100).NotNullable().Unique()
            .WithColumn("PasswordHash").AsString(int.MaxValue).NotNullable()
            .WithColumn("CreatedAt").AsDateTime().NotNullable();
    }

    public override void Down() => Delete.Table("Users");
}
