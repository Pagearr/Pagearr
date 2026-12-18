using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

[Migration(1, "Initial schema")]
public sealed class Migration001Initial : Migration
{
    // Timestamps are stored as UTC DateTime (as in Sonarr); SQLite has no offset type.
    public override void Up()
    {
        Create.Table("Config")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("Key").AsString(255).NotNullable().Unique()
            .WithColumn("Value").AsString(int.MaxValue).NotNullable();

        Create.Table("ScheduledTasks")
            .WithColumn("Id").AsInt32().PrimaryKey().Identity()
            .WithColumn("TypeName").AsString(255).NotNullable().Unique()
            .WithColumn("Interval").AsInt32().NotNullable()
            .WithColumn("LastExecution").AsDateTime().NotNullable()
            .WithColumn("LastStartTime").AsDateTime().Nullable();
    }

    public override void Down()
    {
        Delete.Table("ScheduledTasks");
        Delete.Table("Config");
    }
}
