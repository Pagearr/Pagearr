using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Pagearr.Core.Authentication;
using Pagearr.Core.Configuration;
using Pagearr.Host.Authentication;

namespace Pagearr.Host.Api.V1;

internal static class AuthEndpoints
{
    public sealed record AuthStatus(
        bool SetupRequired,
        bool Authenticated,
        string? Username,
        AuthenticationMethod Method = AuthenticationMethod.Forms,
        bool OidcEnabled = false,
        string? OidcButtonLabel = null,
        bool HasUsers = true,
        bool LocalOnly = false);

    /// <summary>Set when the first run was finished without an account ("Disabled for Local Addresses", no users).</summary>
    public const string SetupSkippedKey = "AuthenticationSetupSkipped";

    public sealed record Credentials(string? Username, string? Password);

    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AllowAnonymous();

        auth.MapGet("/status", (HttpContext http, UserService users, AuthSettingsService settings, ConfigRepository configRepository) =>
        {
            var config = settings.Get();
            var oidc = config.Method == AuthenticationMethod.Oidc && config.OidcConfigured;
            var hasUsers = users.AnyUsers();
            var skipped = configRepository.Get(SetupSkippedKey) == "true";
            var authenticated = http.User.Identity?.IsAuthenticated == true;
            return new AuthStatus(!hasUsers && !skipped, authenticated, http.User.Identity?.Name,
                config.Method, oidc, oidc ? (string.IsNullOrWhiteSpace(config.OidcButtonLabel) ? "Sign in with SSO" : config.OidcButtonLabel) : null,
                hasUsers, !hasUsers && skipped && !authenticated);
        });

        // First run without an account: no login from the local network, nothing from outside until a user exists.
        auth.MapPost("/skip", (HttpContext http, UserService users, AuthSettingsService settings, ConfigRepository config) =>
        {
            if (users.AnyUsers())
            {
                return Results.Problem("Setup has already been completed.", statusCode: StatusCodes.Status409Conflict);
            }

            if (!AuthSettingsService.IsLocalRequest(http, settings.Get().ApplicationUrl))
            {
                return Results.Problem(
                    "Pagearr can only be used without a password from your local network. Open it by its LAN address (not through a reverse proxy), or create an account.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            settings.Save(settings.Get() with { Method = AuthenticationMethod.Forms, Required = AuthenticationRequired.DisabledForLocalAddresses });
            config.Set(SetupSkippedKey, "true");
            return Results.NoContent();
        }).RequireRateLimiting(AuthenticationSetup.LoginRateLimit);

        // Starts the OIDC login; the identity provider redirects back to /signin-oidc.
        auth.MapGet("/oidc/login", async (HttpContext http, AuthSettingsService settings, UserService users, ILogger<AuthStatus> log) =>
        {
            var config = settings.Get();
            if (config.Method != AuthenticationMethod.Oidc || !config.OidcConfigured || !users.AnyUsers())
            {
                return Results.NotFound();
            }

            try
            {
                await http.ChallengeAsync(AuthenticationSetup.OidcScheme, new AuthenticationProperties { RedirectUri = http.Request.PathBase + "/" });
                return Results.Empty;
            }
            catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException)
            {
                // Usually a wrong issuer URL: the discovery document could not be fetched.
                log.LogWarning(e, "Could not start the OIDC login");
                return Results.Redirect(http.Request.PathBase + "/?oidcError=" + Uri.EscapeDataString("Could not reach the identity provider. Check the issuer URL."));
            }
        });

        // Basic: a top-level visit here makes the browser show its login popup, then returns to the app.
        auth.MapGet("/basic", (HttpContext http) =>
            http.User.Identity?.IsAuthenticated == true ? Results.Redirect(http.Request.PathBase + "/") : Results.Challenge());

        auth.MapPost("/setup", async (Credentials body, HttpContext http, UserService users, AuthSettingsService settings, ConfigRepository config) =>
        {
            if (Validate(body) is { } problem)
            {
                return problem;
            }

            // After a password-free first run, only someone who can already use Pagearr may create the first account.
            if (config.Get(SetupSkippedKey) == "true" && http.User.Identity?.IsAuthenticated != true && !AuthSettingsService.IsLocalRequest(http, settings.Get().ApplicationUrl))
            {
                return Results.Problem("Create the first account from your local network.", statusCode: StatusCodes.Status403Forbidden);
            }

            var user = users.CreateFirstUser(body.Username!.Trim(), body.Password!);
            if (user is null)
            {
                return Results.Problem("Setup has already been completed.", statusCode: StatusCodes.Status409Conflict);
            }

            await SignInAsync(http, user);
            return Results.Ok(new AuthStatus(false, true, user.Username));
        }).RequireRateLimiting(AuthenticationSetup.LoginRateLimit);

        auth.MapPost("/login", async (Credentials body, HttpContext http, UserService users) =>
        {
            var user = body.Username is null || body.Password is null
                ? null
                : users.Authenticate(body.Username.Trim(), body.Password);
            if (user is null)
            {
                return Results.Problem("Wrong username or password.", statusCode: StatusCodes.Status401Unauthorized);
            }

            await SignInAsync(http, user);
            return Results.Ok(new AuthStatus(false, true, user.Username));
        }).RequireRateLimiting(AuthenticationSetup.LoginRateLimit);

        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        api.MapGet("/config/auth", (AuthSettingsService settings) => Masked(settings.Get()));

        api.MapPut("/config/auth", (AuthSettings input, AuthSettingsService settings, UserService users) =>
        {
            if (settings.Validate(input) is { } errors)
            {
                return Results.ValidationProblem(errors, detail: errors.Values.First()[0]);
            }

            // Without a user, "Enabled" would lock everyone out (External leaves it to the proxy).
            if (!users.AnyUsers() && input.Required == AuthenticationRequired.Enabled && input.Method != AuthenticationMethod.External)
            {
                const string message = "Add a user first, otherwise nobody can sign in.";
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["required"] = [message] }, detail: message);
            }

            settings.Save(input);
            return Results.Ok(Masked(settings.Get()));
        });
    }

    private static AuthSettings Masked(AuthSettings settings) =>
        settings with { OidcClientSecret = settings.OidcClientSecret is null ? null : AuthSettingsService.SecretMask };

    private static IResult? Validate(Credentials body)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body.Username) || body.Username.Trim().Length > 100)
        {
            errors["username"] = ["Username is required (max 100 characters)."];
        }

        if (body.Password is null || body.Password.Length < UserService.MinPasswordLength)
        {
            errors["password"] = [$"Password must be at least {UserService.MinPasswordLength} characters."];
        }

        return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
    }

    private static Task SignInAsync(HttpContext http, User user)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, user.Username), new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true });
    }
}
