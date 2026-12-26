namespace Pagearr.Host.Authentication;

/// <summary>Browser protections in front of the app: CSRF for /api writes and anti-framing headers.</summary>
public static class RequestProtection
{
    // Scripts only from Pagearr itself, so text from feeds and indexers can never run as code.
    // Search results show covers straight from their source, hence images from anywhere.
    private const string ContentSecurityPolicy =
        "default-src 'self'; font-src 'self' data:; img-src 'self' data: http: https:; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    public static IApplicationBuilder UseRequestProtection(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "SAMEORIGIN";
        headers["Content-Security-Policy"] = ContentSecurityPolicy;
        headers["Referrer-Policy"] = "same-origin";

        if (IsCrossSiteWrite(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Cross-site request blocked.");
            return;
        }

        await next();
    });

    /// <summary>
    /// A write to /api that a browser sent on behalf of another site. Cookie, Basic and local-address logins are all
    /// sent automatically by the browser, so writes must come from Pagearr's own page or carry the API key.
    /// </summary>
    public static bool IsCrossSiteWrite(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)
            || !(request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/arr")) || ApiKeyAuthenticationHandler.HasApiKey(request))
        {
            return false;
        }

        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();
        if (fetchSite is "cross-site" or "same-site")
        {
            return true;
        }

        if (fetchSite is "same-origin" or "none")
        {
            return false; // the browser vouches for it (also behind proxies that rewrite Host)
        }

        // Older browsers without Sec-Fetch-*: Origin must be this host. Scripts and apps send neither header.
        var origin = request.Headers.Origin.ToString();
        return origin.Length > 0 && (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase));
    }
}
