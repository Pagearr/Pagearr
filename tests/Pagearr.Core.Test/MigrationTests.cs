using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Test;

public class MigrationTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("pagearr-test-").FullName;

    [TearDown]
    public void TearDown()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static IEnumerable<TestCaseData> Databases()
    {
        yield return new TestCaseData(DatabaseType.Sqlite).SetName("Sqlite");
        if (Environment.GetEnvironmentVariable("PAGEARR_TEST_POSTGRES_HOST") is { Length: > 0 })
        {
            yield return new TestCaseData(DatabaseType.Postgres).SetName("Postgres");
        }
    }

    private DatabaseOptions Options(DatabaseType type) => type == DatabaseType.Postgres
        ? DatabaseOptions.Postgres(
            Environment.GetEnvironmentVariable("PAGEARR_TEST_POSTGRES_HOST")!,
            5432,
            Environment.GetEnvironmentVariable("PAGEARR_TEST_POSTGRES_USER") ?? "pagearr",
            Environment.GetEnvironmentVariable("PAGEARR_TEST_POSTGRES_PASSWORD") ?? "pagearr",
            Environment.GetEnvironmentVariable("PAGEARR_TEST_POSTGRES_DATABASE") ?? "pagearr")
        : DatabaseOptions.Sqlite(Path.Combine(_dir, "pagearr.db"));

    [TestCaseSource(nameof(Databases))]
    public void Migrations_apply_twice_and_config_round_trips(DatabaseType type)
    {
        var options = Options(type);
        MigrationService.Migrate(options);
        MigrationService.Migrate(options); // second run must be a no-op

        var config = new ConfigRepository(new DbConnectionFactory(options));
        config.Set("ApiKey", "first");
        config.Set("ApiKey", "second");

        Assert.That(config.Get("ApiKey"), Is.EqualTo("second"));
        Assert.That(config.Get("Missing"), Is.Null);
    }
}
