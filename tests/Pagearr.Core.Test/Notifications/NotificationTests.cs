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
        await new Webhook(fake).SendAsync(settings, new NotificationMessage(NotificationEvent.DownloadFailed, "T", "M"), default);

        var request = fake.Requests[0];
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
        Assert.That(request.Headers.Authorization!.Parameter, Is.EqualTo(Convert.ToBase64String("u:p"u8.ToArray())));
        var body = JsonNode.Parse(fake.Bodies[0])!;
        Assert.That((string?)body["eventType"], Is.EqualTo("downloadFailed"));
        Assert.That((string?)body["message"], Is.EqualTo("M"));
    }

    [Test]
    public async Task Webhook_test_sends_test_event()
    {
        var fake = new Fake();
        Assert.That(await ((IProvider)new Webhook(fake)).TestAsync(new WebhookSettings { Url = "https://example.com/h" }, default), Is.Null);
        Assert.That((string?)JsonNode.Parse(fake.Bodies[0])!["eventType"], Is.EqualTo("test"));
    }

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
