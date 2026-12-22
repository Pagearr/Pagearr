using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Common;

namespace Pagearr.Core.Http;

/// <summary>
/// HTTP for URLs that come from users, feeds and metadata (untrusted). Blocks loopback, link-local
/// (including cloud metadata at 169.254.169.254) and other special addresses at connect time, so
/// DNS tricks and redirects cannot reach them. LAN addresses stay allowed because self-hosted
/// podcasts and services often live there.
/// </summary>
public sealed class ExternalHttp(IHttpClientFactory factory)
{
    public const string ClientName = "external";
    // Podcast ad trackers chain redirects (podtrac -> pdst.fm -> ... -> megaphone is 8 hops).
    private const int MaxRedirects = 15;

    public static void Register(IServiceCollection services)
    {
        services.AddHttpClient(ClientName, client =>
            {
                // Callers set their own deadlines: a feed gets seconds, a large episode download may take an hour.
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Pagearr", BuildInfo.Version.Split('+')[0]));
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(15),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectCallback = ConnectAsync,
            });
        services.AddSingleton<ExternalHttp>();
    }

    /// <summary>Validates that a user-supplied URL is http(s) with a host. Returns an error message or null.</summary>
    public static string? ValidateUrl(string? url, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var parsed) ||
            parsed.Scheme is not ("http" or "https") || string.IsNullOrEmpty(parsed.Host))
        {
            return "Enter a full http:// or https:// address.";
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            return "Addresses with a username or password are not supported.";
        }

        uri = parsed;
        return null;
    }

    /// <summary>Sends a GET, following up to five redirects to http(s) only. The caller disposes the response.</summary>
    public async Task<ExternalResponse> GetAsync(Uri uri, CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseHeadersRead)
    {
        var client = factory.CreateClient(ClientName);
        var current = uri;
        var permanent = true;

        for (var hop = 0; ; hop++)
        {
            var response = await client.GetAsync(current, completion, cancellationToken);
            if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is null)
            {
                return new ExternalResponse(response, current, permanent && current != uri ? current : null);
            }

            response.Dispose();
            if (hop >= MaxRedirects)
            {
                throw new HttpRequestException($"Too many redirects from {uri.Host}.");
            }

            permanent &= response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.PermanentRedirect;
            var next = new Uri(current, response.Headers.Location);
            if (next.Scheme is not ("http" or "https"))
            {
                throw new HttpRequestException($"Redirect to unsupported address '{next.Scheme}:'.");
            }

            current = next;
        }
    }

    /// <summary>Reads the body as bytes, failing when it is larger than <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, long maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            throw new HttpRequestException($"Response is larger than {maxBytes / 1024 / 1024} MB.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new HttpRequestException($"Response is larger than {maxBytes / 1024 / 1024} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    public static bool IsBlocked(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
            address.Equals(IPAddress.Broadcast))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal;
        }

        var b = address.GetAddressBytes();
        return b[0] == 0 // "this network"
            || (b[0] == 169 && b[1] == 254) // link-local, cloud metadata
            || b[0] >= 224; // multicast and reserved
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);
        var allowed = addresses.Where(a => !IsBlocked(a)).ToArray();
        if (allowed.Length == 0)
        {
            throw new HttpRequestException($"Pagearr does not connect to '{host}' because it points to a local or reserved address.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

/// <param name="MovedTo">Set when every redirect was permanent, so stored URLs can be updated.</param>
public sealed record ExternalResponse(HttpResponseMessage Response, Uri FinalUri, Uri? MovedTo) : IDisposable
{
    public void Dispose() => Response.Dispose();
}
