using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Pagearr.Core.Authentication;
using Pagearr.Host.Authentication;

namespace Pagearr.Host.Api.V1;

internal static class AuthEndpoints
{
    public sealed record AuthStatus(bool SetupRequired, bool Authenticated, string? Username);

    public sealed record Credentials(string? Username, string? Password);

    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AllowAnonymous();

        auth.MapGet("/status", (HttpContext http, UserService users) => new AuthStatus(
            !users.AnyUsers(),
            http.User.Identity?.IsAuthenticated == true,
            http.User.Identity?.Name));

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
    }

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
