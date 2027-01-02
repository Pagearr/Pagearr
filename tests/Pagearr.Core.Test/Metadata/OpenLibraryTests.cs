using System.Net;
using System.Text;
using Pagearr.Common;
using Pagearr.Core.Metadata;
using Pagearr.Core.Providers;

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
        Assert.That(b.ReleaseDate, Is.EqualTo(new DateOnly(1937, 6, 1)));
    }

    [TestCase("1965", "Aug 2, 1965", 8)]
    [TestCase("1965", "January 1, 1965", null)] // stands for "some time in 1965"
    [TestCase("1965", "March 3, 1990", null)] // a later edition
    [TestCase("1965", "1965", null)]
    public async Task Get_takes_the_release_day_from_the_first_edition(string first, string edition, int? month)
    {
        var fake = new Fake
        {
            ["/works/OL1W.json"] = $$"""{"title":"T","first_publish_date":"{{first}}"}""",
            ["/works/OL1W/editions.json"] = $$"""{"entries":[{"publish_date":"{{edition}}"}]}""",
        };
        Assert.That((await new OpenLibrary(fake).GetAsync(Settings, "openlibrary:OL1W", default))!.ReleaseDate?.Month, Is.EqualTo(month));
    }

    [TestCase(7, 9)] // the work's cover is the Spanish edition's
    [TestCase(5, 9)] // no language, but a translated title
    [TestCase(6, 6)] // no language, same title: kept
    [TestCase(9, 9)]
    [TestCase(8, 8)] // already English: kept, even when another English edition comes first
    public async Task Get_prefers_a_cover_in_the_books_language(int workCover, int expected)
    {
        var fake = new Fake
        {
            ["/works/OL1W.json"] = $$"""{"title":"T","covers":[{{workCover}}]}""",
            ["/works/OL1W/editions.json"] = """
                {"entries":[
                 {"languages":[{"key":"/languages/spa"}],"covers":[7]},
                 {"title":"Amanecer","covers":[5]},
                 {"title":"T","covers":[6]},
                 {"languages":[{"key":"/languages/eng"}],"covers":[-1]},
                 {"languages":[{"key":"/languages/eng"}],"covers":[9]},
                 {"languages":[{"key":"/languages/eng"}],"covers":[8]}]}
                """,
        };
        var b = await new OpenLibrary(fake).GetAsync(Settings, "openlibrary:OL1W", default);
        Assert.That(b!.CoverUrl, Does.EndWith($"/{expected}-L.jpg"));
    }

    [Test]
    public async Task Works_leave_out_translations_collections_and_duplicates()
    {
        var year = DateTime.UtcNow.Year;
        var fake = new Fake { ["/search.json"] = $$"""
            {"docs":[
             {"key":"/works/OL1W","title":"The Maze Runner","author_key":["OL9A"],"author_name":["D"],"edition_count":4,"first_publish_year":2014},
             {"key":"/works/OL2W","title":"The Maze Runner","author_key":["OL9A"],"author_name":["D"],"edition_count":21,"first_publish_year":2009},
             {"key":"/works/OL3W","title":"Carl el Mazmorrero","author_key":["OL9A"],"author_name":["D"],"edition_count":1,"first_publish_year":{{year}},"language":["spa"]},
             {"key":"/works/OL4W","title":"One / Two / Three","author_key":["OL9A"],"author_name":["D"],"edition_count":5,"first_publish_year":2022},
             {"key":"/works/OL5W","title":"Brand New","author_key":["OL9A"],"author_name":["D"],"edition_count":1,"first_publish_year":{{year}},"language":["eng"]},
             {"key":"/works/OL6W","title":"Anthology","author_key":["OL8A","OL9A"],"author_name":["E","D"],"edition_count":9,"first_publish_year":2001},
             {"key":"/works/OL7W","title":"Book Seven","author_key":["OL9A"],"author_name":["D"],"edition_count":1,"series_name":["Other","Saga"],"series_position":["1","7"]},
             {"key":"/works/OL8W","title":"Saga Box Set","author_key":["OL8A"],"author_name":["E"],"edition_count":9,"series_name":["Saga"],"series_position":["1-7"]},
             {"key":"/works/OL10W","title":"Side Story","author_key":["OL8A"],"author_name":["E"],"edition_count":9,"series_name":["Saga"],"series_position":[""]}]}
            """ };
        var provider = new OpenLibrary(fake);

        var author = await provider.WorksAsync(Settings, WorkSource.Author, "openlibrary:OL9A", default);
        Assert.That(author!.Select(w => w.ForeignId), Is.EqualTo(new[] { "openlibrary:OL2W", "openlibrary:OL5W", "openlibrary:OL7W" }));
        Assert.That(fake.Urls[^1], Does.Contain("author_key=OL9A"));

        var series = await provider.WorksAsync(Settings, WorkSource.Series, "Saga", default);
        Assert.That(series!.Select(w => (w.Title, w.SeriesPosition)), Is.EqualTo(new[] { ("Book Seven", "7"), ("Side Story", (string?)null) }));
        Assert.That(await provider.WorksAsync(Settings, WorkSource.Series, "Unknown", default), Is.Null, "left to the next provider");
        Assert.That(await provider.WorksAsync(Settings, WorkSource.Author, "other:1", default), Is.Null);
    }

    [Test]
    public async Task Reading_lists_give_their_books()
    {
        var fake = new Fake
        {
            ["/people/me/books/want-to-read.json"] = """{"reading_log_entries":[{"work":{"title":"Dune","key":"/works/OL1W","author_keys":["/authors/OL9A"],"author_names":["Frank Herbert"]}},{"work":null}]}""",
            ["/people/me/lists/OL5L.json"] = """{"seeds":[{"key":"/works/OL2W"},{"key":"/books/OL7M"},{"thing":{"key":"/works/OL2W"},"notes":"n"},{"key":"/authors/OL1A"},"subject:x"]}""",
            ["/search.json"] = """{"docs":[{"key":"/works/OL2W","title":"Emma","author_key":["OL3A"],"author_name":["Jane Austen"]}]}""",
        };
        var provider = new OpenLibrary(fake);
        var shelf = await provider.WorksAsync(Settings, WorkSource.List, "https://openlibrary.org/people/me/books/want-to-read?page=2", default);
        Assert.That(shelf!.Single().ForeignId, Is.EqualTo("openlibrary:OL1W"));
        Assert.That(shelf![0].Authors.Single(), Is.EqualTo(new AuthorMetadata("openlibrary:OL9A", "Frank Herbert")));
        var list = await provider.WorksAsync(Settings, WorkSource.List, "https://openlibrary.org/people/me/lists/OL5L/My_List", default);
        Assert.That(list!.Single().Title, Is.EqualTo("Emma"));
        Assert.That(Uri.UnescapeDataString(fake.Urls[^1]), Does.Contain("q=key:\"/works/OL2W\" OR edition_key:OL7M&"));
        Assert.That(OpenLibrary.ListPath("https://evil.example/people/me/books/want-to-read"), Is.Null);
    }

    [Test]
    public async Task Get_follows_merged_works_and_authors()
    {
        var fake = new Fake
        {
            ["/works/OL1W.json"] = """{"key":"/works/OL1W","type":{"key":"/type/redirect"},"location":"/works/OL2W"}""",
            ["/works/OL2W.json"] = """{"key":"/works/OL2W","type":{"key":"/type/work"},"title":"Dune","authors":[{"author":{"key":"/authors/OL1A"}}]}""",
            ["/authors/OL1A.json"] = """{"key":"/authors/OL1A","type":{"key":"/type/redirect"},"location":"/authors/OL2A"}""",
            ["/authors/OL2A.json"] = """{"key":"/authors/OL2A","name":"Frank Herbert"}""",
            ["/works/OL2W/editions.json"] = """{"entries":[{"isbn_13":["9780441013593"]}]}""",
            ["/works/OL3W.json"] = """{"key":"/works/OL3W","type":{"key":"/type/delete"}}""",
            ["/works/OL4W.json"] = """{"key":"/works/OL4W","type":{"key":"/type/redirect"},"location":"/works/OL4W"}""",
            ["/works/OL5W.json"] = """{"key":"/works/OL5W","type":{"key":"/type/redirect"},"location":"@evil.example/x"}""",
        };
        var provider = new OpenLibrary(fake);
        var book = await provider.GetAsync(Settings, "openlibrary:OL1W", default);
        Assert.That((book!.ForeignId, book.Title, book.Isbns.Single()), Is.EqualTo(("openlibrary:OL2W", "Dune", "9780441013593")));
        Assert.That(book.Authors.Single(), Is.EqualTo(new AuthorMetadata("openlibrary:OL2A", "Frank Herbert")));
        foreach (var id in new[] { "OL3W", "OL4W", "OL5W" })
        {
            Assert.That(await provider.GetAsync(Settings, "openlibrary:" + id, default), Is.Null, id);
        }

        Assert.That(fake.Urls, Has.None.Contains("evil"));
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
