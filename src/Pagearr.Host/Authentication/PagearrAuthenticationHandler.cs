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
        if (auth.Required == AuthenticationRequired.DisabledForLocalAddresses && AuthSettingsService.IsLocalRequest(Context))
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

        var colon = decoded.IndexOf(':', StringComparison.Ordinal);
        var user = colon > 0 ? users.Authenticate(decoded[..colon], decoded[(colon + 1)..]) : null;
        return user is null ? AuthenticateResult.Fail("Wrong username or password") : Success(user.Username);
    }

    private AuthenticateResult Success(string name) =>
        AuthenticateResult.Success(new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], Scheme.Name)), Scheme.Name));
}
