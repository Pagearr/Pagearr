using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>A second metadata source without an account: used when Open Library finds nothing or is down.</summary>
[Migration(13, "Apple Books")]
public sealed class Migration013AppleBooks : Migration
{
    public override void Up() =>
        Insert.IntoTable("Providers").Row(new
        {
            Kind = 4,
            Name = "Apple Books",
            Implementation = "AppleBooks",
            Settings = "{}",
            Enabled = true,
            Priority = 50,
            FailureCount = 0,
        });

    public override void Down() => Delete.FromTable("Providers").Row(new { Implementation = "AppleBooks" });
}
