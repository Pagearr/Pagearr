using Dapper;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Configuration;

/// <summary>Key/value settings stored in the Config table (same idea as Sonarr's ConfigService).</summary>
public sealed class ConfigRepository(DbConnectionFactory db)
{
    public string? Get(string key)
    {
        using var connection = db.Open();
        return connection.QuerySingleOrDefault<string>(
            "SELECT \"Value\" FROM \"Config\" WHERE \"Key\" = @key", new { key });
    }

    public void Set(string key, string value)
    {
        using var connection = db.Open();
        connection.Execute(
            "INSERT INTO \"Config\" (\"Key\", \"Value\") VALUES (@key, @value) " +
            "ON CONFLICT (\"Key\") DO UPDATE SET \"Value\" = excluded.\"Value\"",
            new { key, value });
    }
}
