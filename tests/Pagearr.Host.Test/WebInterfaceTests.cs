using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Core.Jobs;

namespace Pagearr.Host.Test;

public class WebInterfaceTests
{
    [TestCase(null, "/")]
    [TestCase("/pagearr/", "/pagearr/")]
    public async Task Serves_the_page_under_the_url_base(string? urlBase, string expected)
    {
        var web = Directory.CreateTempSubdirectory("pagearr-web-").FullName;
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<base href=\"/\" />");
        await using var root = new PagearrFactory { UrlBase = urlBase };
        await using var factory = root.WithWebHostBuilder(b => b.UseWebRoot(web));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        Assert.That(await client.GetStringAsync(expected + "settings/general"), Is.EqualTo($"<base href=\"{expected}\" />"));
        Assert.That((await client.GetAsync(expected + "api/v1/system/status")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await client.GetAsync("/ping")).IsSuccessStatusCode, Is.True, "the container health check has no base");
        if (urlBase is not null)
        {
            var redirect = await client.GetAsync("/books?a=1");
            Assert.That(redirect.Headers.Location?.ToString(), Is.EqualTo("/pagearr/books?a=1"));
        }
    }

    [Test]
    public async Task Live_updates_tell_when_something_changed()
    {
        await using var factory = new PagearrFactory();
        using var client = await PodcastTests.SignedIn(factory);
        using var response = await client.GetAsync("/api/v1/events", HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.That(await reader.ReadLineAsync(), Is.EqualTo(": connected"));
        await reader.ReadLineAsync();
        factory.Services.GetRequiredService<LiveUpdates>().Changed();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.That(await reader.ReadLineAsync(timeout.Token), Is.EqualTo("data: changed"));
    }
}
