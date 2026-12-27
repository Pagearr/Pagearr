using System.Net;
using Pagearr.Common;
using Pagearr.Core.Metadata;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Metadata;

public class KeyedSourcesTests
{
    private const string Dune = """
        {"id":5,"title":"Dune","subtitle":null,"description":"Sand","release_date":"1965-08-01","release_year":1965,"alternative_titles":["Dune 1"],"image":{"url":"https://a.test/d.jpg"},
         "contributions":[{"author":{"id":9,"name":"Frank Herbert"}}],"featured_book_series":{"series":{"name":"Dune"}},
         "default_ebook_edition":{"isbn_13":"9780441013593","language":{"code3":"eng"}},"default_physical_edition":null}
        """;

    private static string Other(int id, string title, string language) =>
        $$$"""{"id":{{{id}}},"title":"{{{title}}}","contributions":[],"default_ebook_edition":{"isbn_13":null,"language":{"code3":"{{{language}}}"} } }""";

    [Test]
    public async Task Hardcover_searches_and_reads_books()
    {
        var fake = new Fake(body => body.Contains("search(") ? """{"data":{"search":{"ids":[6,5],"error":null}}}""" : $$$"""{"data":{"books":[{{{Dune}}},{{{Other(6, "Dune Messiah", "eng")}}}]}}""");
        var books = await new Hardcover(fake).SearchAsync(new HardcoverSettings { ApiToken = "Bearer abc" }, "dune", MediaType.Book, default);

        Assert.That(books.Select(b => b.ForeignId), Is.EqualTo(new[] { "hardcover:6", "hardcover:5" }), "in the order of the search");
        var dune = books[1];
        Assert.That((dune.Title, dune.Year, dune.Series, dune.Language, dune.ReleaseDate), Is.EqualTo(("Dune", 1965, "Dune", "eng", new DateOnly(1965, 8, 1))));
        Assert.That((dune.Authors.Single().ForeignId, dune.Isbns.Single()), Is.EqualTo(("hardcover:9", "9780441013593")));
        Assert.That(fake.Authorization, Is.EqualTo("Bearer abc"));
    }

    [Test]
    public async Task Hardcover_author_is_without_translations_and_lists_need_the_right_address()
    {
        var works = $$$"""{"data":{"contributions":[{"book":{{{Dune}}}},{"book":{{{Other(7, "Der Wüstenplanet", "ger")}}}},{"book":{{{Other(8, "Dune", "eng")}}}},{"book":{{{Other(6, "Dune Messiah", "eng")}}}}]}}""";
        var books = await new Hardcover(new Fake(_ => works)).WorksAsync(new HardcoverSettings(), WorkSource.Author, "hardcover:9", default);
        Assert.That(books!.Select(b => b.Title), Is.EqualTo(new[] { "Dune", "Dune Messiah" }));
        Assert.That(await new Hardcover(new Fake(_ => works)).WorksAsync(new HardcoverSettings(), WorkSource.Author, "openlibrary:OL1A", default), Is.Null);
        Assert.That(Hardcover.IsList("https://hardcover.app/@someone/lists/to-read"), Is.True);
        Assert.That(Hardcover.IsList("https://evil.test/@someone/lists/to-read"), Is.False);
        Assert.ThrowsAsync<HttpRequestException>(() => new Hardcover(new Fake(_ => """{"errors":[{"message":"field not found"}]}""")).GetAsync(new HardcoverSettings(), "hardcover:5", default));
    }

    [Test]
    public async Task Google_books_reads_one_edition_of_each_book()
    {
        var fake = new Fake(_ => """
            {"items":[
             {"id":"a1","volumeInfo":{"title":"Dune","authors":["Frank Herbert"],"publishedDate":"2005-08-02","description":"<p>Sand</p>","language":"en",
               "industryIdentifiers":[{"type":"ISBN_10","identifier":"0441013597"},{"type":"ISBN_13","identifier":"9780441013593"}],"imageLinks":{"thumbnail":"http://books.google.com/c?id=a1&edge=curl"}}},
             {"id":"a2","volumeInfo":{"title":"Dune","authors":["Frank Herbert"],"publishedDate":"1990"}},
             {"id":"a3","volumeInfo":{"title":"Sult","authors":["Knut Hamsun"],"publishedDate":"1890","language":"no"}}]}
            """);
        var books = await new GoogleBooks(fake).SearchAsync(new GoogleBooksSettings { ApiKey = "k", Language = "en" }, "dune", MediaType.Book, default);

        Assert.That(books.Select(b => b.ForeignId), Is.EqualTo(new[] { "googlebooks:a1", "googlebooks:a3" }));
        Assert.That((books[0].Language, books[0].Isbns[0], books[0].Description, books[0].CoverUrl), Is.EqualTo(("eng", "9780441013593", "Sand", "https://books.google.com/c?id=a1")));
        Assert.That((books[1].Language, books[1].Year, books[1].ReleaseDate), Is.EqualTo(("nor", 1890, (DateOnly?)null)));
        Assert.That(fake.Url, Does.Contain("langRestrict=en").And.EndWith("&key=k"));
    }

    private sealed class Fake(Func<string, string> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public string? Authorization { get; private set; }

        public string? Url { get; private set; }

        public HttpClient CreateClient(string name) => new(this);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            Url = request.RequestUri!.AbsoluteUri;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken))) };
        }
    }
}
