namespace Pagearr.Core.Download.Clients;

internal static class ClientUrl
{
    public static IEnumerable<(string Field, string Message)> ValidatePort(int port) =>
        port is < 1 or > 65535 ? [("Port", "Port must be between 1 and 65535.")] : [];

    public static string Base(string host, int port, bool useSsl, string? urlBase)
    {
        var path = (urlBase ?? string.Empty).Trim().Trim('/');
        return $"{(useSsl ? "https" : "http")}://{host.Trim()}:{port}{(path.Length > 0 ? "/" + path : string.Empty)}";
    }
}
