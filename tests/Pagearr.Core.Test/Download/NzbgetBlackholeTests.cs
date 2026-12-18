using System.Net;
using System.Text;
using Pagearr.Core.Download.Clients;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Download;

public class NzbgetBlackholeTests
{
    private static ReleaseInfo Release(string url = "x", DownloadProtocol p = DownloadProtocol.Torrent) =>
        new() { Guid = "g", Title = "My Book", DownloadUrl = url, Protocol = p };

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pagearr-bh-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public async Task NzbgetAppendReturnsId()
    {
        var handler = new FakeHandler(_ => Json("""{"version":"1.1","result":42}"""));
        var id = await new Nzbget(new Factory(handler)).AddAsync(new NzbgetSettings(), Release(p: DownloadProtocol.Usenet), [1, 2, 3], CancellationToken.None);

        Assert.That(id, Is.EqualTo("42"));
        Assert.That(handler.Bodies.Single(), Does.Contain("\"method\":\"append\"").And.Contain("My Book.nzb").And.Contain("pagearr"));
    }

    [Test]
    public void NzbgetAppendRefused() =>
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Nzbget(new Factory(new FakeHandler(_ => Json("""{"result":-1}""")))).AddAsync(new NzbgetSettings(), Release(), [1], CancellationToken.None));

    [Test]
    public async Task NzbgetMapsQueueAndHistory()
    {
        const string queue = """
            {"result":[
              {"NZBID":1,"NZBName":"One","Category":"Pagearr","FileSizeLo":0,"FileSizeHi":1,"RemainingSizeLo":5,"RemainingSizeHi":0,"Status":"DOWNLOADING"},
              {"NZBID":2,"NZBName":"Two","Category":"movies","FileSizeMB":1,"RemainingSizeMB":1,"Status":"DOWNLOADING"},
              {"NZBID":3,"NZBName":"Three","Category":"pagearr","FileSizeMB":2,"RemainingSizeMB":1,"Status":"PAUSED"}]}
            """;
        const string history = """
            {"result":[
              {"NZBID":4,"Name":"Done","Category":"pagearr","FileSizeLo":100,"FileSizeHi":0,"Status":"SUCCESS/ALL","DestDir":"/d/done"},
              {"NZBID":5,"Name":"Bad","Category":"pagearr","FileSizeLo":100,"FileSizeHi":0,"Status":"FAILURE/PAR"},
              {"NZBID":6,"Name":"Warn","Category":"pagearr","FileSizeLo":100,"FileSizeHi":0,"Status":"WARNING/HEALTH"}]}
            """;
        var handler = new FakeHandler(b => Json(b.Contains("listgroups") ? queue : history));
        var items = await new Nzbget(new Factory(handler)).GetItemsAsync(new NzbgetSettings(), CancellationToken.None);

        Assert.That(items.Select(i => i.DownloadId), Is.EqualTo(new[] { "1", "3", "4", "5", "6" }));
        Assert.That(items[0].TotalSize, Is.EqualTo(1L << 32));
        Assert.That(items[0].RemainingSize, Is.EqualTo(5));
        Assert.That(items[1].Status, Is.EqualTo(DownloadItemStatus.Paused));
        Assert.That(items[1].TotalSize, Is.EqualTo(2 * 1024 * 1024));
        Assert.That(items[2], Has.Property("Status").EqualTo(DownloadItemStatus.Completed).And.Property("OutputPath").EqualTo("/d/done").And.Property("CanBeRemoved").True);
        Assert.That(items[3], Has.Property("Status").EqualTo(DownloadItemStatus.Failed).And.Property("Message").EqualTo("FAILURE/PAR"));
        Assert.That(items[4].Status, Is.EqualTo(DownloadItemStatus.Warning));
    }

    [Test]
    public void NzbgetUnauthorized()
    {
        var client = new Nzbget(new Factory(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))));
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => client.GetItemsAsync(new NzbgetSettings(), CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Wrong username or password."));
    }

    [Test]
    public async Task TorrentBlackholeWritesAndFindsCompleted()
    {
        var torrents = TempDir();
        var watch = TempDir();
        var settings = new TorrentBlackholeSettings { TorrentFolder = torrents, WatchFolder = watch, ReadOnly = false };
        var client = new TorrentBlackhole();

        var id = await client.AddAsync(settings, Release(), [1, 2, 3], CancellationToken.None);

        Assert.That(File.Exists(Path.Combine(torrents, "My Book.torrent")), Is.True);
        var done = Path.Combine(watch, "My Book");
        Directory.CreateDirectory(done);
        File.WriteAllBytes(Path.Combine(done, "a.epub"), new byte[10]);

        var busy = (await client.GetItemsAsync(settings, CancellationToken.None)).Single();
        Assert.That(busy.Status, Is.EqualTo(DownloadItemStatus.Downloading));

        File.SetLastWriteTimeUtc(Path.Combine(done, "a.epub"), DateTime.UtcNow.AddMinutes(-5));
        var item = (await client.GetItemsAsync(settings, CancellationToken.None)).Single();
        Assert.That(item.DownloadId, Is.EqualTo(id));
        Assert.That(item, Has.Property("Status").EqualTo(DownloadItemStatus.Completed).And.Property("TotalSize").EqualTo(10).And.Property("CanBeRemoved").True);

        await client.RemoveAsync(settings, id, true, CancellationToken.None);
        Assert.That(Directory.Exists(done), Is.False);
    }

    [Test]
    public async Task TorrentBlackholeMagnet()
    {
        var torrents = TempDir();
        var settings = new TorrentBlackholeSettings { TorrentFolder = torrents, WatchFolder = torrents };
        var client = new TorrentBlackhole();

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => client.AddAsync(settings, Release("magnet:?xt=urn:btih:abc"), null, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("Magnet links are not supported"));

        settings.SaveMagnetFiles = true;
        await client.AddAsync(settings, Release("magnet:?xt=urn:btih:abc"), null, CancellationToken.None);
        Assert.That(File.ReadAllText(Path.Combine(torrents, "My Book.magnet")), Is.EqualTo("magnet:?xt=urn:btih:abc"));
    }

    [Test]
    public async Task UsenetBlackholeWritesNzb()
    {
        var nzb = TempDir();
        var id = await new UsenetBlackhole().AddAsync(new UsenetBlackholeSettings { NzbFolder = nzb, WatchFolder = nzb }, Release(p: DownloadProtocol.Usenet), [9], CancellationToken.None);

        Assert.That(File.ReadAllBytes(Path.Combine(nzb, "My Book.nzb")), Is.EqualTo(new byte[] { 9 }));
        Assert.That(id, Does.StartWith("blackhole_"));
    }

    [Test]
    public void BlackholeMissingWatchFolderThrows() =>
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            new UsenetBlackhole().GetItemsAsync(new UsenetBlackholeSettings { WatchFolder = Path.Combine(TempDir(), "nope") }, CancellationToken.None));

    private sealed class FakeHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            return respond(body);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
