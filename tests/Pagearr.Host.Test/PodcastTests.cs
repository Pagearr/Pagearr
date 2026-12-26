using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Core.Http;

namespace Pagearr.Host.Test;

public class PodcastTests
{
    private const string Feed = """
        <rss version="2.0"><channel><title>Fake Cast</title>
          <image><url>https://feeds.example.com/cover.png</url></image>
          <item><title>One</title><guid>1</guid><pubDate>Mon, 09 Jun 2025 10:00:00 +0000</pubDate>
            <enclosure url="https://feeds.example.com/one.mp3" type="audio/mpeg"/></item>
          <item><title>Same</title><guid>2</guid><pubDate>Mon, 02 Jun 2025 10:00:00 +0000</pubDate>
            <enclosure url="https://feeds.example.com/one.mp3" type="audio/mpeg"/></item>
          <item><title>Same</title><guid>3</guid><pubDate>Mon, 02 Jun 2025 11:00:00 +0000</pubDate>
            <enclosure url="https://feeds.example.com/one.mp3" type="audio/mpeg"/></item>
        </channel></rss>
        """;

    private static readonly byte[] Audio = Encoding.ASCII.GetBytes("ID3-fake-audio");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    [Test]
    public async Task Adds_root_folder_and_podcast_and_downloads_episode()
    {
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ExternalHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeFeeds())));
        var client = await SignedIn(app);
        var library = Directory.CreateTempSubdirectory("pagearr-podcasts-").FullName;

        var missing = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = Path.Combine(library, "nope"), mediaType = 3 });
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 3 });
        Assert.That(root.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var add = await client.PostAsJsonAsync("/api/v1/podcast", new { feedUrl = "https://feeds.example.com/rss", rootFolderId = rootId, monitor = "all", keepEpisodes = 0 });
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.Created), await add.Content.ReadAsStringAsync());
        var podcastId = (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var duplicate = await client.PostAsJsonAsync("/api/v1/podcast", new { feedUrl = "https://feeds.example.com/rss", rootFolderId = rootId, monitor = "all", keepEpisodes = 0 });
        Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Adding queues a download; wait for the episode files.
        JsonElement episode = default;
        for (var i = 0; i < 50; i++)
        {
            var episodes = await client.GetFromJsonAsync<JsonElement>($"/api/v1/podcast/{podcastId}/episodes");
            episode = episodes[0];
            if (episodes.EnumerateArray().All(e => e.GetProperty("filePath").ValueKind == JsonValueKind.String))
            {
                break;
            }

            await Task.Delay(200);
        }

        var file = episode.GetProperty("filePath").GetString();
        Assert.Multiple(() =>
        {
            Assert.That(file, Is.EqualTo(Path.Combine(library, "Fake Cast", "2025-06-09 - One.mp3")));
            Assert.That(File.ReadAllBytes(file!), Is.EqualTo(Audio));
            Assert.That(Directory.GetFiles(Path.Combine(library, "Fake Cast"), "2025-06-02 - Same*.mp3"), Has.Length.EqualTo(2), "same date and title at the same time");
            Assert.That(Directory.GetFiles(Path.Combine(library, "Fake Cast"), "*.partial"), Is.Empty);
            Assert.That(File.ReadAllBytes(Path.Combine(library, "Fake Cast", "cover.png")), Is.EqualTo(Png), "cover copied for media servers");
        });

        var history = await client.GetFromJsonAsync<JsonElement>("/api/v1/history");
        Assert.That(history.GetProperty("totalRecords").GetInt32(), Is.GreaterThanOrEqualTo(3));

        var deleteRoot = await client.DeleteAsync($"/api/v1/rootfolder/{rootId}");
        Assert.That(deleteRoot.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "root folder in use");

        var delete = await client.DeleteAsync($"/api/v1/podcast/{podcastId}?deleteFiles=true");
        Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(File.Exists(file), Is.False);
        Assert.That(Directory.Exists(Path.Combine(library, "Fake Cast")), Is.False, "the cover alone does not keep the folder");
    }

    [Test]
    public async Task Rejects_local_feed_urls()
    {
        using var factory = new PagearrFactory();
        var client = await SignedIn(factory);
        var library = Directory.CreateTempSubdirectory("pagearr-podcasts-").FullName;
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 3 });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var add = await client.PostAsJsonAsync("/api/v1/podcast", new { feedUrl = "http://127.0.0.1:8585/feed", rootFolderId = rootId, monitor = "all", keepEpisodes = 0 });
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await add.Content.ReadAsStringAsync(), Does.Contain("local or reserved address"));
    }

    [Test]
    public async Task Lists_scheduled_tasks_and_runs_commands()
    {
        using var factory = new PagearrFactory();
        var client = await SignedIn(factory);

        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/v1/system/task");
        Assert.That(tasks.EnumerateArray().Select(t => t.GetProperty("name").GetString()), Is.SupersetOf(new[] { "RefreshPodcasts", "DownloadEpisodes", "Backup", "Housekeeping" }));

        var command = await client.PostAsJsonAsync("/api/v1/command", new { name = "Backup" });
        Assert.That(command.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        for (var i = 0; i < 50 && (await client.GetFromJsonAsync<JsonElement>("/api/v1/system/backup")).GetArrayLength() == 0; i++)
        {
            await Task.Delay(100);
        }

        Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/system/backup")).GetArrayLength(), Is.EqualTo(1));
        var unknown = await client.PostAsJsonAsync("/api/v1/command", new { name = "Nope" });
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    internal static async Task<HttpClient> SignedIn<T>(WebApplicationFactory<T> factory)
        where T : class
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var setup = await client.PostAsJsonAsync("/api/v1/auth/setup", new { username = "admin", password = "correct-horse-battery" });
        setup.EnsureSuccessStatusCode();
        return client;
    }

    private sealed class FakeFeeds : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(100, cancellationToken); // so episodes really download at the same time
            var response = request.RequestUri!.AbsolutePath switch
            {
                "/rss" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Feed, Encoding.UTF8, "application/rss+xml") },
                "/one.mp3" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Audio) },
                "/cover.png" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) { Headers = { ContentType = new("image/png") } } },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
            return response;
        }
    }
}
