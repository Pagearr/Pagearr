using System.Data.Common;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace Pagearr.Core.Datastore;

public sealed class DbConnectionFactory(DatabaseOptions options)
{
    public DatabaseOptions Options { get; } = options;

    public DbConnection Open()
    {
        DbConnection connection = Options.Type == DatabaseType.Postgres
            ? new NpgsqlConnection(Options.ConnectionString)
            : new SqliteConnection(Options.ConnectionString);
        connection.Open();

        if (Options.Type == DatabaseType.Sqlite)
        {
            using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
        }

        return connection;
    }
}
