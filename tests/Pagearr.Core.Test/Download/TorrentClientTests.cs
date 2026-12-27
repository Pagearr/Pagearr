using System.Net;
using System.Security.Cryptography;
using System.Text;
using Pagearr.Core.Download.Clients;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Download;

public class TorrentClientTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private const string Magnet = "magnet:?xt=urn:btih:" + Hash;

    private static ReleaseInfo Release() =>
        new() { Guid = "g", Title = "t", DownloadUrl = Magnet, Protocol = DownloadProtocol.Torrent, SeedRatio = 1.5 };

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Test]
    public async Task TransmissionRetriesWithSessionIdAndAddsWithLabel()
    {
        var handler = new FakeHandler(r =>
        {
            if (r.SessionId is null)
            {
                var conflict = new HttpResponseMessage(HttpStatusCode.Conflict);
                conflict.Headers.Add("X-Transmission-Session-Id", "sid1");
                return conflict;
            }

            if (r.Body.Contains("session-get"))
            {
                return Json("""{"result":"success","arguments":{"download-dir":"/downloads"}}""");
            }

            if (r.Body.Contains("torrent-add"))
            {
                return Json("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"hashString\":\"" + Hash.ToUpperInvariant() + "\"}}}");
            }

            return Json("""{"result":"success","arguments":{}}""");
        });
        var id = await new Transmission(new Factory(handler)).AddAsync(
            new TransmissionSettings { Priority = "1" }, Release(), null, CancellationToken.None);

        Assert.That(id, Is.EqualTo(Hash));
        Assert.That(handler.Requests[0].Path, Is.EqualTo("/transmission/rpc"));
        var add = handler.Requests.Single(r => r.Body.Contains("torrent-add"));
        Assert.That(add.SessionId, Is.EqualTo("sid1"));
        Assert.That(add.Body, Does.Contain("\"labels\":[\"pagearr\"]").And.Contain("/downloads/pagearr").And.Contain("\"filename\""));
        Assert.That(handler.Requests.Any(r => r.Body.Contains("queue-move-top")), Is.True);
        Assert.That(handler.Requests.Any(r => r.Body.Contains("seedRatioLimit")), Is.True);
    }

    [Test]
    public async Task TransmissionMapsStatusAndFiltersByLabel()
    {
        const string json = """
            {"result":"success","arguments":{"torrents":[
             {"hashString":"AA","name":"a","downloadDir":"/d","totalSize":10,"leftUntilDone":5,"status":4,"error":0,"labels":["pagearr"],"isFinished":false,"percentDone":0.5},
             {"hashString":"bb","name":"b","downloadDir":"/d/pagearr","totalSize":10,"leftUntilDone":0,"status":6,"error":0,"labels":[],"isFinished":false,"percentDone":1},
             {"hashString":"cc","name":"c","downloadDir":"/d","totalSize":10,"leftUntilDone":0,"status":0,"error":0,"labels":["pagearr"],"isFinished":true,"percentDone":1},
             {"hashString":"dd","name":"d","downloadDir":"/d","totalSize":10,"leftUntilDone":10,"status":0,"error":3,"errorString":"No space","labels":["pagearr"],"isFinished":false,"percentDone":0},
             {"hashString":"ee","name":"e","downloadDir":"/d","totalSize":10,"leftUntilDone":10,"status":3,"error":1,"errorString":"tracker","labels":["pagearr"],"isFinished":false,"percentDone":0},
             {"hashString":"ff","name":"f","downloadDir":"/other","totalSize":10,"leftUntilDone":10,"status":4,"error":0,"labels":["tv"],"isFinished":false,"percentDone":0}]}}
            """;
        var handler = new FakeHandler(_ => Json(json));
        var items = await new Transmission(new Factory(handler)).GetItemsAsync(new TransmissionSettings(), CancellationToken.None);

        Assert.That(items.Select(i => i.DownloadId), Is.EqualTo(new[] { "aa", "bb", "cc", "dd", "ee" }));
        Assert.That(items.Select(i => i.Status), Is.EqualTo(new[]
        {
            DownloadItemStatus.Downloading, DownloadItemStatus.Completed, DownloadItemStatus.Completed, DownloadItemStatus.Warning, DownloadItemStatus.Warning,
        }));
        Assert.That(items[0].RemainingSize, Is.EqualTo(5));
        Assert.That(items[1].OutputPath, Is.EqualTo("/d/pagearr/b"));
        Assert.That(items.Select(i => i.CanBeRemoved), Is.EqualTo(new[] { false, false, true, false, false }));
        Assert.That(items[3].Message, Is.EqualTo("No space"));
    }

    private static HttpResponseMessage Rows(params string[][] rows) => new(HttpStatusCode.OK)
    {
        Content = new StringContent("<?xml version=\"1.0\"?><methodResponse><params><param><value><array><data>"
            + string.Concat(rows.Select(r => "<value><array><data>" + string.Concat(r.Select(v => $"<value><string>{v}</string></value>")) + "</data></array></value>"))
            + "</data></array></value></param></params></methodResponse>"),
    };

    [Test]
    public async Task RTorrentAddsWithLabelAndSeedGoal()
    {
        var added = false;
        var handler = new FakeHandler(r =>
        {
            added |= r.Body.Contains("load.start");
            return added ? Rows([Hash.ToUpperInvariant(), "pagearr"]) : Rows();
        });
        Assert.That(await new RTorrent(new Factory(handler)).AddAsync(new RTorrentSettings(), Release(), null, default), Is.EqualTo(Hash));
        var add = handler.Requests.Single(r => r.Body.Contains("load.start"));
        Assert.That(add.Path, Is.EqualTo("/RPC2"));
        Assert.That(add.Body, Does.Contain("d.custom1.set=\"pagearr\"").And.Contain("d.custom.set=pagearr_ratio,1.5"));
        Assert.ThrowsAsync<DuplicateDownloadException>(() => new RTorrent(new Factory(new FakeHandler(_ => Rows([Hash, "radarr"])))).AddAsync(new RTorrentSettings(), Release(), null, default));
    }

    [Test]
    public async Task RTorrentOnlyShowsItsOwnAndKnowsWhenSeedingIsDone()
    {
        string[] Row(string hash, string label, string left, string ratio, string active, string complete, string goal) =>
            [hash, "n", "/d/n", label, "10", left, "5", ratio, active, complete, "0", "0", goal, ""];
        var handler = new FakeHandler(_ => Rows(
            Row("AA", "pagearr", "5", "0", "1", "0", ""), Row("BB", "pagearr", "0", "1000", "1", "1", "1.5"), Row("CC", "pagearr", "0", "1600", "1", "1", "1.5"),
            Row("DD", "pagearr", "5", "0", "0", "0", ""), Row("EE", "tv", "5", "0", "1", "0", "")));
        var items = await new RTorrent(new Factory(handler)).GetItemsAsync(new RTorrentSettings(), default);
        Assert.That(items.Select(i => (i.DownloadId, i.Status, i.CanBeRemoved)), Is.EqualTo(new[]
        {
            ("aa", DownloadItemStatus.Downloading, false), ("bb", DownloadItemStatus.Completed, false), ("cc", DownloadItemStatus.Completed, true), ("dd", DownloadItemStatus.Paused, false),
        }));
        Assert.That(items[0].Eta, Is.EqualTo(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task Aria2UsesItsOwnFolder()
    {
        var handler = new FakeHandler(r => Json(
            r.Body.Contains("getGlobalOption") ? """{"result":{"dir":"/downloads"}}"""
            : r.Body.Contains("tellActive") ? """
              {"result":[
               {"gid":"1","status":"active","totalLength":"10","completedLength":"10","downloadSpeed":"0","infoHash":"AA","dir":"/downloads/pagearr","bittorrent":{"info":{"name":"book"}},"files":[{"path":"/downloads/pagearr/book"}]},
               {"gid":"2","status":"active","totalLength":"0","completedLength":"0","downloadSpeed":"0","infoHash":"BB","dir":"/downloads/pagearr","bittorrent":{},"files":[{"path":"[METADATA]x"}]},
               {"gid":"3","status":"active","totalLength":"10","completedLength":"1","downloadSpeed":"3","infoHash":"CC","dir":"/downloads/films","bittorrent":{"info":{"name":"film"}},"files":[]}]}
              """
            : """{"result":[]}"""));
        var client = new Aria2(new Factory(handler));
        var settings = new Aria2Settings { Secret = "s" };
        Assert.That(await client.AddAsync(settings, Release(), null, default), Is.EqualTo(Hash));
        var add = handler.Requests.Single(r => r.Body.Contains("addUri"));
        Assert.That(add.Path, Is.EqualTo("/jsonrpc"));
        Assert.That(add.Body, Does.Contain("token:s").And.Contain("\"dir\":\"/downloads/pagearr\"").And.Contain("\"seed-ratio\":\"1.5\""));

        var items = await client.GetItemsAsync(settings, default);
        Assert.That(items.Select(i => (i.DownloadId, i.Status, i.OutputPath)), Is.EqualTo(new[]
        {
            ("aa", DownloadItemStatus.Completed, "/downloads/pagearr/book"), ("bb", DownloadItemStatus.Queued, (string?)null),
        }));
        await client.RemoveAsync(settings, "cc", true, default);
        Assert.That(handler.Requests.Any(r => r.Body.Contains("emove")), Is.False, "not one of Pagearr's");
    }

    [Test]
    public void TransmissionWrongPassword()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Transmission(new Factory(handler)).GetItemsAsync(new TransmissionSettings(), CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Wrong username or password."));
    }

    [Test]
    public async Task DelugeLogsInAddsMagnetAndSetsLabel()
    {
        var handler = new FakeHandler(r =>
        {
            if (r.Body.Contains("auth.login"))
            {
                var res = Json("""{"result":true,"error":null,"id":1}""");
                res.Headers.Add("Set-Cookie", "_session_id=abc; Path=/");
                return res;
            }

            if (r.Body.Contains("web.connected"))
            {
                return Json("""{"result":true,"error":null,"id":2}""");
            }

            if (r.Body.Contains("core.add_torrent_magnet"))
            {
                return Json($$"""{"result":"{{Hash}}","error":null,"id":3}""");
            }

            return Json("""{"result":null,"error":null,"id":4}""");
        });
        var id = await new Deluge(new Factory(handler)).AddAsync(new DelugeSettings(), Release(), null, CancellationToken.None);

        Assert.That(id, Is.EqualTo(Hash));
        var add = handler.Requests.Single(r => r.Body.Contains("core.add_torrent_magnet"));
        Assert.That(add.Cookie, Is.EqualTo("_session_id=abc"));
        Assert.That(add.Path, Is.EqualTo("/json"));
        var label = handler.Requests.Single(r => r.Body.Contains("label.set_torrent"));
        Assert.That(label.Body, Does.Contain(Hash).And.Contain("pagearr"));
        Assert.That(handler.Requests.Any(r => r.Body.Contains("stop_ratio")), Is.True);
    }

    [TestCase("radarr", false)]
    [TestCase("pagearr", true)]
    public async Task ExistingTorrentsAreOnlyUsedFromPagearrsOwnCategories(string label, bool ours)
    {
        var transmission = new Transmission(new Factory(new FakeHandler(r => Json(
            r.Body.Contains("torrent-add") ? "{\"result\":\"success\",\"arguments\":{\"torrent-duplicate\":{\"hashString\":\"" + Hash + "\"}}}"
            : r.Body.Contains("torrent-get") ? "{\"result\":\"success\",\"arguments\":{\"torrents\":[{\"hashString\":\"" + Hash + "\",\"name\":\"n\",\"downloadDir\":\"/d\",\"labels\":[\"" + label + "\"]}]}}"
            : """{"result":"success","arguments":{}}"""))));
        FakeHandler? handler = null;
        var deluge = new Deluge(new Factory(handler = new FakeHandler(r =>
        {
            if (r.Body.Contains("auth.login"))
            {
                var res = Json("""{"result":true,"error":null,"id":1}""");
                res.Headers.Add("Set-Cookie", "_session_id=abc; Path=/");
                return res;
            }

            return Json(r.Body.Contains("web.connected") ? """{"result":true,"error":null,"id":2}"""
                : r.Body.Contains("core.add_torrent_magnet") ? """{"result":null,"error":{"message":"Torrent already in session","code":2},"id":3}"""
                : r.Body.Contains("get_torrents_status") ? "{\"result\":{\"" + Hash + "\":{\"label\":\"" + label + "\"}},\"error\":null,\"id\":4}"
                : """{"result":null,"error":null,"id":5}""");
        })));

        if (ours)
        {
            Assert.That(await transmission.AddAsync(new TransmissionSettings(), Release(), null, default), Is.EqualTo(Hash));
            Assert.That(await deluge.AddAsync(new DelugeSettings(), Release(), null, default), Is.EqualTo(Hash));
            return;
        }

        Assert.ThrowsAsync<DuplicateDownloadException>(() => transmission.AddAsync(new TransmissionSettings(), Release(), null, default));
        Assert.ThrowsAsync<DuplicateDownloadException>(() => deluge.AddAsync(new DelugeSettings(), Release(), null, default));
        Assert.That(handler!.Requests.Any(r => r.Body.Contains("label.set_torrent")), Is.False);
    }

    [Test]
    public async Task DelugeMapsUpdateUi()
    {
        const string json = """
            {"result":{"torrents":{
             "aa":{"name":"a","hash":"AA","state":"Downloading","total_size":10,"total_done":4,"save_path":"/s","message":"OK","is_finished":false,"label":"pagearr"},
             "bb":{"name":"b","hash":"bb","state":"Seeding","total_size":10,"total_done":10,"save_path":"/s","message":"OK","is_finished":false,"label":"pagearr"},
             "cc":{"name":"c","hash":"cc","state":"Paused","total_size":10,"total_done":10,"save_path":"/s","message":"OK","is_finished":true,"label":"pagearr"},
             "dd":{"name":"d","hash":"dd","state":"Error","total_size":10,"total_done":0,"save_path":"/s","message":"disk full","is_finished":false,"label":"pagearr"},
             "ee":{"name":"e","hash":"ee","state":"Checking","total_size":10,"total_done":0,"save_path":"/s","message":"OK","is_finished":false,"label":"pagearr"}}},
             "error":null,"id":1}
            """;
        var handler = new FakeHandler(r =>
        {
            if (r.Body.Contains("auth.login"))
            {
                var res = Json("""{"result":true,"error":null,"id":1}""");
                res.Headers.Add("Set-Cookie", "_session_id=abc; Path=/");
                return res;
            }

            return r.Body.Contains("web.connected") ? Json("""{"result":true,"error":null,"id":2}""") : Json(json);
        });
        var items = await new Deluge(new Factory(handler)).GetItemsAsync(new DelugeSettings(), CancellationToken.None);

        Assert.That(items.Select(i => i.Status), Is.EqualTo(new[]
        {
            DownloadItemStatus.Downloading, DownloadItemStatus.Completed, DownloadItemStatus.Completed, DownloadItemStatus.Warning, DownloadItemStatus.Queued,
        }));
        Assert.That(items[0].DownloadId, Is.EqualTo("aa"));
        Assert.That(items[0].RemainingSize, Is.EqualTo(6));
        Assert.That(items[0].OutputPath, Is.EqualTo("/s/a"));
        Assert.That(items[3].Message, Is.EqualTo("disk full"));
        Assert.That(items.Select(i => i.CanBeRemoved), Is.EqualTo(new[] { false, false, true, false, false }));
    }

    [Test]
    public void DelugeWrongPassword()
    {
        var handler = new FakeHandler(_ => Json("""{"result":false,"error":null,"id":1}"""));
        var msg = new Deluge(new Factory(handler)).TestAsync(new DelugeSettings(), CancellationToken.None).Result;
        Assert.That(msg, Is.EqualTo("Wrong password."));
    }

    private sealed record Seen(string Path, string Body, string? Cookie, string? SessionId);

    private sealed class FakeHandler(Func<Seen, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var cookie = request.Headers.TryGetValues("Cookie", out var c) ? string.Join(';', c) : null;
            var sid = request.Headers.TryGetValues("X-Transmission-Session-Id", out var s) ? s.First() : null;
            var seen = new Seen(request.RequestUri!.AbsolutePath, body, cookie, sid);
            Requests.Add(seen);
            return respond(seen);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
