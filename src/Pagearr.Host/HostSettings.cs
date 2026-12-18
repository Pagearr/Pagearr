using System.Globalization;
using Pagearr.Common;
using Pagearr.Core.Datastore;

namespace Pagearr.Host;

/// <summary>Bootstrap settings read from environment variables (PAGEARR_*).</summary>
internal static class HostSettings
{
    public const int DefaultPort = 8585;

    public static int Port(Func<string, string?> get) =>
        int.TryParse(get("PAGEARR_PORT"), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port is > 0 and < 65536
            ? port
            : DefaultPort;

    public static DatabaseOptions Database(AppFolders folders, Func<string, string?> get)
    {
        var host = get("PAGEARR_POSTGRES_HOST");
        if (string.IsNullOrWhiteSpace(host))
        {
            return DatabaseOptions.Sqlite(folders.MainDatabasePath);
        }

        var port = int.TryParse(get("PAGEARR_POSTGRES_PORT"), CultureInfo.InvariantCulture, out var p) ? p : 5432;
        return DatabaseOptions.Postgres(
            host,
            port,
            get("PAGEARR_POSTGRES_USER") ?? "pagearr",
            get("PAGEARR_POSTGRES_PASSWORD") ?? string.Empty,
            get("PAGEARR_POSTGRES_DATABASE") ?? "pagearr");
    }
}
