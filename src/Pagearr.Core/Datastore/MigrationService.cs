using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;

namespace Pagearr.Core.Datastore;

public static class MigrationService
{
    /// <summary>
    /// Applies all pending migrations. Forward only; a failure throws and stops startup.
    /// <paramref name="beforeUpgrade"/> runs first when there is something to apply.
    /// </summary>
    public static void Migrate(DatabaseOptions options, Action? beforeUpgrade = null)
    {
        using var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner =>
            {
                if (options.Type == DatabaseType.Postgres)
                {
                    runner.AddPostgres();
                }
                else
                {
                    runner.AddSQLite();
                }

                runner.WithGlobalConnectionString(options.ConnectionString)
                    .ScanIn(typeof(MigrationService).Assembly).For.Migrations();
            })
            .BuildServiceProvider();

        var runner = services.GetRequiredService<IMigrationRunner>();
        if (beforeUpgrade is not null && runner.HasMigrationsToApplyUp())
        {
            beforeUpgrade();
        }

        runner.MigrateUp();
    }
}
