using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Pagearr.Core.Authentication;

namespace Pagearr.Host.Authentication;

/// <summary>
/// The default scheme. Picks how a request is authenticated, like Sonarr: API key first, then local-address bypass
/// when enabled, then the chosen method (Forms/OIDC cookie, Basic header or External = trust the reverse proxy).
/// </summary>
internal sealed class PagearrAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AuthSettingsService settings,
    UserService users)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (ApiKeyAuthenticationHandler.HasApiKey(Request))
        {
            return await Context.AuthenticateAsync(AuthenticationSetup.ApiKeyScheme);
        }

        var auth = settings.Get();
        if (auth.Required == AuthenticationRequired.DisabledForLocalAddresses && AuthSettingsService.IsLocalRequest(Context, auth.ApplicationUrl))
        {
            return Success("Local");
        }

        switch (auth.Method)
        {
            case AuthenticationMethod.External:
                return Success("External");
            case AuthenticationMethod.Basic:
                return Basic();
            default:
                var cookie = await Context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return cookie.Succeeded ? AuthenticateResult.Success(new AuthenticationTicket(cookie.Principal!, Scheme.Name)) : cookie;
        }
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (settings.Get().Method == AuthenticationMethod.Basic && users.AnyUsers())
        {
            Response.Headers.WWWAuthenticate = "Basic realm=\"Pagearr\", charset=\"UTF-8\"";
        }

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string User, DateTime Until)> BasicCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Count, DateTime Window)> BasicFailures = new();

    private AuthenticateResult Basic()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) || header.Parameter is null)
        {
            return AuthenticateResult.NoResult();
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter));
        }
        catch (FormatException)
        {
            return AuthenticateResult.Fail("Malformed Basic header");
        }

        // PBKDF2 on every request is slow on purpose: remember a good header briefly (keyed by its hash) and rate-limit failures per IP.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(header.Parameter)));
        var now = DateTime.UtcNow;
        if (BasicCache.TryGetValue(key, out var cached) && cached.Until > now)
        {
            return Success(cached.User);
        }

        var ip = Context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (BasicFailures.TryGetValue(ip, out var failures) && failures.Window > now && failures.Count >= 10)
        {
            return AuthenticateResult.Fail("Too many failed logins, try again in a minute");
        }

        var colon = decoded.IndexOf(':', StringComparison.Ordinal);
        var user = colon > 0 ? users.Authenticate(decoded[..colon], decoded[(colon + 1)..]) : null;
        if (user is null)
        {
            BasicFailures.AddOrUpdate(ip, _ => (1, now.AddMinutes(1)), (_, f) => f.Window > now ? (f.Count + 1, f.Window) : (1, now.AddMinutes(1)));
            return AuthenticateResult.Fail("Wrong username or password");
        }

        if (BasicCache.Count > 1000)
        {
            BasicCache.Clear();
        }

        BasicCache[key] = (user.Username, now.AddMinutes(5));
        return Success(user.Username);
    }

    private AuthenticateResult Success(string name) =>
        AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], Scheme.Name)), Scheme.Name));
}
