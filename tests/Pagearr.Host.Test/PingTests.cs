using System.Net;

namespace Pagearr.Host.Test;

public class PingTests
{
    [Test]
    public async Task Ping_returns_ok_and_creates_database()
    {
        await using var factory = new PagearrFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/ping", UriKind.Relative));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("OK"));
        Assert.That(File.Exists(Path.Combine(factory.ConfigDir, "pagearr.db")), Is.True);
    }

    [TestCase(null, ExpectedResult = HostSettings.DefaultPort)]
    [TestCase("9000", ExpectedResult = 9000)]
    [TestCase("70000", ExpectedResult = HostSettings.DefaultPort)]
    [TestCase("abc", ExpectedResult = HostSettings.DefaultPort)]
    public int Port_parsing(string? value) => HostSettings.Port(_ => value);
}
