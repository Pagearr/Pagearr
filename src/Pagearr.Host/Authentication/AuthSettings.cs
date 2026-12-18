using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.DataProtection;
using Pagearr.Core.Configuration;

namespace Pagearr.Host.Authentication;

/// <summary>Sonarr's choices plus OIDC. Forms and OIDC both end in the login cookie.</summary>
public enum AuthenticationMethod
{
    Forms,
    Basic,
    Oidc,
    External,
}

public enum AuthenticationRequired
{
    Enabled,
    DisabledForLocalAddresses,
}

/// <param name="OidcClientSecret">Never returned to the UI; "********" keeps the stored value.</param>
public sealed record AuthSettings(
    AuthenticationMethod Method,
    AuthenticationRequired Required,
    string? ApplicationUrl,
    string? OidcAuthority,
    string? OidcClientId,
    string? OidcClientSecret,
    string? OidcScopes,
    string? OidcButtonLabel)
{
    public bool OidcConfigured => !string.IsNullOrWhiteSpace(OidcAuthority) && !string.IsNullOrWhiteSpace(OidcClientId);
}

/// <summary>Reads and saves authentication settings (config table), with the OIDC secret encrypted.</summary>
public sealed class AuthSettingsService(ConfigRepository config, IDataProtectionProvider protection)
{
    public const string SecretMask = "********";
    private readonly IDataProtector _protector = protection.CreateProtector("Pagearr.Auth.Oidc");
    private AuthSettings? _cached;

    public event Action? Changed;

    public AuthSettings Get()
    {
        if (_cached is { } cached)
        {
            return cached;
        }

        string? secret = null;
        if (config.Get("OidcClientSecret") is { Length: > 0 } stored)
        {
            try
            {
                secret = _protector.Unprotect(stored);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                secret = null; // keys lost (restored DB without /config/keys): enter the secret again
            }
        }

        return _cached = new AuthSettings(
            Enum.TryParse<AuthenticationMethod>(config.Get("AuthenticationMethod"), true, out var m) ? m : AuthenticationMethod.Forms,
            Enum.TryParse<AuthenticationRequired>(config.Get("AuthenticationRequired"), true, out var r) ? r : AuthenticationRequired.Enabled,
            config.Get("ApplicationUrl"),
            config.Get("OidcAuthority"),
            config.Get("OidcClientId"),
            secret,
            config.Get("OidcScopes") ?? "openid profile email",
            config.Get("OidcButtonLabel"));
    }

    public Dictionary<string, string[]>? Validate(AuthSettings input)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.ApplicationUrl is { Length: > 0 } url && !IsHttpUrl(url))
        {
            errors["applicationUrl"] = ["Enter a full URL such as https://pagearr.example.com, or leave it empty."];
        }

        if (input.Method == AuthenticationMethod.Oidc)
        {
            if (string.IsNullOrWhiteSpace(input.OidcAuthority) || !IsHttpUrl(input.OidcAuthority))
            {
                errors["oidcAuthority"] = ["Enter the issuer URL, e.g. https://auth.example.com/application/o/pagearr/."];
            }

            if (string.IsNullOrWhiteSpace(input.OidcClientId))
            {
                errors["oidcClientId"] = ["Enter the client ID."];
            }

            if (string.IsNullOrWhiteSpace(input.OidcClientSecret) && Get().OidcClientSecret is null)
            {
                errors["oidcClientSecret"] = ["Enter the client secret."];
            }
        }

        return errors.Count > 0 ? errors : null;
    }

    public void Save(AuthSettings input)
    {
        config.Set("AuthenticationMethod", input.Method.ToString());
        config.Set("AuthenticationRequired", input.Required.ToString());
        config.Set("ApplicationUrl", input.ApplicationUrl?.Trim().TrimEnd('/') ?? string.Empty);
        config.Set("OidcAuthority", input.OidcAuthority?.Trim() ?? string.Empty);
        config.Set("OidcClientId", input.OidcClientId?.Trim() ?? string.Empty);
        config.Set("OidcScopes", string.IsNullOrWhiteSpace(input.OidcScopes) ? "openid profile email" : input.OidcScopes.Trim());
        config.Set("OidcButtonLabel", input.OidcButtonLabel?.Trim() ?? string.Empty);
        if (!string.IsNullOrEmpty(input.OidcClientSecret) && input.OidcClientSecret != SecretMask)
        {
            config.Set("OidcClientSecret", _protector.Protect(input.OidcClientSecret));
        }

        _cached = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// Loopback or private (LAN) address, and not proxied: a request through a reverse proxy carries
    /// X-Forwarded-For and is never treated as local, so "Disabled for Local Addresses" cannot be bypassed from outside.
    /// </summary>
    public static bool IsLocalRequest(HttpContext context, string? applicationUrl = null)
    {
        // DNS rebinding guard: a hostile domain pointed at a LAN address would otherwise count as local.
        var host = context.Request.Host.Host;
        var appHost = Uri.TryCreate(applicationUrl, UriKind.Absolute, out var app) ? app.Host : null;
        if (!IPAddress.TryParse(host.Trim('[', ']'), out _) && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(host, appHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (context.Request.Headers.ContainsKey("X-Forwarded-For") || context.Request.Headers.ContainsKey("Forwarded")
            || context.Connection.RemoteIpAddress is not { } ip)
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6LinkLocal;
        }

        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
