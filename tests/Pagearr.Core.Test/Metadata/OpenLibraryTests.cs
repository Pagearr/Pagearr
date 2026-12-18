using System.Net;
using System.Text;
using Pagearr.Common;
using Pagearr.Core.Metadata;

namespace Pagearr.Core.Test.Metadata;

public class OpenLibraryTests
{
    private static readonly OpenLibrarySettings Settings = new() { BaseUrl = "https://ol.test/" };

    [Test]
    public async Task Search_maps_docs()
    {
        var fake = new Fake { ["/search.json"] = """
            {"docs":[{"key":"/works/OL45804W","title":"The Hobbit","subtitle":"There and Back Again","author_name":["Tolkien"],"author_key":["OL26320A"],
            "first_publish_year":1937,"isbn":["0261102214","9780261102217"],"cover_i":123,"language":["eng"],"series":["Middle-earth"]}]}
            """ };
        var books = await new OpenLibrary(fake).SearchAsync(Settings, "hobbit", MediaType.Book, default);

        var b = books.Single();
        Assert.That(b.ForeignId, Is.EqualTo("openlibrary:OL45804W"));
        Assert.That(b.Title, Is.EqualTo("The Hobbit: There and Back Again"));
        Assert.That(b.Authors.Single(), Is.EqualTo(new Pagearr.Core.Providers.AuthorMetadata("openlibrary:OL26320A", "Tolkien")));
        Assert.That(b.Isbns, Is.EqualTo(new[] { "9780261102217", "0261102214" }));
        Assert.That(b.CoverUrl, Is.EqualTo("https://covers.openlibrary.org/b/id/123-L.jpg"));
        Assert.That(b.Year, Is.EqualTo(1937));
        Assert.That(b.Series, Is.EqualTo("Middle-earth"));
        Assert.That(fake.Urls[0], Does.Contain("q=hobbit"));
    }

    [Test]
    public async Task Search_detects_isbn()
    {
        var fake = new Fake { ["/search.json"] = """{"docs":[]}""" };
        await new OpenLibrary(fake).SearchAsync(Settings, "978-0-261-10221-7", MediaType.Book, default);
        Assert.That(fake.Urls[0], Does.Contain("q=isbn%3A9780261102217"));
    }

    [Test]
    public async Task Get_reads_work_authors_and_editions()
    {
        var fake = new Fake
        {
            ["/works/OL1W.json"] = """{"title":"T","description":{"value":"Desc"},"covers":[7],"authors":[{"author":{"key":"/authors/OL2A"}}],"first_publish_date":"June 1, 1937"}""",
            ["/authors/OL2A.json"] = """{"name":"Tolkien"}""",
            ["/works/OL1W/editions.json"] = """{"entries":[{"isbn_10":["0261102214"],"isbn_13":["9780261102217"],"languages":[{"key":"/languages/eng"}]}]}""",
        };
        var b = await new OpenLibrary(fake).GetAsync(Settings, "openlibrary:OL1W", default);

        Assert.That(b!.Description, Is.EqualTo("Desc"));
        Assert.That(b.Authors.Single().Name, Is.EqualTo("Tolkien"));
        Assert.That(b.Isbns, Is.EqualTo(new[] { "9780261102217", "0261102214" }));
        Assert.That(b.Language, Is.EqualTo("eng"));
        Assert.That(b.Year, Is.EqualTo(1937));
    }

    [Test]
    public async Task Get_returns_null_on_404_or_foreign_id()
    {
        var provider = new OpenLibrary(new Fake());
        Assert.That(await provider.GetAsync(Settings, "openlibrary:OL9W", default), Is.Null);
        Assert.That(await provider.GetAsync(Settings, "other:1", default), Is.Null);
    }

    private sealed class Fake : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, string> routes = [];

        public List<string> Urls { get; } = [];

        public string this[string path]
        {
            set => routes[path] = value;
        }

        public HttpClient CreateClient(string name) => new(this);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            var response = routes.TryGetValue(request.RequestUri.AbsolutePath, out var json)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}
