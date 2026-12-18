using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Pagearr.Core.Authentication;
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
        string? OidcButtonLabel = null);

    public sealed record Credentials(string? Username, string? Password);

    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AllowAnonymous();

        auth.MapGet("/status", (HttpContext http, UserService users, AuthSettingsService settings) =>
        {
            var config = settings.Get();
            var oidc = config.Method == AuthenticationMethod.Oidc && config.OidcConfigured;
            return new AuthStatus(!users.AnyUsers(), http.User.Identity?.IsAuthenticated == true, http.User.Identity?.Name,
                config.Method, oidc, oidc ? (string.IsNullOrWhiteSpace(config.OidcButtonLabel) ? "Sign in with SSO" : config.OidcButtonLabel) : null);
        });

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
                await http.ChallengeAsync(AuthenticationSetup.OidcScheme, new AuthenticationProperties { RedirectUri = "/" });
                return Results.Empty;
            }
            catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException)
            {
                // Usually a wrong issuer URL: the discovery document could not be fetched.
                log.LogWarning(e, "Could not start the OIDC login");
                return Results.Redirect("/?oidcError=" + Uri.EscapeDataString("Could not reach the identity provider. Check the issuer URL."));
            }
        });

        // Basic: a top-level visit here makes the browser show its login popup, then returns to the app.
        auth.MapGet("/basic", (HttpContext http) =>
            http.User.Identity?.IsAuthenticated == true ? Results.Redirect("/") : Results.Challenge());

        auth.MapPost("/setup", async (Credentials body, HttpContext http, UserService users) =>
        {
            if (Validate(body) is { } problem)
            {
                return problem;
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

        api.MapPut("/config/auth", (AuthSettings input, AuthSettingsService settings) =>
        {
            if (settings.Validate(input) is { } errors)
            {
                return Results.ValidationProblem(errors, detail: errors.Values.First()[0]);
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
