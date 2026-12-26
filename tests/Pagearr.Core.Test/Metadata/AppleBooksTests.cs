using System.Net;
using Pagearr.Common;
using Pagearr.Core.Metadata;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Metadata;

public class AppleBooksTests
{
    private const string Chart = "https://rss.marketingtools.apple.com/api/v2/us/books/top-paid/10/books.json";

    private const string Results = """
        {"results":[
         {"wrapperType":"artist","artistName":"Someone"},
         {"kind":"ebook","trackId":11,"trackName":"Iron Gold: Red Rising, Book 4","artistName":"Pierce Brown & Co Writer","artistId":1,"artistIds":[1,2],
          "releaseDate":"2018-01-16T08:00:00Z","description":"<b>Bold</b><br />Next","artworkUrl100":"https://a.test/x/9780425285923.d.jpg/100x100bb.jpg"},
         {"wrapperType":"audiobook","collectionId":12,"collectionName":"Emma (Unabridged)","artistName":"Jane Austen","artistId":3}]}
        """;

    [Test]
    public async Task Reads_ebooks_and_audiobooks_and_remembers_them()
    {
        var fake = new Fake();
        var apple = new AppleBooks(fake);
        var books = await apple.SearchAsync(new AppleBooksSettings { Country = " US " }, "iron gold", MediaType.Book, default);

        Assert.That(books, Has.Count.EqualTo(2));
        Assert.That((books[0].ForeignId, books[0].Title, books[0].Series, books[0].Year), Is.EqualTo(("apple:us:11", "Iron Gold", "Red Rising", 2018)));
        Assert.That(books[0].Authors.Select(a => a.ForeignId + a.Name), Is.EqualTo(new[] { "apple:1Pierce Brown", "apple:2Co Writer" }));
        Assert.That((books[0].Isbns.Single(), books[0].Description, books[0].ReleaseDate), Is.EqualTo(("9780425285923", "Bold\nNext", new DateOnly(2018, 1, 16))));
        Assert.That(books[0].CoverUrl, Does.EndWith("/600x600bb.jpg"));
        Assert.That((books[1].Title, books[1].Authors.Single().ForeignId, books[1].Year), Is.EqualTo(("Emma", "apple:3", (int?)null)));

        Assert.That(await apple.GetAsync(new AppleBooksSettings(), "apple:us:11", default), Is.SameAs(books[0]));
        Assert.That(await apple.GetAsync(new AppleBooksSettings(), "openlibrary:OL1W", default), Is.Null);
        Assert.That(fake.Urls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Reads_a_chart_in_its_order()
    {
        var books = await new AppleBooks(new Fake()).WorksAsync(new AppleBooksSettings { Country = "no" }, WorkSource.List, Chart, default);
        Assert.That(books!.Select(b => b.ForeignId), Is.EqualTo(new[] { "apple:us:12", "apple:us:11" }));
    }

    [TestCase(Chart, true)]
    [TestCase("https://rss.marketingtools.apple.com/api/v2/no/audio-books/top/25/audio-books.json", true)]
    [TestCase("https://rss.marketingtools.apple.com/api/v2/us/music/most-played/10/albums.json", false)]
    [TestCase("https://evil.test/https://rss.marketingtools.apple.com/api/v2/us/books/top-paid/10/books.json", false)]
    public void Knows_charts(string address, bool expected) => Assert.That(AppleBooks.IsChart(address), Is.EqualTo(expected));

    [TestCase("Big Little Truths: Reese's Book Club", "Big Little Truths", null)]
    [TestCase("The Women: A Novel (Unabridged)", "The Women", null)]
    [TestCase("Red Rising (Red Rising)", "Red Rising", null)]
    [TestCase("Sapiens: A Brief History of Humankind", "Sapiens: A Brief History of Humankind", null)]
    [TestCase("Dungeon Crawler Carl: Dungeon Crawler Carl, Book 1 (Unabridged)", "Dungeon Crawler Carl", "Dungeon Crawler Carl")]
    public void Cleans_titles(string name, string title, string? series) => Assert.That(AppleBooks.Title(name), Is.EqualTo((title, series)));

    private sealed class Fake : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Urls { get; } = [];

        public HttpClient CreateClient(string name) => new(this);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            var json = request.RequestUri.Host == "itunes.apple.com" ? Results : """{"feed":{"results":[{"id":"12"},{"id":"99"},{"id":"11"}]}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
