using System.Net;
using Pagearr.Common;
using Pagearr.Core.Http;

namespace Pagearr.Core.Test;

public class SafetyTests
{
    [TestCase("127.0.0.1", true)]
    [TestCase("::1", true)]
    [TestCase("169.254.169.254", true)]
    [TestCase("0.0.0.0", true)]
    [TestCase("::ffff:127.0.0.1", true)]
    [TestCase("fe80::1", true)]
    [TestCase("224.0.0.1", true)]
    [TestCase("192.168.1.10", false)]
    [TestCase("10.0.0.5", false)]
    [TestCase("93.184.216.34", false)]
    public void Blocks_local_and_reserved_addresses(string address, bool blocked) =>
        Assert.That(ExternalHttp.IsBlocked(IPAddress.Parse(address)), Is.EqualTo(blocked));

    [TestCase("ftp://example.com/feed")]
    [TestCase("file:///etc/passwd")]
    [TestCase("https://user:pass@example.com/feed")]
    [TestCase("not a url")]
    public void Rejects_unsupported_urls(string url) => Assert.That(ExternalHttp.ValidateUrl(url, out _), Is.Not.Null);

    [TestCase("A/B\\C:D", ExpectedResult = "A B C-D")]
    [TestCase("..", ExpectedResult = "Untitled")]
    [TestCase("CON", ExpectedResult = "Untitled")]
    [TestCase("Title. ", ExpectedResult = "Title")]
    [TestCase("  many   spaces ", ExpectedResult = "many spaces")]
    public string Cleans_file_names(string name) => FileNames.Clean(name);

    [Test]
    public void Inside_refuses_paths_outside_the_folder()
    {
        var root = Path.GetTempPath();
        Assert.Multiple(() =>
        {
            Assert.That(FileNames.Inside(root, "a.mp3"), Does.StartWith(Path.GetFullPath(root)));
            Assert.Throws<InvalidOperationException>(() => FileNames.Inside(root, "..", "x"));
        });
    }

    [TestCase("GET /api/v1/queue?apikey=abc123def&x=1", ExpectedResult = "GET /api/v1/queue?apikey=(removed)&x=1")]
    [TestCase("X-Api-Key: abc123", ExpectedResult = "X-Api-Key: (removed)")]
    [TestCase("{\"password\":\"hunter2\"}", ExpectedResult = "{\"password\":\"(removed)\"}")]
    [TestCase("https://user:secret@host/feed", ExpectedResult = "https://user:(removed)@host/feed")]
    [TestCase("Overriding address(es) 'http://*:8080'", ExpectedResult = "Overriding address(es) 'http://*:8080'")]
    public string Cleanses_secrets(string message) => LogCleanser.Cleanse(message);

    [Test]
    public async Task Follows_long_podcast_tracker_redirect_chains()
    {
        var http = new ExternalHttp(new StubFactory(new RedirectChain(8)));
        using var result = await http.GetAsync(new Uri("https://www.podtrac.com/pts/redirect.mp3/x"), CancellationToken.None);
        Assert.That(result.FinalUri.AbsolutePath, Is.EqualTo("/hop/8"));
    }

    private sealed class RedirectChain(int hops) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var hop = request.RequestUri!.AbsolutePath.StartsWith("/hop/") ? int.Parse(request.RequestUri.AbsolutePath[5..]) : 0;
            if (hop >= hops)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }

            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri($"https://tracker{hop + 1}.example/hop/{hop + 1}");
            return Task.FromResult(response);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
