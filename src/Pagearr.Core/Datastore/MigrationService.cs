using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;

namespace Pagearr.Core.Datastore;

public static class MigrationService
{
    /// <summary>Applies all pending migrations. Forward only; a failure throws and stops startup.</summary>
    public static void Migrate(DatabaseOptions options)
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

        services.GetRequiredService<IMigrationRunner>().MigrateUp();
    }
}
