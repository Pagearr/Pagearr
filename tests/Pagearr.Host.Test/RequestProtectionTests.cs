using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Pagearr.Host.Authentication;

namespace Pagearr.Host.Test;

public class RequestProtectionTests
{
    [Test]
    public async Task Cross_site_writes_are_blocked_but_own_page_and_api_key_work()
    {
        await using var factory = new PagearrFactory();
        using var client = await PodcastTests.SignedIn(factory);

        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/v1/config/host/apikey/reset");
        crossSite.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var blocked = await client.SendAsync(crossSite);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var foreignOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/backup");
        foreignOrigin.Headers.Add("Origin", "http://evil.example");
        using var blocked2 = await client.SendAsync(foreignOrigin);
        Assert.That(blocked2.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        using var sameOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/backup");
        sameOrigin.Headers.Add("Sec-Fetch-Site", "same-origin");
        using var ok = await client.SendAsync(sameOrigin);
        Assert.That(ok.IsSuccessStatusCode, Is.True);
        Assert.That(ok.Headers.GetValues("X-Frame-Options").Single(), Is.EqualTo("SAMEORIGIN"));
        Assert.That(ok.Headers.GetValues("Content-Security-Policy").Single(), Does.Contain("default-src 'self'"));
    }

    [TestCase("192.168.1.20", "192.168.1.20:8585", null, true)]
    [TestCase("192.168.1.20", "localhost:8585", null, true)]
    [TestCase("192.168.1.20", "rebind.evil.example", null, false)]
    [TestCase("192.168.1.20", "pagearr.lan", "http://pagearr.lan:8585", true)]
    public void Local_bypass_needs_an_ip_localhost_or_application_url_host(string ip, string host, string? appUrl, bool local)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        context.Request.Host = new HostString(host);
        Assert.That(AuthSettingsService.IsLocalRequest(context, appUrl), Is.EqualTo(local));
    }
}
