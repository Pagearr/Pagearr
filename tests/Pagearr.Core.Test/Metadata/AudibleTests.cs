using System.Net;
using Pagearr.Common;
using Pagearr.Core.Metadata;

namespace Pagearr.Core.Test.Metadata;

public class AudibleTests
{
    private const string Book = """
        {"asin":"B00I2VWW5U","title":"Red Rising","authors":[{"asin":"B00EDBZVNI","name":"Pierce Brown"},{"name":"Someone - translator"}],
         "narrators":[{"name":"Tim Gerard Reynolds"}],"series":[{"title":"Red Rising","sequence":"1"}],"runtime_length_min":972,"release_date":"2014-01-28",
         "language":"english","content_type":"Product","product_images":{"500":"https://a.test/500.jpg"},"publisher_summary":"<p><b>Bold</b></p>"}
        """;

    [Test]
    public async Task Reads_audiobooks()
    {
        var fake = new Fake();
        var audible = new Audible(fake);
        var settings = new AudibleSettings { Store = "uk" };
        var book = (await audible.SearchAsync(settings, "red rising", MediaType.Audiobook, default)).Single();

        Assert.That((book.ForeignId, book.Title, book.Series, book.Language, book.RuntimeMinutes), Is.EqualTo(("audible:uk:B00I2VWW5U", "Red Rising", "Red Rising", "eng", 972)));
        Assert.That((book.Authors.Single().Name, book.Narrators.Single(), book.ReleaseDate, book.Description), Is.EqualTo(("Pierce Brown", "Tim Gerard Reynolds", new DateOnly(2014, 1, 28), "Bold")));
        Assert.That((await audible.GetAsync(new AudibleSettings(), book.ForeignId, default))?.Title, Is.EqualTo("Red Rising"));
        Assert.That(fake.Hosts, Is.All.EqualTo("api.audible.co.uk"), "the store the id came from");
    }

    [Test]
    public async Task Leaves_books_and_other_ids_to_other_sources()
    {
        var fake = new Fake();
        Assert.That(await new Audible(fake).SearchAsync(new AudibleSettings(), "red rising", MediaType.Book, default), Is.Empty);
        Assert.That(await new Audible(fake).GetAsync(new AudibleSettings(), "openlibrary:OL1W", default), Is.Null);
        Assert.That(fake.Hosts, Is.Empty);
        Assert.That(await new Audible(fake).GetAsync(new AudibleSettings(), "audible:us:B000000000", default), Is.Null, "unknown id");
    }

    [TestCase("Iron Gold (Red Rising Saga, #4)", "Iron Gold")]
    [TestCase("Emma (Annotated)", "Emma (Annotated)")]
    public void Cleans_titles_from_readarr(string title, string expected) => Assert.That(Books.ReadarrService.Title(title), Is.EqualTo(expected));

    private sealed class Fake : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Hosts { get; } = [];

        public HttpClient CreateClient(string name) => new(this);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Hosts.Add(request.RequestUri!.Host);
            var json = request.RequestUri.AbsolutePath switch
            {
                "/1.0/catalog/products" => $$"""{"products":[{{Book}},{"asin":"B0PODCAST1","title":"A podcast","content_type":"Podcast"}]}""",
                "/1.0/catalog/products/B00I2VWW5U" => $$"""{"product":{{Book}}}""",
                _ => """{"product":{"asin":"B000000000"}}""",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
