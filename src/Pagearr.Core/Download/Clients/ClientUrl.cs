namespace Pagearr.Core.Download.Clients;

internal static class ClientUrl
{
    public static string Base(string host, int port, bool useSsl, string? urlBase)
    {
        var path = (urlBase ?? string.Empty).Trim().Trim('/');
        return $"{(useSsl ? "https" : "http")}://{host.Trim()}:{port}{(path.Length > 0 ? "/" + path : string.Empty)}";
    }
}
