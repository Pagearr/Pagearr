using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Pagearr.Host.Authentication;

/// <summary>
/// Builds the OIDC options from the saved settings. Saving clears the cached options, so new settings apply
/// without a restart. Authorization code flow with PKCE; the user is signed in with the normal Pagearr cookie.
/// </summary>
internal sealed class OidcOptionsSetup : IConfigureNamedOptions<OpenIdConnectOptions>
{
    private readonly AuthSettingsService _settings;

    public OidcOptionsSetup(AuthSettingsService settings, IOptionsMonitorCache<OpenIdConnectOptions> cache)
    {
        _settings = settings;
        settings.Changed += () => cache.TryRemove(AuthenticationSetup.OidcScheme);
    }

    public void Configure(OpenIdConnectOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        if (name != AuthenticationSetup.OidcScheme)
        {
            return;
        }

        var auth = _settings.Get();

        // The handler is created on every request to check for its callback path, so it needs valid options even
        // when OIDC is not set up. Nothing is fetched from this placeholder until someone starts an OIDC login.
        options.Authority = auth.OidcConfigured ? auth.OidcAuthority!.Trim() : "https://oidc.invalid";
        options.ClientId = auth.OidcConfigured ? auth.OidcClientId!.Trim() : "unconfigured";
        options.ClientSecret = auth.OidcClientSecret;
        options.RequireHttpsMetadata = options.Authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.CallbackPath = "/signin-oidc";
        options.SaveTokens = false;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "preferred_username";
        options.Scope.Clear();
        foreach (var scope in (auth.OidcScopes ?? "openid profile email").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            options.Scope.Add(scope);
        }

        // Works over plain http on a LAN: Lax correlation/nonce cookies survive the redirect back.
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.Events.OnRedirectToIdentityProvider = context =>
        {
            // Behind a reverse proxy the request URL is internal; the Application URL gives the public callback.
            if (_settings.Get().ApplicationUrl is { Length: > 0 } url)
            {
                context.ProtocolMessage.RedirectUri = url.TrimEnd('/') + "/signin-oidc";
            }

            return Task.CompletedTask;
        };
        options.Events.OnTokenValidated = context =>
        {
            var principal = context.Principal!;
            var name = principal.FindFirst("preferred_username")?.Value ?? principal.FindFirst("email")?.Value
                ?? principal.FindFirst("sub")?.Value ?? "oidc";
            context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, name), new Claim("auth_method", "oidc")], CookieAuthenticationDefaults.AuthenticationScheme));
            context.Properties!.IsPersistent = true;
            return Task.CompletedTask;
        };
        options.Events.OnRemoteFailure = context =>
        {
            context.Response.Redirect(context.Request.PathBase + "/?oidcError=" + Uri.EscapeDataString(context.Failure?.Message ?? "Sign-in failed"));
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }
}
