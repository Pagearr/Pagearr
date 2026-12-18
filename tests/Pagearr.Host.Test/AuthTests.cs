using System.Net;
using System.Net.Http.Json;
using Pagearr.Host.Api.V1;

namespace Pagearr.Host.Test;

public class AuthTests
{
    private PagearrFactory _factory = null!;

    [SetUp]
    public void SetUp() => _factory = new PagearrFactory();

    [TearDown]
    public async Task TearDown() => await _factory.DisposeAsync();

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static StringContent Json(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    [Test]
    public async Task Api_requires_authentication()
    {
        using var client = _factory.CreateCookieClient();

        using var response = await client.GetAsync(U("/api/v1/system/status"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task First_run_setup_logs_in_and_can_only_happen_once()
    {
        using var client = _factory.CreateCookieClient();

        var before = await client.GetFromJsonAsync<AuthEndpoints.AuthStatus>(U("/api/v1/auth/status"), Web);
        Assert.That(before!.SetupRequired, Is.True);

        using var setup = await client.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"admin","password":"correct horse"}"""));
        Assert.That(setup.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var status = await client.GetAsync(U("/api/v1/system/status"));
        Assert.That(status.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var again = await client.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"evil","password":"correct horse"}"""));
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task Setup_rejects_short_password()
    {
        using var client = _factory.CreateCookieClient();

        using var response = await client.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"admin","password":"short"}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Login_checks_password_and_logout_ends_session()
    {
        using (var setup = _factory.CreateCookieClient())
        {
            (await setup.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"admin","password":"correct horse"}"""))).Dispose();
        }

        using var client = _factory.CreateCookieClient();
        using var wrong = await client.PostAsync(U("/api/v1/auth/login"), Json("""{"username":"admin","password":"wrong password"}"""));
        Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        using var right = await client.PostAsync(U("/api/v1/auth/login"), Json("""{"username":"ADMIN","password":"correct horse"}"""));
        Assert.That(right.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await client.GetAsync(U("/api/v1/system/status"))).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        (await client.PostAsync(U("/api/v1/auth/logout"), null)).Dispose();
        Assert.That((await client.GetAsync(U("/api/v1/system/status"))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Api_key_works_in_header_and_query_and_reset_invalidates_old_key()
    {
        using var client = _factory.CreateCookieClient();
        (await client.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"admin","password":"correct horse"}"""))).Dispose();
        var key = (await client.GetFromJsonAsync<SystemEndpoints.HostConfig>(U("/api/v1/config/host")))!.ApiKey;

        using var anonymous = _factory.CreateClient();
        using var header = new HttpRequestMessage(HttpMethod.Get, U("/api/v1/system/status"));
        header.Headers.Add("X-Api-Key", key);
        Assert.That((await anonymous.SendAsync(header)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await anonymous.GetAsync(U($"/api/v1/system/status?apikey={key}"))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await anonymous.GetAsync(U("/api/v1/system/status?apikey=wrong"))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        (await client.PostAsync(U("/api/v1/config/host/apikey/reset"), null)).Dispose();
        Assert.That((await anonymous.GetAsync(U($"/api/v1/system/status?apikey={key}"))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Unknown_api_route_is_404_not_the_spa()
    {
        using var client = _factory.CreateCookieClient();
        (await client.PostAsync(U("/api/v1/auth/setup"), Json("""{"username":"admin","password":"correct horse"}"""))).Dispose();

        using var response = await client.GetAsync(U("/api/v1/does-not-exist"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
