using Microsoft.Data.Sqlite;
using Npgsql;

namespace Pagearr.Core.Datastore;

public enum DatabaseType
{
    Sqlite,
    Postgres,
}

/// <summary>Main database connection settings. SQLite in the config folder unless a Postgres host is given.</summary>
public sealed record DatabaseOptions(DatabaseType Type, string ConnectionString)
{
    public static DatabaseOptions Sqlite(string path) =>
        new(DatabaseType.Sqlite, new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
        }.ToString());

    public static DatabaseOptions Postgres(string host, int port, string user, string password, string database) =>
        new(DatabaseType.Postgres, new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Username = user,
            Password = password,
            Database = database,
        }.ToString());
}
