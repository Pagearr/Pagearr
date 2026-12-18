using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Pagearr.Common;

namespace Pagearr.Host.Authentication;

internal static class AuthenticationSetup
{
    public const string Scheme = "Pagearr";
    public const string ApiKeyScheme = "ApiKey";
    public const string LoginRateLimit = "login";
    public const string OidcScheme = "oidc";

    public static IServiceCollection AddPagearrAuthentication(this IServiceCollection services, AppFolders folders)
    {
        // Keys in the config folder so logins survive restarts and container upgrades.
        services.AddDataProtection()
            .SetApplicationName("Pagearr")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(folders.ConfigDir, "keys")));

        services.AddSingleton<AuthSettingsService>();
        services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, OidcOptionsSetup>();
        services.AddAuthentication(Scheme)
            .AddScheme<AuthenticationSchemeOptions, PagearrAuthenticationHandler>(Scheme, null)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyScheme, null)
            .AddOpenIdConnect(OidcScheme, _ => { })
            .AddCookie(o =>
            {
                o.Cookie.Name = "PagearrAuth";
                o.Cookie.HttpOnly = true;
                // Lax, not Strict: the OIDC callback is a redirect from the identity provider. API writes are POST/PUT/DELETE,
                // which Lax cookies are not sent with cross-site.
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromDays(7);
                o.SlidingExpiration = true;
            });

        services.AddAuthorization();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });

        return services;
    }
}
