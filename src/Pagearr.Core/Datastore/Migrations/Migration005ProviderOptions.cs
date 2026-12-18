using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Sonarr's definition-level options: search switches and client for indexers, cleanup for clients.</summary>
[Migration(5, "Provider options")]
public sealed class Migration005ProviderOptions : Migration
{
    public override void Up()
    {
        Alter.Table("Providers")
            .AddColumn("EnableAutomaticSearch").AsBoolean().NotNullable().WithDefaultValue(true)
            .AddColumn("EnableInteractiveSearch").AsBoolean().NotNullable().WithDefaultValue(true)
            .AddColumn("DownloadClientId").AsInt32().NotNullable().WithDefaultValue(0)
            .AddColumn("RemoveCompletedDownloads").AsBoolean().NotNullable().WithDefaultValue(true)
            .AddColumn("RemoveFailedDownloads").AsBoolean().NotNullable().WithDefaultValue(true);
    }

    public override void Down()
    {
        Delete.Column("EnableAutomaticSearch").Column("EnableInteractiveSearch").Column("DownloadClientId")
            .Column("RemoveCompletedDownloads").Column("RemoveFailedDownloads").FromTable("Providers");
    }
}
