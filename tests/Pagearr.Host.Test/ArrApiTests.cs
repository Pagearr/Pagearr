using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Pagearr.Core.Podcasts;
using Pagearr.Host.Api;

namespace Pagearr.Host.Test;

public class ArrApiTests
{
    /// <summary>The calls an indexer manager makes when it adds, compares, changes and removes an indexer.</summary>
    [Test]
    public async Task Indexer_manager_can_sync_an_indexer_with_the_api_key()
    {
        await using var factory = new PagearrFactory();
        using var user = await PodcastTests.SignedIn(factory);
        var key = (await user.GetFromJsonAsync<JsonElement>("/api/v1/config/host")).GetProperty("apiKey").GetString();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });

        Assert.That((await client.GetAsync("/arr/api/v1/system/status")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/arr/api/v1/system/status")).GetProperty("version").GetString(), Does.Match(@"^\d+\.\d+\.\d+"));

        var schema = (await client.GetFromJsonAsync<JsonElement>("/arr/api/v1/indexer/schema")).EnumerateArray()
            .Single(s => s.GetProperty("implementation").GetString() == "Torznab");
        Assert.That(schema.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("name").GetString()),
            Is.SupersetOf(new[] { "baseUrl", "apiPath", "apiKey", "categories", "minimumSeeders", "seedCriteria.seedRatio", "seedCriteria.seedTime" }));

        object Indexer(int id, string name, double ratio) => new
        {
            id,
            name,
            enableRss = true,
            enableAutomaticSearch = true,
            enableInteractiveSearch = false,
            priority = 10,
            implementation = "Torznab",
            configContract = "TorznabSettings",
            tags = Array.Empty<int>(),
            fields = new object[]
            {
                new { name = "baseUrl", value = "http://manager:9696/4/" },
                new { name = "apiPath", value = "/api" },
                new { name = "apiKey", value = id == 0 ? "secret" : "********" },
                new { name = "categories", value = new[] { 3030, 7000, 7020 } },
                new { name = "minimumSeeders", value = 2 },
                new { name = "seedCriteria.seedRatio", value = ratio },
                new { name = "seedCriteria.seedTime" },
                new { name = "notKnownHere", value = true },
            },
        };

        var created = await client.PostAsJsonAsync("/arr/api/v1/indexer", Indexer(0, "Books (Manager)", 1));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), await created.Content.ReadAsStringAsync());
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var changed = await client.PutAsJsonAsync($"/arr/api/v1/indexer/{id}?forceSave=true", Indexer(id, "Books (Manager)", 1.5));
        Assert.That(changed.IsSuccessStatusCode, Is.True, await changed.Content.ReadAsStringAsync());

        var remote = await client.GetFromJsonAsync<JsonElement>($"/arr/api/v1/indexer/{id}");
        var fields = remote.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("value"));
        Assert.Multiple(() =>
        {
            Assert.That(remote.GetProperty("enableInteractiveSearch").GetBoolean(), Is.False);
            Assert.That(remote.GetProperty("priority").GetInt32(), Is.EqualTo(10));
            Assert.That(fields["categories"].EnumerateArray().Select(c => c.GetInt32()), Is.EqualTo(new[] { 3030, 7000, 7020 }));
            Assert.That(fields["seedCriteria.seedRatio"].GetDouble(), Is.EqualTo(1.5));
            Assert.That(fields["apiKey"].GetString(), Is.EqualTo("********"));
        });

        // Books and audiobooks have their own categories in Pagearr.
        var own = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/indexer/{id}")).GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f.GetProperty("value"));
        Assert.That(own["categories"].GetString(), Is.EqualTo("7000,7020"));
        Assert.That(own["audiobookCategories"].GetString(), Is.EqualTo("3030"));

        var duplicate = await client.PostAsJsonAsync("/arr/api/v1/indexer", Indexer(0, "Books (Manager)", 1));
        Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await duplicate.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("errorMessage").GetString(), Does.Contain("already in use"));

        Assert.That((await client.DeleteAsync($"/arr/api/v1/indexer/{id}")).IsSuccessStatusCode, Is.True);
        Assert.That((await client.GetAsync($"/arr/api/v1/indexer/{id}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Dashboard_calls_answer_and_other_sites_cannot_write()
    {
        await using var factory = new PagearrFactory();
        using var client = await PodcastTests.SignedIn(factory);
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/arr/api/v1/wanted/missing?page=1&pageSize=1")).GetProperty("totalRecords").GetInt32(), Is.Zero);
        Assert.That((await client.GetFromJsonAsync<JsonElement>("/arr/api/v1/queue/status")).GetProperty("totalCount").GetInt32(), Is.Zero);
        foreach (var path in new[] { "book", "tag", "rootfolder", "qualityprofile", "health", "calendar?start=2026-01-01&end=2026-02-01" })
        {
            Assert.That((await client.GetFromJsonAsync<JsonElement>("/arr/api/v1/" + path)).ValueKind, Is.EqualTo(JsonValueKind.Array), path);
        }

        var feed = await client.GetAsync("/feed/v1/calendar/pagearr.ics");
        Assert.That(feed.Content.Headers.ContentType!.MediaType, Is.EqualTo("text/calendar"));

        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/arr/api/v1/indexer") { Content = JsonContent.Create(new { name = "x" }) };
        crossSite.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.That((await client.SendAsync(crossSite)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public void Calendar_escapes_text_and_folds_long_lines()
    {
        var episode = new Episode { Id = 7, PodcastId = 1, Title = "Æ, b; c " + new string('ø', 60), PublishDate = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), DurationSeconds = 60 };
        var text = CalendarFeed.Build([new Core.Books.Book { Id = 3, AuthorName = "A", Title = "B", ReleaseDate = "2027-01-05" }], [episode], new Dictionary<int, string> { [1] = "Pod" });
        Assert.That(text, Does.Contain("DTSTART;VALUE=DATE:20270105\r\n").And.Contain("DTSTART:20260102T030405Z\r\n").And.Contain("DTEND:20260102T030505Z").And.Contain(@"SUMMARY:Pod - Æ\, b\; c"));
        Assert.That(text.Split("\r\n").Max(l => System.Text.Encoding.UTF8.GetByteCount(l)), Is.LessThanOrEqualTo(75));
    }
}
