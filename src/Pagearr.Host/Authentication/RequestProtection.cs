namespace Pagearr.Host.Authentication;

/// <summary>Browser protections in front of the app: CSRF for /api writes and anti-framing headers.</summary>
public static class RequestProtection
{
    public static IApplicationBuilder UseRequestProtection(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "SAMEORIGIN";
        headers["Content-Security-Policy"] = "frame-ancestors 'self'";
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
            || !request.Path.StartsWithSegments("/api") || ApiKeyAuthenticationHandler.HasApiKey(request))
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
