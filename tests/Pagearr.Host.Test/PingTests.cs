using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Pagearr.Host.Test;

public class PingTests
{
    [Test]
    public async Task Ping_returns_ok_and_creates_database()
    {
        var dir = Directory.CreateTempSubdirectory("pagearr-host-").FullName;
        Environment.SetEnvironmentVariable("PAGEARR_CONFIG_DIR", dir);
        try
        {
            await using var factory = new WebApplicationFactory<Program>();
            using var client = factory.CreateClient();

            using var response = await client.GetAsync(new Uri("/ping", UriKind.Relative));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("OK"));
            Assert.That(File.Exists(Path.Combine(dir, "pagearr.db")), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PAGEARR_CONFIG_DIR", null);
        }
    }

    [TestCase(null, ExpectedResult = HostSettings.DefaultPort)]
    [TestCase("9000", ExpectedResult = 9000)]
    [TestCase("70000", ExpectedResult = HostSettings.DefaultPort)]
    [TestCase("abc", ExpectedResult = HostSettings.DefaultPort)]
    public int Port_parsing(string? value) => HostSettings.Port(_ => value);
}
