using System.Globalization;
using Pagearr.Common;
using Pagearr.Core.Datastore;

namespace Pagearr.Host;

/// <summary>Bootstrap settings read from environment variables (PAGEARR_*).</summary>
internal static class HostSettings
{
    public const int DefaultPort = 8585;

    public static int Port(Func<string, string?> get) => Port(get("PAGEARR_PORT"), DefaultPort);

    public static int SslPort(Func<string, string?> get) => Port(get("PAGEARR_SSL_PORT"), 8586);

    private static int Port(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536 ? port : fallback;

    /// <summary>"/pagearr" when Pagearr runs under a path of a reverse proxy, otherwise empty.</summary>
    public static string UrlBase(Func<string, string?> get)
    {
        var value = (get("PAGEARR_URL_BASE") ?? string.Empty).Trim().Trim('/');
        return value.Length == 0 ? string.Empty
            : value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/') ? "/" + value
            : throw new InvalidOperationException("PAGEARR_URL_BASE can only have letters, digits, '-', '_', '.' and '/'.");
    }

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
