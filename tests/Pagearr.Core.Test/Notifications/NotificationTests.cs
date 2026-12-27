using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Pagearr.Core.Notifications;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test.Notifications;

public class NotificationTests
{
    private const string DiscordUrl = "https://discord.com/api/webhooks/1/abc";

    [Test]
    public async Task Discord_sends_embed_with_title_and_color()
    {
        var fake = new Fake();
        await new Discord(fake).SendAsync(new DiscordSettings { WebHookUrl = DiscordUrl }, new NotificationMessage(NotificationEvent.Import, "Done", "Body"), default);

        var embed = JsonNode.Parse(fake.Bodies[0])!["embeds"]![0]!;
        Assert.That(fake.Requests[0].RequestUri!.ToString(), Is.EqualTo(DiscordUrl));
        Assert.That((string?)embed["title"], Is.EqualTo("Done"));
        Assert.That((int?)embed["color"], Is.EqualTo(0x27C24C));
    }

    [TestCase("https://discord.com/api/webhooks/1/a", 0)]
    [TestCase("https://discordapp.com/api/webhooks/1/a", 0)]
    [TestCase("https://example.com/api/webhooks/1/a", 1)]
    public void Discord_validates_url(string url, int errors) =>
        Assert.That(new DiscordSettings { WebHookUrl = url }.Validate().Count(), Is.EqualTo(errors));

    [Test]
    public async Task Webhook_uses_basic_auth_and_event_type()
    {
        var fake = new Fake();
        var settings = new WebhookSettings { Url = "https://example.com/hook", Method = "PUT", Username = "u", Password = "p" };
        await new Webhook(fake).SendAsync(settings, new NotificationMessage(NotificationEvent.DownloadFailed, "T", "M", new Core.Books.Book { Id = 5, Title = "Dune", ForeignId = "x:1", MediaType = Common.MediaType.Audiobook, Tags = "a,b" }), default);

        var request = fake.Requests[0];
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
        Assert.That(request.Headers.Authorization!.Parameter, Is.EqualTo(Convert.ToBase64String("u:p"u8.ToArray())));
        var body = JsonNode.Parse(fake.Bodies[0])!;
        Assert.That((string?)body["eventType"], Is.EqualTo("downloadFailed"));
        Assert.That((string?)body["message"], Is.EqualTo("M"));
        Assert.That(((int?)body["book"]!["id"], (string?)body["book"]!["mediaType"], body["book"]!["tags"]!.AsArray().Count), Is.EqualTo((5, "audiobook", 2)));
    }

    [Test]
    public async Task Webhook_test_sends_test_event()
    {
        var fake = new Fake();
        Assert.That(await ((IProvider)new Webhook(fake)).TestAsync(new WebhookSettings { Url = "https://example.com/h" }, default), Is.Null);
        Assert.That((string?)JsonNode.Parse(fake.Bodies[0])!["eventType"], Is.EqualTo("test"));
    }

    [Test]
    public async Task Push_services_get_what_their_api_expects()
    {
        var fake = new Fake();
        var problem = new NotificationMessage(NotificationEvent.DownloadFailed, "T", "a<b");
        await new Ntfy(fake).SendAsync(new NtfySettings { ServerUrl = "https://ntfy.test/", Topic = "books", AccessToken = "tk" }, problem, default);
        await new Gotify(fake).SendAsync(new GotifySettings { ServerUrl = "https://gotify.test", AppToken = "app" }, problem, default);
        await new Pushover(fake).SendAsync(new PushoverSettings { ApiToken = "t", UserKey = "u" }, problem, default);
        await new Slack(fake).SendAsync(new SlackSettings { WebHookUrl = "https://hooks.test/x" }, problem, default);
        await new Apprise(fake).SendAsync(new AppriseSettings { ServerUrl = "https://apprise.test", ConfigurationKey = "key" }, problem, default);

        Assert.That(fake.Requests.Select(r => r.RequestUri!.ToString()), Is.EqualTo(new[]
        {
            "https://ntfy.test/", "https://gotify.test/message", "https://api.pushover.net/1/messages.json", "https://hooks.test/x", "https://apprise.test/notify/key",
        }));
        Assert.That(fake.Requests[0].Headers.Authorization!.ToString(), Is.EqualTo("Bearer tk"));
        Assert.That((string?)JsonNode.Parse(fake.Bodies[0])!["topic"], Is.EqualTo("books"));
        Assert.That(fake.Requests[1].Headers.GetValues("X-Gotify-Key"), Is.EqualTo(new[] { "app" }));
        Assert.That((string?)JsonNode.Parse(fake.Bodies[2])!["user"], Is.EqualTo("u"));
        Assert.That((string?)JsonNode.Parse(fake.Bodies[3])!["text"], Is.EqualTo("*T*\na&lt;b"));
        Assert.That((string?)JsonNode.Parse(fake.Bodies[4])!["type"], Is.EqualTo("warning"));
    }

    [Test]
    public async Task Audiobookshelf_scans_only_when_files_changed()
    {
        var fake = new Fake();
        var settings = new AudiobookshelfSettings { ServerUrl = "https://abs.test", ApiToken = "t", LibraryId = "lib" };
        await new Audiobookshelf(fake).SendAsync(settings, new NotificationMessage(NotificationEvent.Grab, "T", "B"), default);
        Assert.That(fake.Requests, Is.Empty);
        await new Audiobookshelf(fake).SendAsync(settings, new NotificationMessage(NotificationEvent.Import, "T", "B"), default);
        Assert.That(fake.Requests.Single().RequestUri!.ToString(), Is.EqualTo("https://abs.test/api/libraries/lib/scan"));
    }

    [TestCase("a@b.no", 587, "c@d.no, e@f.no", 0)]
    [TestCase("a@b.no", 465, "c@d.no", 1)]
    [TestCase("nope", 587, "c@d.no, nope", 2)]
    public void Email_validates(string from, int port, string to, int errors) =>
        Assert.That(new EmailSettings { Server = "s", From = from, Port = port, To = to }.Validate().Count(), Is.EqualTo(errors));

    [Test]
    public async Task Telegram_escapes_html()
    {
        var fake = new Fake();
        await new Telegram(fake).SendAsync(new TelegramSettings { BotToken = "123:SECRET", ChatId = "42" }, new NotificationMessage(NotificationEvent.Grab, "A<b>", "x & y"), default);

        Assert.That(fake.Requests[0].RequestUri!.AbsolutePath, Is.EqualTo("/bot123:SECRET/sendMessage"));
        Assert.That((string?)JsonNode.Parse(fake.Bodies[0])!["text"], Is.EqualTo("<b>A&lt;b&gt;</b>\nx &amp; y"));
    }

    [Test]
    public void Telegram_error_has_description_but_no_token()
    {
        var fake = new Fake(HttpStatusCode.Unauthorized, """{"ok":false,"description":"Unauthorized"}""");
        var ex = Assert.ThrowsAsync<HttpRequestException>(() =>
            new Telegram(fake).SendAsync(new TelegramSettings { BotToken = "123:SECRET", ChatId = "42" }, new NotificationMessage(NotificationEvent.Grab, "T", "B"), default));

        Assert.That(ex!.Message, Is.EqualTo("Telegram: Unauthorized"));
        Assert.That(ex.Message, Does.Not.Contain("SECRET"));
    }

    [Test]
    public async Task More_services_get_what_their_api_expects()
    {
        var fake = new Fake();
        var import = new NotificationMessage(NotificationEvent.Import, "T", "a b");
        await new Pushbullet(fake).SendAsync(new PushbulletSettings { ApiKey = "k" }, import, default);
        await new Prowl(fake).SendAsync(new ProwlSettings { ApiKey = "k" }, import, default);
        await new Pushcut(fake).SendAsync(new PushcutSettings { ApiKey = "k", NotificationName = "My books" }, import, default);
        await new Simplepush(fake).SendAsync(new SimplepushSettings { Key = "k" }, import, default);
        await new Join(fake).SendAsync(new JoinSettings { ApiKey = "k" }, import, default);
        await new Signal(fake).SendAsync(new SignalSettings { ServerUrl = "http://signal:8080/", SenderNumber = "+471", Recipients = "+472, +473" }, import, default);
        await new Jellyfin(fake).SendAsync(new JellyfinSettings { ServerUrl = "http://jf/", ApiKey = "k" }, import, default);
        await new Plex(fake).SendAsync(new PlexSettings { ServerUrl = "http://plex", AuthToken = "k", SectionId = "3" }, import, default);
        await new Kavita(fake).SendAsync(new KavitaSettings { ServerUrl = "http://kavita", ApiKey = "k", LibraryId = "2" }, import, default);
        await new Plex(fake).SendAsync(new PlexSettings { ServerUrl = "http://plex", AuthToken = "k", SectionId = "3" }, import with { Event = NotificationEvent.Grab }, default);

        Assert.That(fake.Requests.Select(r => r.RequestUri!.AbsoluteUri), Is.EqualTo(new[]
        {
            "https://api.pushbullet.com/v2/pushes", "https://api.prowlapp.com/publicapi/add", "https://api.pushcut.io/v1/notifications/My%20books", "https://api.simplepush.io/send",
            "https://joinjoaomgcd.appspot.com/_ah/api/messaging/v1/sendPush?deviceId=group.all&apikey=k&title=T&text=a%20b&priority=0", "http://signal:8080/v2/send",
            "http://jf/Library/Refresh", "http://plex/library/sections/3/refresh", "http://kavita/api/Library/scan?libraryId=2",
        }), "and nothing for a grab");
        Assert.That(fake.Bodies[1], Is.EqualTo("apikey=k&application=Pagearr&event=T&description=a+b&priority=0"));
        Assert.That(JsonNode.Parse(fake.Bodies[5])!["recipients"]!.AsArray().Select(r => (string?)r), Is.EqualTo(new[] { "+472", "+473" }));
        Assert.That(fake.Requests[6].Headers.GetValues("Authorization").Single(), Is.EqualTo("MediaBrowser Token=\"k\""));
        Assert.ThrowsAsync<HttpRequestException>(() => new Join(new Fake(response: """{"success":false,"errorMessage":"wrong key"}""")).SendAsync(new JoinSettings { ApiKey = "k" }, import, default));
    }

    private sealed class Fake(HttpStatusCode status = HttpStatusCode.OK, string response = "{}") : HttpMessageHandler, IHttpClientFactory
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        public HttpClient CreateClient(string name) => new(this);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
