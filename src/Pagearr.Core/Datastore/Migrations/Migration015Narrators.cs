using FluentMigrator;

namespace Pagearr.Core.Datastore.Migrations;

/// <summary>Who reads an audiobook ("A, B") and how long it is; null when the metadata source does not say.</summary>
[Migration(15, "Narrators")]
public sealed class Migration015Narrators : Migration
{
    public override void Up() =>
        Alter.Table("Books")
            .AddColumn("Narrators").AsString(int.MaxValue).Nullable()
            .AddColumn("RuntimeMinutes").AsInt32().Nullable();

    public override void Down() => Delete.Column("Narrators").Column("RuntimeMinutes").FromTable("Books");
}
