using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Pagearr.Common;

namespace Pagearr.Host.Authentication;

internal static class AuthenticationSetup
{
    public const string Scheme = "Pagearr";
    public const string ApiKeyScheme = "ApiKey";
    public const string LoginRateLimit = "login";

    public static IServiceCollection AddPagearrAuthentication(this IServiceCollection services, AppFolders folders)
    {
        // Keys in the config folder so logins survive restarts and container upgrades.
        services.AddDataProtection()
            .SetApplicationName("Pagearr")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(folders.ConfigDir, "keys")));

        services.AddAuthentication(Scheme)
            .AddPolicyScheme(Scheme, Scheme, o => o.ForwardDefaultSelector = context =>
                ApiKeyAuthenticationHandler.HasApiKey(context.Request)
                    ? ApiKeyScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyScheme, null)
            .AddCookie(o =>
            {
                o.Cookie.Name = "PagearrAuth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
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
