using System.Net;
using System.Security.Cryptography;
using System.Text;
using Pagearr.Core.Download.Clients;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Download;

public class DownloadClientTests
{
    private static readonly byte[] InfoBytes = Encoding.ASCII.GetBytes("d6:lengthi5e4:name3:abc12:piece lengthi16e6:pieces0:e");

    private static byte[] Torrent() =>
        [.. Encoding.ASCII.GetBytes("d8:announce3:foo4:info"), .. InfoBytes, .. "e"u8.ToArray()];

    private static ReleaseInfo Release(string url, DownloadProtocol p = DownloadProtocol.Torrent) =>
        new() { Guid = "g", Title = "My/Book", DownloadUrl = url, Protocol = p };

    [Test]
    public void InfoHashIsSha1OfRawInfoBytes()
    {
        var expected = Convert.ToHexStringLower(SHA1.HashData(InfoBytes));
        Assert.That(TorrentInfo.InfoHash(Torrent()), Is.EqualTo(expected));
    }

    [Test]
    public void MagnetHashHexAndBase32()
    {
        const string hex = "0123456789abcdef0123456789abcdef01234567";
        Assert.That(TorrentInfo.MagnetHash($"magnet:?xt=urn:btih:{hex.ToUpperInvariant()}&dn=x"), Is.EqualTo(hex));
        // base32 of 20 zero bytes is 32 'A'; of 0xFF*20 is 32 '7'.
        Assert.That(TorrentInfo.MagnetHash("magnet:?xt=urn:btih:" + new string('A', 32)), Is.EqualTo(new string('0', 40)));
        Assert.That(TorrentInfo.MagnetHash("magnet:?xt=urn:btih:" + new string('7', 32)), Is.EqualTo(new string('f', 40)));
    }

    [Test]
    public async Task QBittorrentLogsInAndAddsWithCategory()
    {
        var handler = new FakeHandler(r =>
        {
            if (r.Path == "/api/v2/auth/login")
            {
                var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
                res.Headers.Add("Set-Cookie", "SID=abc123; HttpOnly; path=/");
                return res;
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
        });
        var client = new QBittorrent(new Factory(handler));
        var settings = new QBittorrentSettings { Username = "u", Password = "p" };

        var id = await client.AddAsync(settings, Release("x"), Torrent(), CancellationToken.None);

        Assert.That(id, Is.EqualTo(Convert.ToHexStringLower(SHA1.HashData(InfoBytes))));
        var add = handler.Requests.Single(r => r.Path == "/api/v2/torrents/add");
        Assert.That(add.Cookie, Is.EqualTo("SID=abc123"));
        Assert.That(add.Body, Does.Contain("name=category").And.Contain("pagearr").And.Contain("release.torrent"));
    }

    [Test]
    public async Task QBittorrent52LoginAnswersNoContentAndRenamesTheCookie()
    {
        var handler = new FakeHandler(r =>
        {
            if (r.Path != "/api/v2/auth/login")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
            }

            if (r.Body.Contains("wrong", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("Unauthorized") };
            }

            var res = new HttpResponseMessage(HttpStatusCode.NoContent);
            res.Headers.Add("Set-Cookie", "QBT_SID_8080=abc123; HttpOnly; path=/");
            return res;
        });
        var client = new QBittorrent(new Factory(handler));

        await client.AddAsync(new QBittorrentSettings { Host = "qbit52", Username = "u", Password = "p" }, Release("x"), Torrent(), CancellationToken.None);

        Assert.That(handler.Requests.Single(r => r.Path == "/api/v2/torrents/add").Cookie, Is.EqualTo("QBT_SID_8080=abc123"));
        Assert.That(
            async () => await client.AddAsync(new QBittorrentSettings { Host = "qbit52", Username = "u", Password = "wrong" }, Release("x"), Torrent(), CancellationToken.None),
            Throws.InvalidOperationException.With.Message.EqualTo("Wrong username or password."));
    }

    [Test]
    public async Task QBittorrentWithoutCredentialsSkipsLogin()
    {
        var handler = new FakeHandler(r => r.Path == "/api/v2/auth/login"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Fails.") }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") });

        await new QBittorrent(new Factory(handler)).AddAsync(new QBittorrentSettings { Host = "anon-qbit" }, Release("x"), Torrent(), CancellationToken.None);

        Assert.That(handler.Requests.Any(r => r.Path == "/api/v2/auth/login"), Is.False);
        Assert.That(handler.Requests.Any(r => r.Path == "/api/v2/torrents/add"), Is.True);
    }

    [TestCase("pagearr", HttpStatusCode.Conflict, null)]
    [TestCase("done", HttpStatusCode.Conflict, null)]
    [TestCase("done", HttpStatusCode.OK, null)]
    [TestCase("movies", HttpStatusCode.Conflict, "'movies'")]
    [TestCase("", HttpStatusCode.Conflict, "without a category")]
    public async Task QBittorrentReusesItsOwnTorrentButNotOthers(string category, HttpStatusCode answer, string? error)
    {
        var handler = new FakeHandler(r => r.Path switch
        {
            "/api/v2/torrents/add" => new HttpResponseMessage(answer) { Content = new StringContent("Fails.") },
            "/api/v2/torrents/info" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"[{{\"category\":\"{category}\"}}]") },
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") },
        });
        var add = () => new QBittorrent(new Factory(handler)).AddAsync(new QBittorrentSettings { PostImportCategory = "done" }, Release("x"), Torrent(), CancellationToken.None);

        if (error is not null)
        {
            Assert.That(async () => await add(), Throws.TypeOf<DuplicateDownloadException>().With.Message.Contain(error));
            return;
        }

        Assert.That(await add(), Has.Length.EqualTo(40));
        Assert.That(handler.Requests.Any(r => r.Path == "/api/v2/torrents/setCategory"), Is.EqualTo(category == "done"));
    }

    [Test]
    public async Task QBittorrentAddsMagnetAsUrl()
    {
        var hash = new string('a', 40);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") });

        var id = await new QBittorrent(new Factory(handler)).AddAsync(new QBittorrentSettings(), Release($"magnet:?xt=urn:btih:{hash}&dn=x"), null, CancellationToken.None);

        Assert.That(id, Is.EqualTo(hash));
        Assert.That(handler.Requests.Single(r => r.Path == "/api/v2/torrents/add").Body, Does.Contain("urls=magnet%3A%3Fxt%3Durn%3Abtih%3A" + hash));
    }

    [Test]
    public async Task QBittorrentAddPassesOptionsAndPrioritises()
    {
        var handler = new FakeHandler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") });
        var settings = new QBittorrentSettings { SequentialOrder = true, Priority = 1, InitialState = 1, ContentLayout = 2 };
        var release = Release("x") with { SeedRatio = 2, SeedTimeMinutes = 90 };

        await new QBittorrent(new Factory(handler)).AddAsync(settings, release, Torrent(), CancellationToken.None);

        var add = handler.Requests.Single(r => r.Path == "/api/v2/torrents/add");
        Assert.That(add.Body, Does.Contain("sequentialDownload").And.Contain("ratioLimit").And.Contain("seedingTimeLimit").And.Contain("Subfolder"));
        Assert.That(handler.Requests.Any(r => r.Path == "/api/v2/torrents/topPrio"), Is.True);
        Assert.That(handler.Requests.Single(r => r.Path == "/api/v2/torrents/setForceStart").Body, Does.Contain("value=true"));
    }

    [Test]
    public async Task QBittorrentMarkImportedSetsPostImportCategory()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") });
        var client = new QBittorrent(new Factory(handler));

        await client.MarkImportedAsync(new QBittorrentSettings(), "aa", CancellationToken.None);
        Assert.That(handler.Requests.Any(r => r.Path == "/api/v2/torrents/setCategory"), Is.False);

        await client.MarkImportedAsync(new QBittorrentSettings { PostImportCategory = "done" }, "aa", CancellationToken.None);
        var set = handler.Requests.Single(r => r.Path == "/api/v2/torrents/setCategory");
        Assert.That(set.Body, Does.Contain("hashes=aa").And.Contain("category=done"));
    }

    [Test]
    public async Task QBittorrentCanBeRemovedWhenSeedingStopped()
    {
        const string json = """
            [{"hash":"aa","name":"a","category":"pagearr","size":10,"amount_left":0,"state":"pausedUP"},
             {"hash":"bb","name":"b","category":"pagearr","size":10,"amount_left":0,"state":"stalledUP"},
             {"hash":"cc","name":"c","category":"done","size":10,"amount_left":0,"state":"stoppedUP"}]
            """;
        var handler = new FakeHandler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(r.Path == "/api/v2/auth/login" ? "Ok." : json) });
        var items = await new QBittorrent(new Factory(handler)).GetItemsAsync(new QBittorrentSettings { PostImportCategory = "done" }, CancellationToken.None);

        // Both categories are queried (json is returned for each, so ids repeat); the post-import category is never removable.
        Assert.That(items.Where(i => i.Category == "pagearr").Select(i => i.CanBeRemoved).Distinct(), Is.EquivalentTo(new[] { true, false }));
        Assert.That(items.Where(i => i.Category == "done").All(i => !i.CanBeRemoved), Is.True);
        Assert.That(handler.Requests.Count(r => r.Path == "/api/v2/torrents/info"), Is.EqualTo(2));
    }

    [TestCase("0:12:34", 754)]
    [TestCase("26:00:00", 93600)]
    [TestCase("1:02:00:00", 93600)]
    [TestCase("0:00:00", null)]
    [TestCase("unknown", null)]
    public void SabnzbdParsesTimeLeft(string value, int? seconds) =>
        Assert.That(Sabnzbd.TimeLeft(value)?.TotalSeconds, Is.EqualTo(seconds is null ? null : (double?)seconds));

    [Test]
    public async Task SabnzbdSendsPriorityAndCredentials()
    {
        var handler = new FakeHandler(_ => Json("""{"status":true,"nzo_ids":["x"]}"""));
        var settings = new SabnzbdSettings { ApiKey = "k", Priority = 1, Username = "u", Password = "p w" };

        await new Sabnzbd(new Factory(handler)).AddAsync(settings, Release("x", DownloadProtocol.Usenet), [1], CancellationToken.None);

        Assert.That(handler.Requests.Single().Query, Does.Contain("&priority=1").And.Contain("ma_username=u").And.Contain("ma_password=p%20w"));
    }

    [Test]
    public void QBittorrentWrongPassword()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Fails.") });
        var client = new QBittorrent(new Factory(handler));
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetItemsAsync(new QBittorrentSettings { Host = "wrong-pw", Username = "u", Password = "bad" }, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Wrong username or password."));
    }

    [Test]
    public async Task QBittorrentMapsStates()
    {
        const string json = """
            [{"hash":"AA","name":"a","category":"pagearr","size":10,"amount_left":4,"state":"downloading","content_path":"/d/a"},
             {"hash":"bb","name":"b","category":"pagearr","size":10,"amount_left":0,"state":"stalledUP","content_path":"/d/b"},
             {"hash":"cc","name":"c","category":"pagearr","size":10,"amount_left":10,"state":"missingFiles","save_path":"/s"},
             {"hash":"dd","name":"d","category":"pagearr","size":10,"amount_left":10,"state":"metaDL"},
             {"hash":"ee","name":"e","category":"pagearr","size":10,"amount_left":10,"state":"pausedDL"}]
            """;
        var handler = new FakeHandler(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(r.Path == "/api/v2/auth/login" ? "Ok." : json),
        });
        var items = await new QBittorrent(new Factory(handler)).GetItemsAsync(new QBittorrentSettings(), CancellationToken.None);

        Assert.That(items.Select(i => i.Status), Is.EqualTo(new[]
        {
            DownloadItemStatus.Downloading, DownloadItemStatus.Completed, DownloadItemStatus.Warning, DownloadItemStatus.Queued, DownloadItemStatus.Paused,
        }));
        Assert.That(items[0].DownloadId, Is.EqualTo("aa"));
        Assert.That(items[0].RemainingSize, Is.EqualTo(4));
        Assert.That(items[2].Message, Is.EqualTo("qBittorrent reports: missingFiles"));
        Assert.That(items[2].OutputPath, Is.EqualTo("/s"));
    }

    [Test]
    public async Task SabnzbdAddFileReturnsNzoId()
    {
        var handler = new FakeHandler(_ => Json("""{"status":true,"nzo_ids":["SABnzbd_nzo_x"]}"""));
        var settings = new SabnzbdSettings { ApiKey = "k" };

        var id = await new Sabnzbd(new Factory(handler)).AddAsync(settings, Release("x", DownloadProtocol.Usenet), [1, 2, 3], CancellationToken.None);

        Assert.That(id, Is.EqualTo("SABnzbd_nzo_x"));
        var req = handler.Requests.Single();
        Assert.That(req.Query, Does.Contain("mode=addfile").And.Contain("cat=pagearr").And.Contain("apikey=k"));
        Assert.That(req.Body, Does.Contain("My_Book.nzb"));
    }

    [Test]
    public void SabnzbdAddWithoutFileThrows() =>
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Sabnzbd(new Factory(new FakeHandler(_ => Json("{}")))).AddAsync(new SabnzbdSettings(), Release("x"), null, CancellationToken.None));

    [Test]
    public async Task SabnzbdQueueAndHistoryFilteredByCategory()
    {
        const string queue = """
            {"queue":{"slots":[
                {"nzo_id":"q1","filename":"One","cat":"Pagearr","mb":"2.00","mbleft":"1.00","status":"Downloading"},
                {"nzo_id":"q2","filename":"Two","cat":"movies","mb":"2.00","mbleft":"1.00","status":"Downloading"},
                {"nzo_id":"q3","filename":"Three","cat":"pagearr","mb":"1","mbleft":"1","status":"Paused"}]}}
            """;
        const string history = """
            {"history":{"slots":[
                {"nzo_id":"h1","name":"Done","category":"pagearr","bytes":100,"status":"Completed","storage":"/c/done"},
                {"nzo_id":"h2","name":"Bad","category":"pagearr","bytes":100,"status":"Failed","fail_message":"boom"},
                {"nzo_id":"h3","name":"Busy","category":"pagearr","bytes":100,"status":"Extracting"},
                {"nzo_id":"h4","name":"Other","category":"tv","bytes":100,"status":"Completed"}]}}
            """;
        var handler = new FakeHandler(r => Json(r.Query.Contains("mode=queue") ? queue : history));
        var items = await new Sabnzbd(new Factory(handler)).GetItemsAsync(new SabnzbdSettings { ApiKey = "k" }, CancellationToken.None);

        Assert.That(items.Select(i => i.DownloadId), Is.EqualTo(new[] { "q1", "q3", "h1", "h2", "h3" }));
        Assert.That(items[0].TotalSize, Is.EqualTo(2 * 1024 * 1024));
        Assert.That(items[0].RemainingSize, Is.EqualTo(1024 * 1024));
        Assert.That(items[1].Status, Is.EqualTo(DownloadItemStatus.Paused));
        Assert.That(items[2], Has.Property("Status").EqualTo(DownloadItemStatus.Completed).And.Property("OutputPath").EqualTo("/c/done"));
        Assert.That(items[3], Has.Property("Status").EqualTo(DownloadItemStatus.Failed).And.Property("Message").EqualTo("boom"));
        Assert.That(items[4].Status, Is.EqualTo(DownloadItemStatus.Downloading));
    }

    [Test]
    public async Task SabnzbdWrongApiKeyMessage()
    {
        var handler = new FakeHandler(r => r.Query.Contains("mode=version")
            ? Json("""{"version":"4.0"}""")
            : Json("""{"status":false,"error":"API Key Incorrect"}"""));
        var msg = await new Sabnzbd(new Factory(handler)).TestAsync(new SabnzbdSettings { ApiKey = "bad" }, CancellationToken.None);
        Assert.That(msg, Is.EqualTo("SABnzbd rejected the API key."));
    }

    [Test]
    public async Task QBittorrentUsesAudiobookCategoryForAudiobooks()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") });
        var client = new QBittorrent(new Factory(handler));
        var settings = new QBittorrentSettings { Category = "ebooks", AudiobookCategory = "audiobooks" };

        await client.AddAsync(settings, Release("x") with { MediaType = Pagearr.Common.MediaType.Audiobook }, Torrent(), CancellationToken.None);
        await client.AddAsync(settings, Release("x") with { MediaType = Pagearr.Common.MediaType.Book }, Torrent(), CancellationToken.None);

        var adds = handler.Requests.Where(r => r.Path == "/api/v2/torrents/add").ToList();
        Assert.That(adds[0].Body, Does.Contain("audiobooks"));
        Assert.That(adds[1].Body, Does.Contain("ebooks").And.Not.Contain("audiobooks"));
    }

    [Test]
    public async Task QBittorrentGetItemsQueriesBothCategories()
    {
        var handler = new FakeHandler(r => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(r.Path == "/api/v2/torrents/info" ? "[]" : "Ok.") });
        await new QBittorrent(new Factory(handler)).GetItemsAsync(new QBittorrentSettings { Category = "ebooks", AudiobookCategory = "audiobooks" }, CancellationToken.None);

        var queries = handler.Requests.Where(r => r.Path == "/api/v2/torrents/info").Select(r => r.Query).ToList();
        Assert.That(queries, Has.Count.EqualTo(2));
        Assert.That(queries[0], Does.Contain("category=ebooks"));
        Assert.That(queries[1], Does.Contain("category=audiobooks"));
    }

    [Test]
    public async Task SabnzbdUsesAudiobookCategoryAndTracksBoth()
    {
        const string queue = """{"queue":{"slots":[{"nzo_id":"q1","filename":"A","cat":"ebooks","mb":"1","mbleft":"1","status":"Downloading"},{"nzo_id":"q2","filename":"B","cat":"audiobooks","mb":"1","mbleft":"1","status":"Downloading"},{"nzo_id":"q3","filename":"C","cat":"tv","mb":"1","mbleft":"1","status":"Downloading"}]}}""";
        var handler = new FakeHandler(r => Json(r.Query.Contains("mode=queue") ? queue : r.Query.Contains("mode=history") ? """{"history":{"slots":[]}}""" : """{"status":true,"nzo_ids":["x"]}"""));
        var client = new Sabnzbd(new Factory(handler));
        var settings = new SabnzbdSettings { ApiKey = "k", Category = "ebooks", AudiobookCategory = "audiobooks" };

        await client.AddAsync(settings, Release("x", DownloadProtocol.Usenet) with { MediaType = Pagearr.Common.MediaType.Audiobook }, [1], CancellationToken.None);
        await client.AddAsync(settings, Release("x", DownloadProtocol.Usenet) with { MediaType = Pagearr.Common.MediaType.Book }, [1], CancellationToken.None);
        var items = await client.GetItemsAsync(settings, CancellationToken.None);

        var adds = handler.Requests.Where(r => r.Query.Contains("mode=addfile")).ToList();
        Assert.That(adds[0].Query, Does.Contain("cat=audiobooks"));
        Assert.That(adds[1].Query, Does.Contain("cat=ebooks"));
        Assert.That(items.Select(i => i.DownloadId), Is.EqualTo(new[] { "q1", "q2" }));
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record Seen(string Path, string Query, string Body, string? Cookie);

    private sealed class FakeHandler(Func<Seen, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var cookie = request.Headers.TryGetValues("Cookie", out var c) ? string.Join(';', c) : null;
            var seen = new Seen(request.RequestUri!.AbsolutePath, request.RequestUri.Query, body, cookie);
            Requests.Add(seen);
            return respond(seen);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
