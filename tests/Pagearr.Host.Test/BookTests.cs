using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Datastore;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Providers;

namespace Pagearr.Host.Test;

/// <summary>The whole book lifecycle: lookup, add, search, grab, track and import, with fake integrations.</summary>
public class BookTests
{
    [Test]
    public async Task Imports_existing_library_folders_in_place()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-lib-").FullName;
        var folder = Directory.CreateDirectory(Path.Combine(library, "J. R. R. Tolkien", "The Hobbit (1937) (Unabridged)")).FullName;
        File.WriteAllText(Path.Combine(folder, "part1.mp3"), "a");
        File.WriteAllText(Path.Combine(folder, "part2.mp3"), "bb");
        File.WriteAllText(Path.Combine(folder, "cover.jpg"), "x");
        Directory.CreateDirectory(Path.Combine(library, ".hidden-staging", "x"));

        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 2 });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var unmapped = await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/unmapped?rootFolderId={rootId}");
        Assert.That(unmapped.GetArrayLength(), Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(unmapped[0].GetProperty("author").GetString(), Is.EqualTo("J. R. R. Tolkien"));
            Assert.That(unmapped[0].GetProperty("title").GetString(), Is.EqualTo("The Hobbit"));
            Assert.That(unmapped[0].GetProperty("fileCount").GetInt32(), Is.EqualTo(2));
        });

        var profiles = await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile");
        var audio = profiles.EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == "audiobook").GetProperty("id").GetInt32();
        var add = await client.PostAsJsonAsync("/api/v1/book", new
        {
            foreignId = "openlibrary:OL1W",
            mediaType = "audiobook",
            rootFolderId = rootId,
            qualityProfileId = audio,
            monitored = true,
            searchNow = false,
            existingPath = folder,
        });
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.Created), await add.Content.ReadAsStringAsync());
        var book = await add.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(book.GetProperty("path").GetString(), Is.EqualTo(folder));
            Assert.That(book.GetProperty("fileCount").GetInt32(), Is.EqualTo(2));
            Assert.That(File.Exists(Path.Combine(folder, "part1.mp3")), Is.True);
        });
        Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/unmapped?rootFolderId={rootId}")).GetArrayLength(), Is.Zero);

        var outside = await client.PostAsJsonAsync("/api/v1/book", new
        {
            foreignId = "openlibrary:OL2W",
            mediaType = "audiobook",
            rootFolderId = rootId,
            qualityProfileId = audio,
            monitored = true,
            searchNow = false,
            existingPath = Path.GetTempPath(),
        });
        Assert.That(await outside.Content.ReadAsStringAsync(), Does.Contain("is not a folder inside"));
    }

    [Test]
    public async Task Imports_from_watched_folders_and_queues_unmatched_items()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-lib-").FullName;
        var watched = Directory.CreateTempSubdirectory("pagearr-watch-").FullName;
        var old = DateTime.UtcNow.AddHours(-1);
        var hobbit = Directory.CreateDirectory(Path.Combine(watched, "Tolkien", "The Hobbit (Unabridged)")).FullName;
        foreach (var name in new[] { "01.mp3", "02.mp3", "map.pdf", "01.cue", "info.nfo" })
        {
            File.WriteAllText(Path.Combine(hobbit, name), name);
            File.SetLastWriteTimeUtc(Path.Combine(hobbit, name), old);
        }

        File.WriteAllText(Path.Combine(watched, "Some Other Book.m4b"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(watched, "Some Other Book.m4b"), old);
        File.WriteAllText(Path.Combine(watched, "Still Downloading.m4b"), "fresh"); // written just now: not settled

        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 2 });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var profiles = await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile");
        var audio = profiles.EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == "audiobook").GetProperty("id").GetInt32();
        var add = await client.PostAsJsonAsync("/api/v1/book", new { foreignId = "openlibrary:OL1W", mediaType = "audiobook", rootFolderId = rootId, qualityProfileId = audio, monitored = true, searchNow = true });
        var bookId = (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var merged = await client.PostAsJsonAsync("/api/v1/book", new { foreignId = "openlibrary:OL9W", mediaType = "audiobook", rootFolderId = rootId, qualityProfileId = audio, monitored = true, searchNow = false });
        Assert.That(await merged.Content.ReadAsStringAsync(), Does.Contain("already in your library"), "OL9W was merged into OL1W");
        var commands = await client.GetFromJsonAsync<JsonElement>("/api/v1/command");
        Assert.That(commands.EnumerateArray().Any(c => c.GetProperty("name").GetString() == "BookSearch" && c.GetProperty("itemId").GetInt32() == bookId), Is.True);

        var invalid = await client.PutAsJsonAsync("/api/v1/config/mediamanagement", new { minimumFreeSpaceMb = 100, chmodFolder = "075" });
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the owner must keep access");
        var options = await client.PutAsJsonAsync("/api/v1/config/mediamanagement", new { minimumFreeSpaceMb = 100, extraFileExtensions = ".PDF, cue", writeMetadata = true, chmodFolder = "750" });
        Assert.That((await options.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("extraFileExtensions").GetString(), Is.EqualTo("pdf,cue"));

        var overlapping = await client.PostAsJsonAsync("/api/v1/watchfolder", new { path = library, mediaType = 2 });
        Assert.That(await overlapping.Content.ReadAsStringAsync(), Does.Contain("cannot overlap"));
        var watch = await client.PostAsJsonAsync("/api/v1/watchfolder", new { path = watched, mediaType = 2 });
        Assert.That(watch.StatusCode, Is.EqualTo(HttpStatusCode.Created), await watch.Content.ReadAsStringAsync());

        JsonElement book = default;
        for (var i = 0; i < 50 && (i == 0 || book.GetProperty("fileCount").GetInt32() == 0); i++)
        {
            await Task.Delay(200);
            book = await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}");
        }

        var pending = await client.GetFromJsonAsync<JsonElement>("/api/v1/watchfolder/pending");
        Assert.Multiple(() =>
        {
            Assert.That(book.GetProperty("fileCount").GetInt32(), Is.EqualTo(2), "author/title folder matched and every part imported");
            Assert.That(File.Exists(Path.Combine(hobbit, "01.mp3")), Is.True, "source left in place");
            Assert.That(pending.GetArrayLength(), Is.EqualTo(1), "the unmatched file waits; the fresh one is not touched yet");
            Assert.That(pending[0].GetProperty("name").GetString(), Is.EqualTo("Some Other Book.m4b"));
        });

        var folder = book.GetProperty("path").GetString()!;
        // The file count is saved before the extras are placed.
        for (var i = 0; i < 50 && !File.Exists(Path.Combine(folder, "metadata.opf")); i++)
        {
            await Task.Delay(100);
        }

        var names = Directory.EnumerateFiles(folder).Select(Path.GetFileName).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(names, Has.Some.EqualTo("map.pdf").And.Some.EndsWith("Part 01.cue").And.Some.EqualTo("metadata.opf"));
            Assert.That(names, Has.None.EndsWith(".nfo").And.None.EndsWith(".partial"));
            Assert.That(File.ReadAllText(Path.Combine(folder, "metadata.opf")), Does.Contain("<dc:title>The Hobbit</dc:title>"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.That(Convert.ToString((int)File.GetUnixFileMode(folder), 8), Is.EqualTo("750"));
                Assert.That(Convert.ToString((int)File.GetUnixFileMode(Path.Combine(folder, "map.pdf")), 8), Is.EqualTo("640"));
            }
        });

        // A second scan imports nothing twice.
        await client.PostAsJsonAsync("/api/v1/command", new { name = "ScanWatchFolders" });
        await Task.Delay(500);
        Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}")).GetProperty("fileCount").GetInt32(), Is.EqualTo(2));

        var itemId = pending[0].GetProperty("id").GetInt32();
        var files = await client.GetFromJsonAsync<JsonElement>($"/api/v1/watchfolder/pending/{itemId}/files");
        var outside = await client.PostAsJsonAsync($"/api/v1/watchfolder/pending/{itemId}/import", new { bookId, paths = new[] { Path.Combine(hobbit, "01.mp3") } });
        Assert.That(outside.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "only files of the item can be imported");
        var manual = await client.PostAsJsonAsync($"/api/v1/watchfolder/pending/{itemId}/import", new { bookId, paths = new[] { files[0].GetProperty("path").GetString() } });
        Assert.That(manual.StatusCode, Is.EqualTo(HttpStatusCode.OK), await manual.Content.ReadAsStringAsync());

        var history = await client.GetFromJsonAsync<JsonElement>("/api/v1/history?eventType=manuallyImported,imported,importUnmatched");
        Assert.Multiple(async () =>
        {
            Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}")).GetProperty("format").GetString(), Is.EqualTo("m4b"));
            Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/watchfolder/pending")).GetArrayLength(), Is.Zero);
            Assert.That(history.GetProperty("totalRecords").GetInt32(), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task Adds_book_searches_grabs_and_imports()
    {
        var downloads = Directory.CreateTempSubdirectory("pagearr-dl-").FullName;
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        File.WriteAllText(Path.Combine(downloads, "The Hobbit - J.R.R. Tolkien.epub"), "epub-content");
        var fakeClient = new FakeClient(downloads);

        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddSingleton<IProvider, FakeIndexer>();
            services.AddSingleton<IProvider>(fakeClient);
        }));
        var client = await PodcastTests.SignedIn(app);

        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 1 });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        await Create(client, "/api/v1/indexer", "FakeIndexer", "Fake indexer");
        await Create(client, "/api/v1/downloadclient", "FakeClient", "Fake client");

        var lookup = await client.GetFromJsonAsync<JsonElement>("/api/v1/book/lookup?term=hobbit&mediaType=book");
        Assert.That(lookup[0].GetProperty("title").GetString(), Is.EqualTo("The Hobbit"));

        var profiles = await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile");
        var ebook = profiles.EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == "book").GetProperty("id").GetInt32();
        var add = await client.PostAsJsonAsync("/api/v1/book", new
        {
            foreignId = "openlibrary:OL1W",
            mediaType = "book",
            rootFolderId = rootId,
            qualityProfileId = ebook,
            monitored = true,
            searchNow = false,
        });
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.Created), await add.Content.ReadAsStringAsync());
        var bookId = (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var search = await client.GetFromJsonAsync<JsonElement>($"/api/v1/release?bookId={bookId}");
        var decisions = search.GetProperty("decisions").EnumerateArray().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(decisions, Has.Count.EqualTo(3));
            Assert.That(decisions[0].GetProperty("release").GetProperty("title").GetString(), Does.Contain("EPUB"));
            Assert.That(decisions[0].GetProperty("rejections").GetArrayLength(), Is.Zero);
            Assert.That(decisions.Single(d => d.GetProperty("release").GetProperty("title").GetString()!.Contains("Silmarillion")).GetProperty("rejections")[0].GetString(),
                Does.Contain("does not match"));
            Assert.That(decisions.Single(d => d.GetProperty("format").GetString() == "flac").GetProperty("rejections")[0].GetString(), Does.Contain("not allowed"));
        });

        var grab = await client.PostAsJsonAsync("/api/v1/release", new
        {
            bookId,
            guid = decisions[0].GetProperty("release").GetProperty("guid").GetString(),
            indexerId = decisions[0].GetProperty("release").GetProperty("indexerId").GetInt32(),
        });
        Assert.That(grab.StatusCode, Is.EqualTo(HttpStatusCode.OK), await grab.Content.ReadAsStringAsync());
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1));
        Assert.That(fakeClient.Urls, Is.EqualTo(new[] { ProxiedMagnet }), "a redirect to a magnet link is handed to the client");

        var queue = await client.GetFromJsonAsync<JsonElement>("/api/v1/queue/book");
        Assert.That(queue.GetArrayLength(), Is.EqualTo(1));

        await client.PostAsJsonAsync("/api/v1/command", new { name = "CheckDownloads" });
        JsonElement book = default;
        for (var i = 0; i < 50 && book.ValueKind == JsonValueKind.Undefined | (book.ValueKind == JsonValueKind.Object && book.GetProperty("fileCount").GetInt32() == 0); i++)
        {
            await Task.Delay(200);
            book = await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}");
        }

        var target = Path.Combine(library, "J. R. R. Tolkien", "The Hobbit (1937)", "J. R. R. Tolkien - The Hobbit.epub");
        Assert.Multiple(() =>
        {
            Assert.That(book.GetProperty("fileCount").GetInt32(), Is.EqualTo(1));
            Assert.That(book.GetProperty("format").GetString(), Is.EqualTo("epub"));
            Assert.That(File.ReadAllText(target), Is.EqualTo("epub-content"));
            Assert.That(File.Exists(Path.Combine(downloads, "The Hobbit - J.R.R. Tolkien.epub")), Is.True, "source kept for seeding");
            Assert.That(fakeClient.Removed, Is.Empty, "still seeding");
        });

        // Seed goal met: removed from the client with its data, like Sonarr; the library copy stays.
        fakeClient.SeedingDone = true;
        await client.PostAsJsonAsync("/api/v1/command", new { name = "CheckDownloads" });
        for (var i = 0; i < 50 && fakeClient.Removed.Count == 0; i++)
        {
            await Task.Delay(200);
        }

        Assert.That(fakeClient.Removed, Is.EqualTo(new[] { true }));
        Assert.That(File.ReadAllText(target), Is.EqualTo("epub-content"));

        // Already at the cutoff: the next search rejects everything.
        var again = await client.GetFromJsonAsync<JsonElement>($"/api/v1/release?bookId={bookId}");
        Assert.That(again.GetProperty("decisions").EnumerateArray().All(d => d.GetProperty("rejections").GetArrayLength() > 0), Is.True);
    }

    [Test]
    public async Task Blocked_import_is_not_grabbed_again_by_the_automatic_search()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var fakeClient = new FakeClient(Directory.CreateTempSubdirectory("pagearr-empty-").FullName); // nothing to import
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddSingleton<IProvider, FakeIndexer>();
            services.AddSingleton<IProvider>(fakeClient);
        }));
        var client = await PodcastTests.SignedIn(app);
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = 1 });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        await Create(client, "/api/v1/indexer", "FakeIndexer", "Fake indexer");
        await Create(client, "/api/v1/downloadclient", "FakeClient", "Fake client");
        var profiles = await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile");
        var ebook = profiles.EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == "book").GetProperty("id").GetInt32();
        var add = await client.PostAsJsonAsync("/api/v1/book", new { foreignId = "openlibrary:OL1W", mediaType = "book", rootFolderId = rootId, qualityProfileId = ebook, monitored = true, searchNow = false });
        var bookId = (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var releases = app.Services.GetRequiredService<ReleaseService>();
        await releases.SearchMissingAsync(null, CancellationToken.None);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1));
        await app.Services.GetRequiredService<DownloadTracker>().CheckAsync(CancellationToken.None);
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/queue/book"))[0].GetProperty("status").GetString(), Is.EqualTo("importBlocked"));

        using (var connection = app.Services.GetRequiredService<DbConnectionFactory>().Open())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE \"Books\" SET \"LastSearch\" = NULL";
            command.ExecuteNonQuery();
        }

        await releases.SearchMissingAsync(null, CancellationToken.None);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1), "waits for the user");
        await releases.SearchMissingAsync(bookId, CancellationToken.None);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(2), "an explicit search may replace it");
    }

    [Test]
    public async Task Provider_secrets_are_masked_and_encrypted()
    {
        using var factory = new PagearrFactory();
        var client = await PodcastTests.SignedIn(factory);

        var schema = await client.GetFromJsonAsync<JsonElement>("/api/v1/downloadclient/schema");
        Assert.That(schema.EnumerateArray().Select(s => s.GetProperty("implementation").GetString()), Is.SupersetOf(new[] { "QBittorrent", "Sabnzbd" }));

        var create = await client.PostAsJsonAsync("/api/v1/downloadclient", new
        {
            name = "SAB",
            implementation = "Sabnzbd",
            enabled = true,
            priority = 1,
            fields = new { host = "sab", port = 8080, apiKey = "super-secret-key", category = "pagearr" },
        });
        Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Created), await create.Content.ReadAsStringAsync());
        var body = await create.Content.ReadAsStringAsync();
        Assert.That(body, Does.Not.Contain("super-secret-key"));
        var id = JsonDocument.Parse(body).RootElement.GetProperty("id").GetInt32();

        // Saving the mask keeps the stored key.
        var update = await client.PutAsJsonAsync($"/api/v1/downloadclient/{id}", new
        {
            name = "SAB",
            enabled = true,
            priority = 1,
            fields = new { apiKey = ProviderFields.SecretPlaceholder, port = 9090 },
        });
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());

        using var scope = factory.Services.CreateScope();
        using var connection = scope.ServiceProvider.GetRequiredService<DbConnectionFactory>().Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Settings\" FROM \"Providers\" WHERE \"Kind\" = 2";
        var stored = (string)command.ExecuteScalar()!;
        Assert.Multiple(() =>
        {
            Assert.That(stored, Does.Not.Contain("super-secret-key"));
            Assert.That(stored, Does.Contain("enc:"));
            Assert.That(stored, Does.Contain("9090"));
        });

        var invalid = await client.PostAsJsonAsync("/api/v1/downloadclient", new { name = "Bad", implementation = "Sabnzbd", enabled = true, fields = new { host = "" } });
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Rss_sync_grabs_wanted_books_once()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var fakeClient = new FakeClient(Directory.CreateTempSubdirectory("pagearr-empty-").FullName);
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddSingleton<IProvider, FakeIndexer>();
            services.AddSingleton<IProvider>(fakeClient);
        }));
        var client = await PodcastTests.SignedIn(app);
        var bookId = await AddHobbit(client, library);
        await Create(client, "/api/v1/indexer", "FakeIndexer", "Fake indexer");
        await Create(client, "/api/v1/downloadclient", "FakeClient", "Fake client");
        var indexer = (await client.GetFromJsonAsync<JsonElement>("/api/v1/indexer"))[0].GetProperty("id").GetInt32();
        var releases = app.Services.GetRequiredService<ReleaseService>();

        await client.PutAsJsonAsync($"/api/v1/indexer/{indexer}", new { name = "Fake indexer", enabled = true, enableRss = false, fields = new { } });
        await releases.RssSyncAsync(CancellationToken.None);
        Assert.That(fakeClient.Added, Is.Empty, "RSS is off for the indexer");

        await client.PutAsJsonAsync($"/api/v1/indexer/{indexer}", new { name = "Fake indexer", enabled = true, enableRss = true, fields = new { } });
        await Task.WhenAll(releases.RssSyncAsync(CancellationToken.None), releases.SearchMissingAsync(null, CancellationToken.None));
        Assert.That(fakeClient.Added, Is.EqualTo(new[] { "J.R.R. Tolkien - The Hobbit (1937) [EPUB]" }), "the right book, once");

        // The user removes the download: the same release in the next feed is not taken again.
        Execute(app, $"UPDATE \"Downloads\" SET \"Status\" = {(int)DownloadStatus.Removed} WHERE \"BookId\" = {bookId}");
        await releases.RssSyncAsync(CancellationToken.None);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1));

        Assert.That((await client.PutAsJsonAsync("/api/v1/config/indexer", new { minimumAgeMinutes = 0, retentionDays = 0, maximumSizeMb = 0, rssSyncIntervalMinutes = 5 })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await client.PutAsJsonAsync("/api/v1/config/indexer", new { minimumAgeMinutes = 0, retentionDays = 0, maximumSizeMb = 0, rssSyncIntervalMinutes = 0 });
        var task = (await client.GetFromJsonAsync<JsonElement>("/api/v1/system/task")).EnumerateArray().Single(t => t.GetProperty("name").GetString() == "RssSync");
        Assert.That(task.GetProperty("intervalMinutes").GetInt32(), Is.Zero);
    }

    [Test]
    public async Task A_proper_replaces_a_recent_download_even_at_the_cutoff()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var fakeClient = new FakeClient(Directory.CreateTempSubdirectory("pagearr-empty-").FullName);
        var indexer = new FakeIndexer { Extra = "J.R.R. Tolkien - The Hobbit (1937) PROPER [EPUB]" };
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddSingleton<IProvider>(indexer);
            services.AddSingleton<IProvider>(fakeClient);
        }));
        var client = await PodcastTests.SignedIn(app);
        var bookId = await AddHobbit(client, library);
        await Create(client, "/api/v1/indexer", "FakeIndexer", "Fake indexer");
        await Create(client, "/api/v1/downloadclient", "FakeClient", "Fake client");
        var releases = app.Services.GetRequiredService<ReleaseService>();
        var options = new { minimumFreeSpaceMb = 0, recycleBin = "", recycleBinCleanupDays = 7 };

        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Is.EqualTo(new[] { indexer.Extra }), "a proper is preferred from the start");

        // The normal release is what was imported.
        Execute(app, $"UPDATE \"Downloads\" SET \"Status\" = {(int)DownloadStatus.Imported}, \"Title\" = 'J.R.R. Tolkien - The Hobbit (1937) [EPUB]'");
        Execute(app, $"INSERT INTO \"BookFiles\" (\"BookId\", \"Path\", \"Size\", \"Format\", \"DateAdded\") VALUES ({bookId}, 'hobbit.epub', 1, 'epub', '2026-01-01')");
        await client.PutAsJsonAsync("/api/v1/config/mediamanagement", new { options.minimumFreeSpaceMb, options.recycleBin, options.recycleBinCleanupDays, upgradePropers = false });
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1), "turned off");

        await client.PutAsJsonAsync("/api/v1/config/mediamanagement", options);
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(2), "on when nothing is said");

        Execute(app, $"UPDATE \"Downloads\" SET \"Status\" = {(int)DownloadStatus.Imported}");
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(2), "the proper is not replaced by itself");
    }

    [Test]
    public async Task Renames_rescans_and_recycles_files()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var bin = Directory.CreateTempSubdirectory("pagearr-bin-").FullName;
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);

        var bad = await client.PutAsJsonAsync("/api/v1/config/naming", new { renameBooks = true, standardBookFormat = "{Book Title}", authorFolderFormat = "{Author Name}", bookFolderFormat = "{Book Title}" });
        Assert.That(await bad.Content.ReadAsStringAsync(), Does.Contain("{Part}"));
        var naming = new { renameBooks = true, standardBookFormat = "{Book Title}{ (Part)}", authorFolderFormat = "{Author SortName}", bookFolderFormat = "{Release Year - }{Book Title}" };
        Assert.That((await client.PutAsJsonAsync("/api/v1/config/naming", naming)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var bookId = await AddHobbit(client, library, audiobook: true);
        var folder = Path.Combine(library, "Tolkien, J. R. R", "1937 - The Hobbit") /* Windows drops trailing dots */;
        Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}")).GetProperty("path").GetString(), Is.EqualTo(folder));

        var inside = await client.PutAsJsonAsync("/api/v1/config/mediamanagement", new { minimumFreeSpaceMb = 0, recycleBin = library, recycleBinCleanupDays = 7 });
        Assert.That(await inside.Content.ReadAsStringAsync(), Does.Contain("cannot be inside"));

        // Files put there by hand are found, except formats outside the profile.
        Directory.CreateDirectory(Path.Combine(folder, "CD"));
        foreach (var name in new[] { "Chapter 1.mp3", "Chapter 2.mp3", "Chapter 10.mp3" })
        {
            File.WriteAllText(Path.Combine(folder, "CD", name), name);
        }

        File.WriteAllText(Path.Combine(folder, "readme.txt"), "x");
        var files = app.Services.GetRequiredService<BookFileService>();
        files.Rescan(null);
        Assert.That(await Names(), Is.EqualTo(new[] { "Chapter 1.mp3", "Chapter 10.mp3", "Chapter 2.mp3" }));

        Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/rename?bookId={bookId}")).GetArrayLength(), Is.EqualTo(3));
        files.Rename(app.Services.GetRequiredService<BookService>().Get(bookId)!);
        Assert.Multiple(async () =>
        {
            Assert.That(await Names(), Is.EqualTo(new[] { "The Hobbit (Part 01).mp3", "The Hobbit (Part 02).mp3", "The Hobbit (Part 03).mp3" }));
            Assert.That(File.ReadAllText(Path.Combine(folder, "The Hobbit (Part 03).mp3")), Is.EqualTo("Chapter 10.mp3"));
            Assert.That(Directory.Exists(Path.Combine(folder, "CD")), Is.False, "empty folder removed");
            Assert.That((await client.GetFromJsonAsync<JsonElement>($"/api/v1/rename?bookId={bookId}")).GetArrayLength(), Is.Zero);
        });

        // Deleted outside Pagearr.
        File.Delete(Path.Combine(folder, "The Hobbit (Part 02).mp3"));
        files.Rescan(bookId);
        Assert.That(await Names(), Has.Length.EqualTo(2));

        // An unmounted disk (empty root folder) deletes nothing.
        var away = library + "-away";
        Directory.Move(library, away);
        Directory.CreateDirectory(library);
        files.Rescan(null);
        Assert.That(await Names(), Has.Length.EqualTo(2));
        Assert.Throws<IOException>(() => files.Rescan(bookId));
        Directory.Delete(library);
        Directory.Move(away, library);

        // Deleting goes to the recycle bin; without the bin the file stays.
        Assert.That((await client.PutAsJsonAsync("/api/v1/config/mediamanagement", new { minimumFreeSpaceMb = 0, recycleBin = bin, recycleBinCleanupDays = 7 })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var fileId = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}/files"))[0].GetProperty("id").GetInt32();
        Directory.Move(bin, bin + "-away");
        Assert.That((await client.DeleteAsync($"/api/v1/bookfile/{fileId}")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Names(), Has.Length.EqualTo(2));
        Directory.Move(bin + "-away", bin);
        Assert.That((await client.DeleteAsync($"/api/v1/bookfile/{fileId}")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(Directory.GetFiles(bin, "*.mp3", SearchOption.AllDirectories), Has.Length.EqualTo(1));

        // Cleanup only takes its own old day folders.
        Directory.CreateDirectory(Path.Combine(bin, "2020-01-01", "x"));
        Directory.CreateDirectory(Path.Combine(bin, "mine"));
        app.Services.GetRequiredService<RecycleBin>().Cleanup();
        Assert.That(Directory.GetDirectories(bin).Select(Path.GetFileName), Is.EquivalentTo(new[] { "mine", DateTime.UtcNow.ToString("yyyy-MM-dd") }));

        async Task<string?[]> Names() => [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/{bookId}/files")).EnumerateArray().Select(f => Path.GetFileName(f.GetProperty("path").GetString()))];
    }

    [Test]
    public async Task Moves_files_to_the_right_book()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var first = await AddHobbit(client, library);
        var books = app.Services.GetRequiredService<BookService>();
        var root = (await client.GetFromJsonAsync<JsonElement>("/api/v1/rootfolder"))[0].GetProperty("id").GetInt32();
        var (other, _) = await books.AddAsync(new AddBookRequest("openlibrary:OL2W", MediaType.Book, root, books.Get(first)!.QualityProfileId, true, false), default);
        var source = books.Get(first)!;
        Directory.CreateDirectory(source.Path);
        await File.WriteAllTextAsync(Path.Combine(source.Path, "wrong.epub"), "silmarillion");
        await File.WriteAllTextAsync(Path.Combine(source.Path, "right.mobi"), "hobbit");
        app.Services.GetRequiredService<Core.MediaFiles.BookFileService>().Rescan(null);
        var wrong = books.Files(first).Single(f => f.Format == "epub").Id;

        Task<HttpResponseMessage> Move(int to, params int[] ids) => client.PutAsJsonAsync("/api/v1/bookfile/move", new { fromBookId = first, toBookId = to, bookFileIds = ids });
        Assert.That((await Move(first, wrong)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the same book");
        Assert.That((await Move(other!.Id, wrong, 9999)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a file that is not there");
        Assert.That(books.Files(first), Has.Count.EqualTo(2));

        Assert.That((await Move(other.Id, wrong)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var moved = books.Files(other.Id).Single();
        Assert.That(Path.GetFileName(moved.Path), Does.EndWith("The Silmarillion.epub"), "named after its new book");
        Assert.That(await File.ReadAllTextAsync(moved.Path), Is.EqualTo("silmarillion"));
        Assert.That(books.Files(first).Single().Format, Is.EqualTo("mobi"));
    }

    [Test]
    public async Task Editor_changes_many_books()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var first = await AddHobbit(client, library);
        var books = app.Services.GetRequiredService<BookService>();
        var root = (await client.GetFromJsonAsync<JsonElement>("/api/v1/rootfolder"))[0].GetProperty("id").GetInt32();
        var (other, _) = await books.AddAsync(new AddBookRequest("openlibrary:OL2W", MediaType.Book, root, books.Get(first)!.QualityProfileId, true, false, Tags: "old"), default);
        int[] both = [first, other!.Id];

        Assert.That((await client.PutAsJsonAsync("/api/v1/book/editor", new { bookIds = both, monitored = false, tags = "New" })).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(both.Select(i => (books.Get(i)!.Monitored, books.Get(i)!.Tags)), Is.EqualTo(new[] { (false, "new"), (false, "new,old") }));
        await client.PutAsJsonAsync("/api/v1/book/editor", new { bookIds = both, tags = "new", applyTags = "remove" });
        Assert.That(both.Select(i => (books.Get(i)!.Monitored, books.Get(i)!.Tags)), Is.EqualTo(new[] { (false, ""), (false, "old") }));

        var audio = books.Profiles().First(p => p.MediaType == MediaType.Audiobook).Id;
        Assert.That((await client.PutAsJsonAsync("/api/v1/book/editor", new { bookIds = both, qualityProfileId = audio })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        await client.PostAsJsonAsync("/api/v1/book/editor/delete", new { bookIds = both, deleteFiles = false });
        Assert.That(books.All(), Is.Empty);
    }

    [Test]
    public async Task Tags_delay_and_custom_formats_decide_what_is_grabbed()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var fakeClient = new FakeClient(Directory.CreateTempSubdirectory("pagearr-empty-").FullName);
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddSingleton<IProvider, FakeIndexer>();
            services.AddSingleton<IProvider>(fakeClient);
        }));
        var client = await PodcastTests.SignedIn(app);
        var bookId = await AddHobbit(client, library);
        await Create(client, "/api/v1/indexer", "FakeIndexer", "Fake indexer");
        await Create(client, "/api/v1/downloadclient", "FakeClient", "Fake client");
        var indexer = (await client.GetFromJsonAsync<JsonElement>("/api/v1/indexer"))[0].GetProperty("id").GetInt32();
        var releases = app.Services.GetRequiredService<ReleaseService>();
        var books = app.Services.GetRequiredService<BookService>();
        var profile = books.Profile(books.Get(bookId)!.QualityProfileId)!;

        // Custom format: the profile wants more points than the release has.
        var format = await client.PostAsJsonAsync("/api/v1/customformat", new { name = "Epub tag", conditions = new[] { new { type = "releaseTitle", value = @"\[epub\]" } } });
        Assert.That(format.StatusCode, Is.EqualTo(HttpStatusCode.OK), await format.Content.ReadAsStringAsync());
        var formatId = (await format.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.That((await client.PostAsJsonAsync("/api/v1/customformat", new { name = "Bad", conditions = new[] { new { type = "releaseTitle", value = "(" } } })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        void Scores(int minimum) => Assert.That(books.SaveProfile(profile.Id, new QualityProfileInput(profile.Name, MediaType.Book, profile.Formats, profile.Cutoff, true, null, null, "any", $"{formatId}:10", minimum)).Errors, Is.Null);
        Scores(minimum: 20);
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Is.Empty, "score 10 is below 20");
        Scores(minimum: 10);
        var decisions = (await releases.SearchAsync(books.Get(bookId)!, default)).Decisions;
        Assert.That((decisions[0].Approved, decisions[0].Score, decisions[0].CustomFormats[0]), Is.EqualTo((true, 10, "Epub tag")));

        // Tags: the indexer serves other books only.
        await client.PutAsJsonAsync($"/api/v1/indexer/{indexer}", new { name = "Fake indexer", enabled = true, tags = "Kids", fields = new { } });
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Is.Empty, "the book has no 'kids' tag");
        await client.PutAsJsonAsync($"/api/v1/book/{bookId}", new { monitored = true, qualityProfileId = profile.Id, tags = "kids" });
        await client.PutAsJsonAsync($"/api/v1/book/{bookId}", new { monitored = true, qualityProfileId = profile.Id });
        Assert.That(books.Get(bookId)!.Tags, Is.EqualTo("kids"), "an update without tags keeps them");
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/tag"))[0].GetProperty("uses").GetArrayLength(), Is.EqualTo(2));

        // Delay: waits on the list, then goes through.
        var delay = await client.PostAsJsonAsync("/api/v1/delayprofile", new { preferredProtocol = "torrent", enableUsenet = true, enableTorrent = true, usenetDelay = 0, torrentDelay = 60, bypassIfHighestQuality = false, tags = "" });
        Assert.That(delay.StatusCode, Is.EqualTo(HttpStatusCode.OK), await delay.Content.ReadAsStringAsync());
        await releases.RssSyncAsync(default);
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Is.Empty);
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/queue/pending")).GetArrayLength(), Is.EqualTo(1));
        var waiting = app.Services.GetRequiredService<DelayProfileService>().Pending().Single();
        var old = System.Text.Json.JsonSerializer.Serialize(waiting.Release with { PublishDate = DateTime.UtcNow.AddHours(-2) }).Replace("'", "''", StringComparison.Ordinal);
        Execute(app, $"UPDATE \"PendingReleases\" SET \"Release\" = '{old}'");
        await releases.RssSyncAsync(default);
        Assert.That(fakeClient.Added, Has.Count.EqualTo(1));
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/api/v1/queue/pending")).GetArrayLength(), Is.Zero);
    }

    [Test]
    public async Task Auto_tagging_and_following_an_author_from_another_source()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var id = await AddHobbit(client, library);
        var books = app.Services.GetRequiredService<BookService>();

        Assert.That((await client.PostAsJsonAsync("/api/v1/autotagging", new { name = "All", tags = "x" })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "no condition");
        var response = await client.PostAsJsonAsync("/api/v1/autotagging", new { name = "Old", tags = "Classic", removeTags = true, yearTo = 1950, mediaType = "book" });
        Assert.That(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.That(books.Get(id)!.Tags, Is.EqualTo("classic"), "books that are there already");
        var rule = (await client.GetFromJsonAsync<JsonElement>("/api/v1/autotagging"))[0].GetProperty("id").GetInt32();
        await client.PutAsJsonAsync($"/api/v1/autotagging/{rule}", new { name = "Old", tags = "classic", removeTags = true, yearTo = 1900 });
        Assert.That(books.Get(id)!.Tags, Is.Empty);

        // As if the book came from Apple Books, which cannot list an author's books.
        Execute(app, "UPDATE \"Authors\" SET \"ForeignId\" = 'apple:7'");
        var hobbit = books.Get(id)!;
        var root = (await client.GetFromJsonAsync<JsonElement>("/api/v1/rootfolder"))[0].GetProperty("id").GetInt32();
        var (other, error) = await books.AddAsync(new AddBookRequest("openlibrary:OL2W", MediaType.Book, root, hobbit.QualityProfileId, true, false), default);
        Assert.That(other?.AuthorId, Is.EqualTo(hobbit.AuthorId), error ?? "the same author, not a second one");
        var (follow, _) = await app.Services.GetRequiredService<FollowService>().AddAsync(new(WorkSource.Author, "apple:7", hobbit.AuthorName, MediaType.Book, root, hobbit.QualityProfileId, true), default);
        Assert.That(follow!.ForeignId, Is.EqualTo("openlibrary:OL1A"));
        Assert.That(books.Get(id)!.AuthorForeignId, Is.EqualTo("openlibrary:OL1A"));
    }

    [Test]
    public async Task Audible_is_asked_first_and_only_for_audiobooks()
    {
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var added = await client.PostAsJsonAsync("/api/v1/metadata", new { name = "Audible", implementation = "Audible", enabled = true, priority = 25, fields = new { store = "us" } });
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Created), await added.Content.ReadAsStringAsync());

        async Task<string?> Source(string type) => (await client.GetFromJsonAsync<JsonElement>($"/api/v1/book/lookup?term=hobbit&mediaType={type}"))[0].GetProperty("source").GetString();
        Assert.That(await Source("audiobook"), Is.EqualTo("Audible"));
        Assert.That(await Source("book"), Is.EqualTo("Open Library"));
    }

    [Test]
    public async Task Corrects_details_by_hand_and_with_another_match()
    {
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
            services.AddHttpClient(Pagearr.Core.Http.ExternalHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary());
        }));
        var client = await PodcastTests.SignedIn(app);
        var id = await AddHobbit(client, Directory.CreateTempSubdirectory("pagearr-books-").FullName, audiobook: true);
        var books = app.Services.GetRequiredService<BookService>();
        var before = books.Get(id)!;
        Execute(app, "UPDATE \"Books\" SET \"AlternateTitles\" = 'There and Back Again'");

        Task<HttpResponseMessage> Save(object details) => client.PutAsJsonAsync($"/api/v1/book/{id}/details", details);
        foreach (var (wrong, message) in new (object, string)[]
        {
            (new { title = " ", author = "A" }, "Enter a title"),
            (new { title = "T", author = "" }, "Enter an author"),
            (new { title = "T", author = "A", year = 0 }, "Enter a year"),
            (new { title = "T", author = "A", language = "english" }, "language code"),
            (new { title = "T", author = "A", isbn = "12" }, "ISBN"),
            (new { title = "T", author = "A", releaseDate = "4 May" }, "release date"),
            (new { title = "T", author = "A", coverUrl = "http://covers.test/missing.jpg" }, "cover could not be downloaded"),
        })
        {
            var response = await Save(wrong);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), message);
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(message));
        }

        Assert.That(books.Get(id), Is.EqualTo(before with { AlternateTitles = "There and Back Again" }), "nothing changed");
        Assert.That((await client.PutAsJsonAsync("/api/v1/book/999/details", new { title = "T", author = "A" })).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var saved = await Save(new { title = " Hobbiten ", author = "Tolkien", year = 1997, series = "Middle-earth", language = "NOR", isbn = "978-82-10-04279-9", releaseDate = "1997-05-01", narrators = "Nils Ole Oftebro", runtimeMinutes = 645, coverUrl = "http://covers.test/new.jpg" });
        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await saved.Content.ReadAsStringAsync());
        var book = books.Get(id)!;
        Assert.Multiple(() =>
        {
            Assert.That((book.Title, book.AuthorName, book.Year, book.Series, book.Language), Is.EqualTo(("Hobbiten", "Tolkien", (int?)1997, "Middle-earth", "nor")));
            Assert.That((book.Isbn, book.ReleaseDate, book.Narrators, book.RuntimeMinutes, book.Description), Is.EqualTo(("9788210042799", "1997-05-01", "Nils Ole Oftebro", (int?)645, (string?)null)));
            Assert.That((book.ForeignId, book.Path, book.AlternateTitles), Is.EqualTo((before.ForeignId, before.Path, "There and Back Again")));
        });
        using (var connection = app.Services.GetRequiredService<DbConnectionFactory>().Open())
        {
            Assert.That(Dapper.SqlMapper.Query<string>(connection, "SELECT \"Name\" FROM \"Authors\""), Is.EqualTo(new[] { "Tolkien" }), "the author without books is gone");
        }

        Assert.That(await (await client.GetAsync($"/api/v1/mediacover/audiobook/{id}")).Content.ReadAsStringAsync(), Is.EqualTo("new picture"));

        await Create(client, "/api/v1/metadata", "Audible", "Audible");
        var match = await client.GetFromJsonAsync<JsonElement>("/api/v1/book/lookup/details?foreignId=audible:us:B0099RKRTO");
        Assert.That((match.GetProperty("narrators")[0].GetString(), match.GetProperty("runtimeMinutes").GetInt32()), Is.EqualTo(("Rob Inglis", 668)));
        var matched = await Save(new { title = "The Hobbit", author = "J. R. R. Tolkien", narrators = "Rob Inglis", runtimeMinutes = 668, foreignId = "audible:us:B0099RKRTO" });
        Assert.That(matched.StatusCode, Is.EqualTo(HttpStatusCode.OK), await matched.Content.ReadAsStringAsync());
        book = books.Get(id)!;
        Assert.That((book.ForeignId, book.Narrators, book.AlternateTitles, book.ImageUrl), Is.EqualTo(("audible:us:B0099RKRTO", "Rob Inglis", (string?)null, (string?)null)));
        Assert.That((await client.GetAsync($"/api/v1/mediacover/audiobook/{id}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the cover of the wrong book");

        // The old id is free again, and cannot be taken from the new book.
        var (other, error) = await books.AddAsync(new AddBookRequest("openlibrary:OL1W", MediaType.Audiobook, (await client.GetFromJsonAsync<JsonElement>("/api/v1/rootfolder"))[0].GetProperty("id").GetInt32(), book.QualityProfileId, false, false), default);
        Assert.That(other, Is.Not.Null, error);
        var taken = await Save(new { title = "The Hobbit", author = "J. R. R. Tolkien", foreignId = "openlibrary:OL1W" });
        Assert.That(await taken.Content.ReadAsStringAsync(), Does.Contain("already in your library"));
    }

    [Test]
    public async Task Moves_authors_and_wanted_books_from_readarr()
    {
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeOpenLibrary())));
        var client = await PodcastTests.SignedIn(app);
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = Directory.CreateTempSubdirectory("pagearr-books-").FullName, mediaType = 1 });
        var rootFolderId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var qualityProfileId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile")).EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == "book").GetProperty("id").GetInt32();

        async Task<JsonElement> Read() =>
            await (await client.PostAsJsonAsync("/api/v1/readarr/library", new { url = "http://readarr.test/", apiKey = "readarr-key", mediaType = "book" })).Content.ReadFromJsonAsync<JsonElement>();

        var wrong = await client.PostAsJsonAsync("/api/v1/readarr/library", new { url = "http://readarr.test", apiKey = "wrong", mediaType = "book" });
        Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await wrong.Content.ReadAsStringAsync(), Does.Contain("did not accept the API key"));

        var library = await Read();
        Assert.That(library.GetProperty("authors").EnumerateArray().Select(a => a.GetString()), Is.EqualTo(new[] { "J.R.R. Tolkien" }));
        Assert.That(library.GetProperty("books").EnumerateArray().Select(b => b.GetProperty("title").GetString()), Is.EqualTo(new[] { "The Hobbit", "Unknown Tale" }));
        Assert.That(library.GetProperty("withFiles").GetInt32(), Is.EqualTo(1));

        var follow = await client.PostAsJsonAsync("/api/v1/follow", new { kind = "author", foreignId = "readarr:J.R.R. Tolkien", name = "J.R.R. Tolkien", mediaType = "book", rootFolderId, qualityProfileId, newOnly = true });
        Assert.That(follow.StatusCode, Is.EqualTo(HttpStatusCode.Created), await follow.Content.ReadAsStringAsync());
        var added = await client.PostAsJsonAsync("/api/v1/readarr/book", new { title = "The Hobbit", author = "J.R.R. Tolkien", mediaType = "book", rootFolderId, qualityProfileId });
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Created), await added.Content.ReadAsStringAsync());
        var unknown = await client.PostAsJsonAsync("/api/v1/readarr/book", new { title = "Unknown Tale", author = "J.R.R. Tolkien", mediaType = "book", rootFolderId, qualityProfileId });
        Assert.That(await unknown.Content.ReadAsStringAsync(), Does.Contain("No match found"), "not the first best book");

        library = await Read();
        Assert.That(library.GetProperty("authors").GetArrayLength(), Is.Zero, "already followed");
        Assert.That(library.GetProperty("books").GetArrayLength(), Is.EqualTo(1), "already in the library");
    }

    [Test]
    public async Task Following_an_author_adds_new_books_once()
    {
        var library = Directory.CreateTempSubdirectory("pagearr-books-").FullName;
        var openLibrary = new FakeOpenLibrary();
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => openLibrary)));
        var client = await PodcastTests.SignedIn(app);
        await AddHobbit(client, library);
        var books = app.Services.GetRequiredService<BookService>();
        var follows = app.Services.GetRequiredService<FollowService>();
        var hobbit = books.All().Single();
        Assert.That(hobbit.AuthorForeignId, Is.EqualTo("openlibrary:OL1A"));
        var root = (await client.GetFromJsonAsync<JsonElement>("/api/v1/rootfolder"))[0].GetProperty("id").GetInt32();
        FollowInput Input(bool newOnly) => new(WorkSource.Author, hobbit.AuthorForeignId, hobbit.AuthorName, MediaType.Book, root, hobbit.QualityProfileId, newOnly);

        var (follow, _) = await follows.AddAsync(Input(newOnly: true), default);
        Assert.That((await follows.AddAsync(Input(newOnly: true), default)).Error, Does.Contain("already follow"));
        Assert.That(await follows.RefreshAsync(follow!.Id, default), Is.Empty, "existing books stay out");
        openLibrary.Announced = true;
        var added = await follows.RefreshAsync(follow.Id, default);
        Assert.That(added.Select(i => books.Get(i)!.Title), Is.EqualTo(new[] { "Lost Tale" }), "an old book listed late is not new");

        books.Delete(added[0], deleteFiles: false);
        Assert.That(await follows.RefreshAsync(follow.Id, default), Is.Empty, "a deleted book does not come back");

        Assert.That((await client.DeleteAsync($"/api/v1/follow/{follow.Id}")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        openLibrary.Announced = false;
        var all = (await follows.AddAsync(Input(newOnly: false), default)).Follow!;
        Assert.That((await follows.RefreshAsync(all.Id, default)).Select(i => books.Get(i)!.Title), Is.EqualTo(new[] { "The Silmarillion" }));
    }

    [Test]
    public async Task Series_lists_every_book_in_order_with_the_ones_in_the_library()
    {
        var openLibrary = new FakeOpenLibrary();
        using var factory = new PagearrFactory();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddHttpClient(ProviderHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => openLibrary)));
        var client = await PodcastTests.SignedIn(app);
        var hobbit = await AddHobbit(client, Directory.CreateTempSubdirectory("pagearr-books-").FullName);
        Execute(app, "UPDATE \"Books\" SET \"Series\" = 'Middle-earth'");

        async Task<(string?, string?, int?)[]> Books(string query) =>
            [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/series?{query}")).GetProperty("books").EnumerateArray()
                .Select(b => (b.GetProperty("title").GetString(), b.GetProperty("position").GetString(), b.GetProperty("bookId").Deserialize<int?>()))];

        Assert.That(await Books("name=Middle-earth"), Is.EqualTo(new (string?, string?, int?)[] { ("the hobbit: or there and back again", "1", hobbit), ("The Two Towers", "2.5", null), ("Return", "10", null) }));
        Assert.That(await Books("name=Middle-earth&mediaType=audiobook"), Has.All.Matches<(string?, string?, int?)>(b => b.Item3 is null), "the library only has the ebook");

        Execute(app, "UPDATE \"Books\" SET \"Series\" = 'Homemade'");
        Assert.That(await Books("name=homemade"), Is.EqualTo(new (string?, string?, int?)[] { ("The Hobbit", null, hobbit) }), "a series no provider knows");
        Assert.That((await client.GetAsync("/api/v1/series?name=")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private static async Task<int> AddHobbit(HttpClient client, string library, bool audiobook = false)
    {
        var type = audiobook ? "audiobook" : "book";
        var root = await client.PostAsJsonAsync("/api/v1/rootfolder", new { path = library, mediaType = type });
        var rootId = (await root.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var profiles = await client.GetFromJsonAsync<JsonElement>("/api/v1/qualityprofile");
        var profile = profiles.EnumerateArray().First(p => p.GetProperty("mediaType").GetString() == type).GetProperty("id").GetInt32();
        var add = await client.PostAsJsonAsync("/api/v1/book", new { foreignId = "openlibrary:OL1W", mediaType = type, rootFolderId = rootId, qualityProfileId = profile, monitored = true, searchNow = false });
        Assert.That(add.StatusCode, Is.EqualTo(HttpStatusCode.Created), await add.Content.ReadAsStringAsync());
        return (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static void Execute(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app, string sql)
    {
        using var connection = app.Services.GetRequiredService<DbConnectionFactory>().Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static async Task Create(HttpClient client, string route, string implementation, string name)
    {
        var response = await client.PostAsJsonAsync(route, new { name, implementation, enabled = true, priority = 1, fields = new { } });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
    }

    // Prowlarr proxies magnet-only indexers with a redirect; the escaped tracker must survive as-is.
    private const string ProxiedMagnet = "magnet:?xt=urn:btih:1&dn=The%20Hobbit&tr=udp%3A%2F%2Ftracker.test%3A1337";

    public sealed class EmptySettings : IProviderSettings;

    private sealed class FakeIndexer : Provider<EmptySettings>, IIndexer
    {
        public string? Extra { get; init; }

        public override ProviderKind Kind => ProviderKind.Indexer;

        public override string DisplayName => "Fake indexer";

        public Task<IReadOnlyList<ReleaseInfo>> SearchAsync(IProviderSettings settings, SearchCriteria criteria, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleaseInfo>>(
            [
                Release("1", "J.R.R. Tolkien - The Hobbit (1937) [EPUB]") with { DownloadUrl = "https://indexer.test/dl/1" },
                Release("2", "Tolkien - The Hobbit FLAC"),
                Release("3", "Tolkien - The Silmarillion EPUB"),
                .. Extra is null ? Array.Empty<ReleaseInfo>() : [Release("4", Extra)],
            ]);

        protected override Task<string?> TestAsync(EmptySettings settings, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        private static ReleaseInfo Release(string guid, string title) =>
            new() { Guid = guid, Title = title, DownloadUrl = "magnet:?xt=urn:btih:" + guid, Protocol = DownloadProtocol.Torrent, Seeders = 5, Size = 1_000_000 };
    }

    private sealed class FakeClient(string downloads) : Provider<EmptySettings>, IDownloadClient
    {
        public List<string> Added { get; } = [];

        public List<bool> Removed { get; } = [];

        public List<string?> Urls { get; } = [];

        public bool SeedingDone { get; set; }

        public override ProviderKind Kind => ProviderKind.DownloadClient;

        public override string DisplayName => "Fake client";

        public DownloadProtocol Protocol => DownloadProtocol.Torrent;

        public Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
        {
            Added.Add(release.Title);
            Urls.Add(file is null ? release.DownloadUrl : null);
            return Task.FromResult("hash" + release.Guid);
        }

        public Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DownloadClientItem>>(
                [.. Added.Select((title, i) => new DownloadClientItem("hash1", title, "pagearr", 100, 0, DownloadItemStatus.Completed, downloads, null, SeedingDone))]);

        public Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken)
        {
            Removed.Add(deleteData);
            return Task.CompletedTask;
        }

        protected override Task<string?> TestAsync(EmptySettings settings, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class FakeOpenLibrary : HttpMessageHandler
    {
        public bool Announced { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/dl/1")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri(ProxiedMagnet);
                return Task.FromResult(redirect);
            }

            if (request.RequestUri!.AbsolutePath == "/new.jpg")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("new picture", Encoding.UTF8, "image/jpeg") });
            }

            var json = request.RequestUri!.AbsolutePath switch
            {
                "/search.json" when request.RequestUri.Query.Contains("author_key=", StringComparison.Ordinal) => $$"""
                    {"docs":[{"key":"/works/OL1W","title":"The Hobbit","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1937,"edition_count":90},
                             {"key":"/works/OL2W","title":"The Silmarillion","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1977,"edition_count":50}{{(Announced ? $$""",{"key":"/works/OL3W","title":"Lost Tale","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":{{DateTime.UtcNow.Year}},"edition_count":3},{"key":"/works/OL4W","title":"Old Letters","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1950,"edition_count":3}""" : "")}}]}
                    """,
                "/search.json" when request.RequestUri.Query.Contains("series_name%3A%22Middle-earth", StringComparison.Ordinal) => """
                    {"docs":[{"key":"/works/OL22W","title":"Return","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1955,"edition_count":9,"series_name":["Middle-earth"],"series_position":["10"]},
                             {"key":"/works/OL21W","title":"The Two Towers","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1954,"edition_count":9,"series_name":["Middle-earth"],"series_position":["2.5"]},
                             {"key":"/works/OL20W","title":"the hobbit: or there and back again","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1937,"edition_count":9,"series_name":["Middle-earth"],"series_position":["1"]}]}
                    """,
                "/search.json" when request.RequestUri.Query.Contains("series_name%3A", StringComparison.Ordinal) => """{"docs":[]}""",
                "/api/v1/author" when Key(request) => """[{"id":1,"authorName":"J.R.R. Tolkien","monitored":true,"monitorNewItems":"all"},{"id":2,"authorName":"Not Followed","monitored":false}]""",
                "/api/v1/book" when Key(request) => """
                    [{"authorId":1,"title":"The Hobbit (The Lord of the Rings, #0)","monitored":true,"statistics":{"bookFileCount":0}},
                     {"authorId":1,"title":"Unknown Tale","monitored":true,"statistics":{"bookFileCount":0}},
                     {"authorId":1,"title":"Has File","monitored":true,"statistics":{"bookFileCount":1}},
                     {"authorId":1,"title":"Not Wanted","monitored":false}]
                    """,
                "/api/v1/author" => "unauthorized",
                "/1.0/catalog/products/B0099RKRTO" => """{"product":{"asin":"B0099RKRTO","title":"The Hobbit","authors":[{"name":"J. R. R. Tolkien"}],"narrators":[{"name":"Rob Inglis"}],"runtime_length_min":668}}""",
                "/1.0/catalog/products" => """{"products":[{"asin":"B0099RKRTO","title":"The Hobbit","authors":[{"name":"J. R. R. Tolkien"}]}]}""",
                "/works/OL2W.json" => """{"title":"The Silmarillion","authors":[{"author":{"key":"/authors/OL1A"}}],"first_publish_date":"1977"}""",
                "/works/OL9W.json" => """{"key":"/works/OL9W","type":{"key":"/type/redirect"},"location":"/works/OL1W"}""",
                "/works/OL3W.json" => """{"title":"Lost Tale","authors":[{"author":{"key":"/authors/OL1A"}}]}""",
                "/search.json" => """{"numFound":1,"docs":[{"key":"/works/OL1W","title":"The Hobbit","author_name":["J. R. R. Tolkien"],"author_key":["OL1A"],"first_publish_year":1937}]}""",
                "/works/OL1W.json" => """{"key":"/works/OL1W","title":"The Hobbit","description":"There and back again.","authors":[{"author":{"key":"/authors/OL1A"}}],"first_publish_date":"1937"}""",
                "/authors/OL1A.json" => """{"name":"J. R. R. Tolkien"}""",
                "/works/OL1W/editions.json" => """{"entries":[{"isbn_13":["9780261103344"],"languages":[{"key":"/languages/eng"}]}]}""",
                _ => null,
            };
            return Task.FromResult(json is null or "unauthorized"
                ? new HttpResponseMessage(json is null ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }

        private static bool Key(HttpRequestMessage request) => request.Headers.TryGetValues("X-Api-Key", out var key) && key.Single() == "readarr-key";
    }
}
