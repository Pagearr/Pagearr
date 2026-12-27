using System.Net;
using System.Text;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Indexers;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Indexers;

public class IndexerTests
{
    private const string Indexers = """[{"id":4,"name":"The Pirate Bay","enable":true},{"id":9,"name":"Fast","enable":true},{"id":3,"name":"Off","enable":false}]""";

    private const string TorznabFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rss version="2.0" xmlns:torznab="http://torznab.com/schemas/2015/feed">
          <channel>
            <item>
              <title>Dune (epub)</title>
              <guid>g1</guid>
              <comments>https://t.example/details/1</comments>
              <pubDate>Tue, 10 Jun 2025 04:00:00 +0000</pubDate>
              <size>1234</size>
              <torznab:attr name="category" value="7000"/>
              <torznab:attr name="category" value="7020"/>
              <torznab:attr name="seeders" value="5"/>
              <torznab:attr name="peers" value="8"/>
              <torznab:attr name="magneturl" value="magnet:?xt=urn:btih:abc"/>
            </item>
          </channel>
        </rss>
        """;

    private const string NewznabFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rss version="2.0" xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/">
          <channel>
            <item>
              <title>Dune</title>
              <guid>g2</guid>
              <link>https://n.example/getnzb/2.nzb</link>
              <enclosure url="https://n.example/getnzb/2.nzb" length="999" type="application/x-nzb"/>
              <newznab:attr name="category" value="3030"/>
            </item>
          </channel>
        </rss>
        """;

    private static readonly SearchCriteria Book = new("Frank Herbert Dune", null, null, MediaType.Book);

    [Test]
    public async Task Torrent_rss_takes_the_enclosure_and_only_answers_rss()
    {
        var fake = new Fake(_ => Respond("""<rss version="2.0"><channel><item><title>Dune (epub)</title><link>https://t.example/page/1</link><enclosure url="https://t.example/1.torrent" length="99" type="application/x-bittorrent"/></item></channel></rss>"""));
        var feed = new TorrentRss(fake);
        var settings = new TorrentRssSettings { FeedUrl = "http://t/rss", SeedRatio = 2 };
        var release = (await feed.SearchAsync(settings, new(string.Empty, null, null, MediaType.Book), default)).Single();
        Assert.That((release.DownloadUrl, release.Size, release.SeedRatio, release.Protocol), Is.EqualTo(("https://t.example/1.torrent", 99L, 2d, DownloadProtocol.Torrent)));
        Assert.That(await feed.SearchAsync(settings, new(string.Empty, null, null, MediaType.Audiobook), default), Is.Empty);
        Assert.That(await feed.SearchAsync(settings, Book, default), Is.Empty);
    }

    [Test]
    public async Task MyAnonamouse_builds_a_release_name_and_keeps_the_cookie_on_its_own_site()
    {
        var fake = new Fake(_ => Respond("""{"data":[{"id":7,"title":1984,"author_info":"{\"3\":\"George Orwell\"}","lang_code":"ENG","filetype":"epub","size":"1.5 MiB","added":"2026-01-02 03:04:05","seeders":4,"leechers":1}]}"""));
        var site = new MyAnonamouse(fake);
        var settings = new MyAnonamouseSettings { MamId = "secret", SeedRatio = 1 };
        var r = (await site.SearchAsync(settings, new("George Orwell: 1984", null, null, MediaType.Book), default)).Single();

        Assert.That((r.Title, r.Size, r.Seeders, r.Peers, r.SeedRatio), Is.EqualTo(("1984 by George Orwell [ENG / EPUB]", 1572864L, (int?)4, (int?)5, (double?)1)));
        Assert.That(ReleaseTitle.Matches(r.Title, "1984", "George Orwell"), Is.True);
        Assert.That(r.PublishDate, Is.EqualTo(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
        Assert.That(fake.Requests[0].Headers.GetValues("Cookie"), Is.EqualTo(new[] { "mam_id=secret" }));
        Assert.That(fake.Requests[0].RequestUri!.AbsoluteUri, Does.Contain("George%20Orwell%201984").And.Contain("=14&").And.Not.Contain("=13&"));
        Assert.That(site.DownloadCookie(settings, new Uri(r.DownloadUrl)), Is.EqualTo("mam_id=secret"));
        Assert.That(site.DownloadCookie(settings, new Uri("https://evil.example/1.torrent")), Is.Null);
        Assert.That(site.DownloadCookie(settings, new Uri("http://www.myanonamouse.net/1.torrent")), Is.Null, "not without encryption");
    }

    [Test]
    public async Task MyAnonamouse_tells_no_results_from_a_rejected_session()
    {
        var settings = new MyAnonamouseSettings { MamId = "x" };
        Assert.That(await Test(new MyAnonamouse(new Fake(_ => Respond("""{"error":"Nothing returned, out of 0"}"""))), settings), Is.Null);
        Assert.That(await Test(new MyAnonamouse(new Fake(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))), settings), Does.Contain("session ID"));
        Assert.That(await Test(new MyAnonamouse(new Fake(_ => Respond("<html>"))), settings), Does.Contain("Check the URL"));
    }

    [Test]
    public async Task FileList_signs_in_and_is_not_asked_without_categories()
    {
        var fake = new Fake(_ => Respond("""[{"id":"5","name":"Frank.Herbert.Dune.EPUB-GRP","size":1000,"seeders":2,"leechers":1,"upload_date":"2026-01-02 03:04:05"}]"""));
        var settings = new FileListSettings { Username = "u", Passkey = "p" };
        var r = (await new FileList(fake).SearchAsync(settings, Book, default)).Single();
        Assert.That((r.DownloadUrl, r.InfoUrl, r.Peers), Is.EqualTo(("https://filelist.io/download.php?id=5&passkey=p", "https://filelist.io/details.php?id=5", (int?)3)));
        Assert.That(fake.Requests[0].Headers.Authorization!.Parameter, Is.EqualTo(Convert.ToBase64String("u:p"u8.ToArray())));
        Assert.That(await new FileList(fake).SearchAsync(settings, Book with { MediaType = MediaType.Audiobook }, default), Is.Empty);
        Assert.That(fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Nyaa_reads_its_own_tags_and_only_marked_audiobooks()
    {
        static string Item(string title) => $"<item><title>{title}</title><link>https://nyaa.si/download/{title.Length}.torrent</link><guid>https://nyaa.si/view/1</guid><n:seeders>20</n:seeders><n:leechers>8</n:leechers><n:size>1.5 GiB</n:size></item>";
        var fake = new Fake(_ => Respond($"""<rss xmlns:n="https://nyaa.si/xmlns/nyaa"><channel>{Item("Overlord v01")}{Item("Overlord v01 [Audiobook]")}</channel></rss>"""));
        var books = await new Nyaa(fake).SearchAsync(new NyaaSettings(), Book, default);
        Assert.That(books, Has.Count.EqualTo(2));
        Assert.That((books[0].Size, books[0].Seeders, books[0].Peers, books[0].InfoUrl), Is.EqualTo((1610612736L, (int?)20, (int?)28, "https://nyaa.si/view/1")));
        var audio = await new Nyaa(fake).SearchAsync(new NyaaSettings { AudiobookCategories = "3_0" }, Book with { MediaType = MediaType.Audiobook }, default);
        Assert.That(audio.Select(r => r.Title), Is.EqualTo(new[] { "Overlord v01 [Audiobook]" }));
    }

    [Test]
    public async Task Rss_sites_read_size_and_seeders_from_the_description()
    {
        var fake = new Fake(_ => Respond("""<rss><channel><item><title>Dune epub</title><link>https://t.example/1.torrent</link><description>1.5 MB; Category: Books - Seeders: 9 - Leechers: 2</description></item></channel></rss>"""));
        var r = (await new TorrentLeech(fake).SearchAsync(new TorrentRssSettings { FeedUrl = "https://t.example/rss" }, Book with { Query = "" }, default)).Single();
        Assert.That((r.Size, r.Seeders, r.Peers), Is.EqualTo((1572864L, (int?)9, (int?)11)));
        Assert.That(await Test(new IPTorrents(fake), new TorrentRssSettings { FeedUrl = "https://i/t.rss?u=1" }), Does.Contain(";download"));
        Assert.That(await Test(new IPTorrents(fake), new TorrentRssSettings { FeedUrl = "https://i/t.rss?u=1;download" }), Is.Null);
    }

    [Test]
    public async Task Torznab_parses_seeders_magnet_size_and_categories()
    {
        var fake = new Fake(_ => Respond(TorznabFeed));
        var releases = await new Torznab(fake).SearchAsync(new TorznabSettings { BaseUrl = "http://i:9117/", ApiKey = "k" }, Book, default);

        Assert.That(releases, Has.Count.EqualTo(1));
        var r = releases[0];
        Assert.That(r.Title, Is.EqualTo("Dune (epub)"));
        Assert.That(r.DownloadUrl, Is.EqualTo("magnet:?xt=urn:btih:abc"));
        Assert.That(r.Size, Is.EqualTo(1234));
        Assert.That(r.Seeders, Is.EqualTo(5));
        Assert.That(r.Peers, Is.EqualTo(8));
        Assert.That(r.Categories, Is.EqualTo(new[] { 7000, 7020 }));
        Assert.That(r.Protocol, Is.EqualTo(DownloadProtocol.Torrent));
        Assert.That(r.PublishDate, Is.Not.Null);
        Assert.That(r.InfoUrl, Is.EqualTo("https://t.example/details/1"));
        var url = fake.Requests[0].RequestUri!.AbsoluteUri;
        Assert.That(url, Does.StartWith("http://i:9117/api?t=search&q=Frank%20Herbert%20Dune&cat=7000%2C7020"));
        Assert.That(url, Does.Contain("apikey=k"));
    }

    [Test]
    public async Task Newznab_parses_items_and_uses_audiobook_categories()
    {
        var fake = new Fake(_ => Respond(NewznabFeed));
        var criteria = Book with { MediaType = MediaType.Audiobook };
        var releases = await new Newznab(fake).SearchAsync(new NewznabSettings { BaseUrl = "http://n" }, criteria, default);

        Assert.That(releases[0].DownloadUrl, Is.EqualTo("https://n.example/getnzb/2.nzb"));
        Assert.That(releases[0].Size, Is.EqualTo(999));
        Assert.That(releases[0].Categories, Is.EqualTo(new[] { 3030 }));
        Assert.That(releases[0].Protocol, Is.EqualTo(DownloadProtocol.Usenet));
        Assert.That(fake.Requests[0].RequestUri!.Query, Does.Contain("cat=3030"));
    }

    [Test]
    public void Indexer_error_element_throws()
    {
        var fake = new Fake(_ => Respond("""<error code="100" description="Incorrect user credentials"/>"""));
        var ex = Assert.ThrowsAsync<HttpRequestException>(() =>
            new Newznab(fake).SearchAsync(new NewznabSettings { BaseUrl = "http://n" }, Book, default));
        Assert.That(ex.Message, Is.EqualTo("Indexer error: Incorrect user credentials"));
    }

    [Test]
    public async Task Newznab_test_returns_null_for_caps_and_message_for_error()
    {
        var ok = new Fake(_ => Respond("<caps><server/></caps>"));
        Assert.That(await Test(new Newznab(ok), new NewznabSettings { BaseUrl = "http://n" }), Is.Null);
        Assert.That(ok.Requests[0].RequestUri!.Query, Does.StartWith("?t=caps"));

        var bad = new Fake(_ => Respond("""<error code="100" description="Bad key"/>"""));
        Assert.That(await Test(new Newznab(bad), new NewznabSettings { BaseUrl = "http://n" }), Does.Contain("Bad key"));
    }

    [Test]
    public async Task Rss_leaves_out_the_query_and_indexers_without_rss()
    {
        var newznab = new Fake(_ => Respond(NewznabFeed));
        await new Newznab(newznab).SearchAsync(new NewznabSettings { BaseUrl = "http://i" }, Book with { Query = "" }, default);
        Assert.That(newznab.Requests[0].RequestUri!.Query, Does.StartWith("?t=search&cat=7000"));

        const string indexers = """[{"id":4,"name":"Rss","enable":true,"supportsRss":true,"appProfileId":1},{"id":9,"name":"No feed","enable":true,"supportsRss":false,"appProfileId":1},{"id":12,"name":"Search only","enable":true,"supportsRss":true,"appProfileId":2}]""";
        const string profiles = """[{"id":1,"name":"Standard","enableRss":true},{"id":2,"name":"Search only","enableRss":false}]""";
        var prowlarr = new Fake(r => Respond(r.RequestUri!.AbsolutePath switch
        {
            "/api/v1/indexer" => indexers,
            "/api/v1/appprofile" => profiles,
            _ => "[]",
        }));
        await new Prowlarr(prowlarr).SearchAsync(new ProwlarrSettings { BaseUrl = "http://p", ApiKey = "k" }, Book with { Query = "" }, default);
        Assert.That(prowlarr.Requests.Skip(2).Single().RequestUri!.Query, Does.EndWith("indexerIds=4"));

        prowlarr.Requests.Clear();
        await new Prowlarr(prowlarr).SearchAsync(new ProwlarrSettings { BaseUrl = "http://p", ApiKey = "k" }, Book, default);
        Assert.That(prowlarr.Requests.Skip(1).Select(r => r.RequestUri!.Query.Split("indexerIds=")[1]), Is.EquivalentTo(new[] { "4", "9", "12" }), "a search uses all of them");
    }

    [Test]
    public async Task Prowlarr_parses_json_and_sends_api_key()
    {
        const string json = """
            [
              {"guid":"p1","title":"Dune","size":42,"publishDate":"2025-06-10T04:00:00Z","downloadUrl":null,"magnetUrl":"magnet:?xt=urn:btih:x",
               "infoUrl":"https://i/1","indexer":"MyTracker","protocol":"torrent","seeders":3,"leechers":4,"categories":[{"id":7020}]},
              {"guid":"p2","title":"No link","size":1}
            ]
            """;
        var fake = new Fake(_ => Respond(json));
        var releases = await new Prowlarr(fake).SearchAsync(new ProwlarrSettings { BaseUrl = "http://p:9696", ApiKey = "secret", IndexerIds = "1, 2" }, Book, default);

        var r = releases[0];
        Assert.That(r.DownloadUrl, Is.EqualTo("magnet:?xt=urn:btih:x"));
        Assert.That(r.Indexer, Is.EqualTo("MyTracker"));
        Assert.That(r.Peers, Is.EqualTo(7));
        Assert.That(r.Categories, Is.EqualTo(new[] { 7020 }));
        Assert.That(releases, Has.Count.EqualTo(2), "one search per configured indexer");
        Assert.That(fake.Requests[0].Headers.GetValues("X-Api-Key"), Is.EqualTo(new[] { "secret" }));
        var urls = fake.Requests.Select(r => r.RequestUri!.AbsoluteUri).ToList();
        Assert.That(urls, Has.All.Contain("categories=7000&categories=7020"));
        Assert.That(urls.Count(u => u.EndsWith("indexerIds=1", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(urls.Count(u => u.EndsWith("indexerIds=2", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    [Test]
    public async Task Prowlarr_audiobook_category_and_test_messages()
    {
        var fake = new Fake(r => Respond(r.RequestUri!.AbsolutePath.EndsWith("/indexer", StringComparison.Ordinal) ? Indexers : "[]"));
        var settings = new ProwlarrSettings { BaseUrl = "http://p", ApiKey = "k" };
        await new Prowlarr(fake).SearchAsync(settings, Book with { MediaType = MediaType.Audiobook }, default);
        Assert.That(fake.Requests[1].RequestUri!.Query, Does.Contain("categories=3030").And.Not.Contain("7000"));

        var denied = new Fake(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        Assert.That(await Test(new Prowlarr(denied), settings), Is.EqualTo("Prowlarr rejected the API key."));
        var broken = new Fake(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        Assert.That(await Test(new Prowlarr(broken), settings), Does.Contain("502"));
        Assert.That(await Test(new Prowlarr(new Fake(_ => Respond("{}"))), settings), Is.Null);
    }

    [Test]
    public async Task Prowlarr_searches_enabled_indexers_and_skips_one_that_fails()
    {
        const string hit = """[{"guid":"a","title":"Dune","size":1,"downloadUrl":"http://d/1","indexer":"Fast","protocol":"usenet"}]""";
        var fake = new Fake(r => r.RequestUri!.AbsolutePath.EndsWith("/indexer", StringComparison.Ordinal) ? Respond(Indexers)
            : r.RequestUri.Query.Contains("indexerIds=4", StringComparison.Ordinal) ? throw new TaskCanceledException("timed out")
            : Respond(hit));
        var releases = await new Prowlarr(fake).SearchAsync(new ProwlarrSettings { BaseUrl = "http://p", ApiKey = "k" }, Book, default);

        Assert.That(releases.Select(x => x.Indexer), Is.EqualTo(new[] { "Fast" }));
        Assert.That(fake.Requests.Select(x => x.RequestUri!.Query).Count(q => q.Contains("indexerIds", StringComparison.Ordinal)), Is.EqualTo(2), "the disabled indexer is not searched");

        var allDown = new Fake(r => r.RequestUri!.AbsolutePath.EndsWith("/indexer", StringComparison.Ordinal) ? Respond(Indexers) : new HttpResponseMessage(HttpStatusCode.BadGateway));
        var ex = Assert.ThrowsAsync<HttpRequestException>(() => new Prowlarr(allDown).SearchAsync(new ProwlarrSettings { BaseUrl = "http://p", ApiKey = "k" }, Book, default));
        Assert.That(ex!.Message, Does.Contain("The Pirate Bay").And.Contain("502"));
    }

    [Test]
    public async Task Torznab_applies_seed_settings_and_additional_parameters()
    {
        var fake = new Fake(_ => Respond(TorznabFeed));
        var settings = new TorznabSettings { BaseUrl = "http://i", MinimumSeeders = 3, SeedRatio = 1.5, SeedTime = 60, AdditionalParameters = "maxage=100" };
        var releases = await new Torznab(fake).SearchAsync(settings, Book, default);

        Assert.That(releases[0], Has.Property("MinimumSeeders").EqualTo(3).And.Property("SeedRatio").EqualTo(1.5).And.Property("SeedTimeMinutes").EqualTo(60));
        Assert.That(fake.Requests[0].RequestUri!.Query, Does.Contain("&maxage=100"));
        Assert.That(new Torznab(fake).ProtocolName, Is.EqualTo("torrent"));
        Assert.That(new Newznab(fake).ProtocolName, Is.EqualTo("usenet"));
    }

    [Test]
    public void Newznab_has_presets()
    {
        var presets = new Newznab(new Fake(_ => Respond(""))).Presets.ToList();
        Assert.That(presets.Select(p => p.Name), Does.Contain("NZBgeek"));
        Assert.That(presets.Single(p => p.Name == "NZBgeek").Fields["baseUrl"], Is.EqualTo("https://api.nzbgeek.info"));
        Assert.That(presets.Single(p => p.Name == "Tabula Rasa").Fields["apiPath"], Is.EqualTo("/api/v1/api"));
    }

    private static Task<string?> Test(IProvider p, IProviderSettings s) => p.TestAsync(s, default);

    private static HttpResponseMessage Respond(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) };

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }
}
