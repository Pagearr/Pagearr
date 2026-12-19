using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Host.Authentication;

namespace Pagearr.Host.Test;

public class AuthMethodTests
{
    private PagearrFactory _factory = null!;

    [SetUp]
    public void SetUp() => _factory = new PagearrFactory();

    [TearDown]
    public async Task TearDown() => await _factory.DisposeAsync();

    private static object Settings(string method, string required = "enabled", string? secret = null) => new
    {
        method,
        required,
        oidcAuthority = method == "oidc" ? "https://auth.example.com/application/o/pagearr/" : null,
        oidcClientId = method == "oidc" ? "pagearr" : null,
        oidcClientSecret = secret,
    };

    [Test]
    public async Task Basic_accepts_correct_password_and_sends_challenge()
    {
        using var admin = await PodcastTests.SignedIn(_factory);
        (await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("basic"))).EnsureSuccessStatusCode();

        using var anon = _factory.CreateClient();
        using var denied = await anon.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative));
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(denied.Headers.WwwAuthenticate.ToString(), Does.StartWith("Basic"));

        anon.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String("admin:wrong-password"u8.ToArray()));
        using var wrong = await anon.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative));
        Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        anon.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String("admin:correct-horse-battery"u8.ToArray()));
        using var ok = await anon.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative));
        Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task First_run_can_skip_the_password_from_the_local_network_only()
    {
        using var local = _factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, LocalAddressFilter>())).CreateClient();
        using var remote = _factory.CreateClient();

        using var refused = await remote.PostAsync(new Uri("/api/v1/auth/skip", UriKind.Relative), null);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var skipped = await local.PostAsync(new Uri("/api/v1/auth/skip", UriKind.Relative), null);
        Assert.That(skipped.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var localStatus = await local.GetFromJsonAsync<JsonElement>("/api/v1/auth/status");
        var remoteStatus = await remote.GetFromJsonAsync<JsonElement>("/api/v1/auth/status");
        Assert.Multiple(async () =>
        {
            Assert.That(localStatus.GetProperty("setupRequired").GetBoolean(), Is.False);
            Assert.That(localStatus.GetProperty("authenticated").GetBoolean(), Is.True);
            Assert.That(localStatus.GetProperty("hasUsers").GetBoolean(), Is.False);
            Assert.That(remoteStatus.GetProperty("localOnly").GetBoolean(), Is.True);
            Assert.That((await remote.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await remote.PostAsJsonAsync("/api/v1/auth/setup", new { username = "x", password = "correct-horse-battery" })).StatusCode,
                Is.EqualTo(HttpStatusCode.Forbidden), "nobody outside can claim the instance");
            Assert.That((await local.PutAsJsonAsync("/api/v1/config/auth", Settings("forms"))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest),
                "requiring a login without a user would lock everyone out");
        });

        using var created = await local.PostAsJsonAsync("/api/v1/auth/setup", new { username = "admin", password = "correct-horse-battery" });
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await remote.GetFromJsonAsync<JsonElement>("/api/v1/auth/status")).GetProperty("localOnly").GetBoolean(), Is.False);
    }

    /// <summary>TestServer requests have no remote address; this makes them come from 127.0.0.1.</summary>
    private sealed class LocalAddressFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    [Test]
    public async Task External_trusts_the_proxy_and_local_bypass_ignores_proxied_requests()
    {
        using var admin = await PodcastTests.SignedIn(_factory);
        (await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("external"))).EnsureSuccessStatusCode();
        using var anon = _factory.CreateClient();
        using var external = await anon.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative));
        Assert.That(external.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // TestServer has no remote address, so it is never "local": the bypass must not let it in.
        (await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("forms", "disabledForLocalAddresses"))).EnsureSuccessStatusCode();
        using var bypass = await anon.GetAsync(new Uri("/api/v1/system/status", UriKind.Relative));
        Assert.That(bypass.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Oidc_settings_validate_mask_the_secret_and_show_the_button()
    {
        using var admin = await PodcastTests.SignedIn(_factory);
        using var missing = await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("oidc"));
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        (await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("oidc", secret: "s3cret-value"))).EnsureSuccessStatusCode();
        var saved = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/auth");
        Assert.That(saved.GetProperty("oidcClientSecret").GetString(), Is.EqualTo(AuthSettingsService.SecretMask));

        // Sending the mask back keeps the stored secret.
        (await admin.PutAsJsonAsync("/api/v1/config/auth", Settings("oidc", secret: AuthSettingsService.SecretMask))).EnsureSuccessStatusCode();

        using var anon = _factory.CreateClient(new() { AllowAutoRedirect = false });
        var status = await anon.GetFromJsonAsync<JsonElement>("/api/v1/auth/status");
        Assert.That(status.GetProperty("oidcEnabled").GetBoolean(), Is.True);

        // The login starts the code flow; the provider is not contacted until then (fails here: no real issuer).
        using var start = await anon.GetAsync(new Uri("/api/v1/auth/oidc/login", UriKind.Relative));
        Assert.That(start.StatusCode, Is.Not.EqualTo(HttpStatusCode.NotFound));

        // Forms login still works as a fallback.
        using var login = await anon.PostAsJsonAsync("/api/v1/auth/login", new { username = "admin", password = "correct-horse-battery" });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public void Local_address_rules()
    {
        static bool Local(string ip, bool proxied = false)
        {
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost:8585");
            if (proxied)
            {
                context.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
            }

            return AuthSettingsService.IsLocalRequest(context);
        }

        Assert.Multiple(() =>
        {
            Assert.That(Local("127.0.0.1"), Is.True);
            Assert.That(Local("192.168.1.20"), Is.True);
            Assert.That(Local("10.12.0.30"), Is.True);
            Assert.That(Local("172.20.0.1"), Is.True);
            Assert.That(Local("::ffff:192.168.1.20"), Is.True);
            Assert.That(Local("8.8.8.8"), Is.False);
            Assert.That(Local("172.32.0.1"), Is.False);
            Assert.That(Local("127.0.0.1", proxied: true), Is.False);
        });
    }
}
