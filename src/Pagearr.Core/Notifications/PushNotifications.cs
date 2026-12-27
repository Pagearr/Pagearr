using System.Net.Http.Headers;
using System.Net.Http.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

/// <summary>A service that takes one JSON request per message.</summary>
public abstract class HttpNotification<TSettings>(IHttpClientFactory http) : Provider<TSettings>, INotification
    where TSettings : NotificationSettingsBase, new()
{
    public override ProviderKind Kind => ProviderKind.Notification;

    public Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken) =>
        SendAsync((TSettings)settings, message, cancellationToken);

    protected override async Task<string?> TestAsync(TSettings settings, CancellationToken cancellationToken)
    {
        await SendAsync(settings, new NotificationMessage(NotificationEvent.Import, "Test from Pagearr", "If you can read this, notifications work."), cancellationToken);
        return null;
    }

    /// <summary>Null when the service has nothing to do for this event.</summary>
    protected abstract HttpRequestMessage? Request(TSettings settings, NotificationMessage message);

    protected static bool IsProblem(NotificationEvent e) =>
        e is NotificationEvent.DownloadFailed or NotificationEvent.ImportFailed or NotificationEvent.HealthIssue or NotificationEvent.ManualInteraction;

    protected static bool FilesChanged(NotificationEvent e) =>
        e is NotificationEvent.Import or NotificationEvent.Rename or NotificationEvent.Deleted;

    protected static HttpRequestMessage Form(string url, Dictionary<string, string> fields) =>
        new(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };

    protected static HttpRequestMessage Post(string url, object? body, string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (!string.IsNullOrWhiteSpace(bearer))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return request;
    }

    private async Task SendAsync(TSettings settings, NotificationMessage message, CancellationToken cancellationToken)
    {
        using var request = Request(settings, message);
        if (request is null)
        {
            return;
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (NotificationHttp.Description(body, "errorMessage") is { Length: > 0 } refused)
        {
            throw new HttpRequestException($"{DisplayName}: {refused}"); // Join says no with HTTP 200
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = NotificationHttp.Description(body, "error") ?? NotificationHttp.Description(body, "errorDescription");
            throw new HttpRequestException($"{DisplayName} returned {(int)response.StatusCode}{(detail is null ? "" : ": " + detail)}");
        }
    }
}

public sealed class NtfySettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true)]
    public string ServerUrl { get; set; } = "https://ntfy.sh";

    [Field(1, "Topic", Required = true, HelpText = "Anyone who knows the topic on a public server can read it, so pick one that is hard to guess.")]
    public string Topic { get; set; } = string.Empty;

    [Field(2, "Access Token", Type = FieldType.Password)]
    public string? AccessToken { get; set; }
}

public sealed class Ntfy(IHttpClientFactory http) : HttpNotification<NtfySettings>(http)
{
    public override string DisplayName => "ntfy";

    public override string? InfoLink => "https://ntfy.sh";

    // JSON goes to the server's root, not to the topic's address.
    protected override HttpRequestMessage Request(NtfySettings settings, NotificationMessage message) =>
        Post(settings.ServerUrl.TrimEnd('/') + "/", new { topic = settings.Topic, title = message.Title, message = message.Body, priority = IsProblem(message.Event) ? 4 : 3 }, settings.AccessToken);
}

public sealed class GotifySettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true)]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "App Token", Type = FieldType.Password, Required = true)]
    public string AppToken { get; set; } = string.Empty;
}

public sealed class Gotify(IHttpClientFactory http) : HttpNotification<GotifySettings>(http)
{
    public override string DisplayName => "Gotify";

    public override string? InfoLink => "https://gotify.net";

    protected override HttpRequestMessage Request(GotifySettings settings, NotificationMessage message)
    {
        var request = Post(settings.ServerUrl.TrimEnd('/') + "/message", new { title = message.Title, message = message.Body, priority = IsProblem(message.Event) ? 8 : 5 });
        request.Headers.Add("X-Gotify-Key", settings.AppToken);
        return request;
    }
}

public sealed class PushoverSettings : NotificationSettingsBase
{
    [Field(0, "API Token", Type = FieldType.Password, Required = true)]
    public string ApiToken { get; set; } = string.Empty;

    [Field(1, "User Key", Type = FieldType.Password, Required = true)]
    public string UserKey { get; set; } = string.Empty;

    [Field(2, "Devices", HelpText = "Device names separated by commas; blank sends to all.")]
    public string? Devices { get; set; }
}

public sealed class Pushover(IHttpClientFactory http) : HttpNotification<PushoverSettings>(http)
{
    public override string DisplayName => "Pushover";

    public override string? InfoLink => "https://pushover.net";

    protected override HttpRequestMessage Request(PushoverSettings settings, NotificationMessage message) =>
        Post("https://api.pushover.net/1/messages.json", new
        {
            token = settings.ApiToken,
            user = settings.UserKey,
            device = string.IsNullOrWhiteSpace(settings.Devices) ? null : settings.Devices,
            title = message.Title,
            message = message.Body,
            priority = IsProblem(message.Event) ? 1 : 0,
        });
}

public sealed class SlackSettings : NotificationSettingsBase
{
    [Field(0, "Webhook URL", Type = FieldType.Password, Required = true, HelpText = "Incoming webhook. Mattermost and other compatible services work too.")]
    public string WebHookUrl { get; set; } = string.Empty;

    public override IEnumerable<(string Field, string Message)> Validate()
    {
        if (!Uri.TryCreate(WebHookUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            yield return ("webHookUrl", "Must be a full http:// or https:// address.");
        }
    }
}

public sealed class Slack(IHttpClientFactory http) : HttpNotification<SlackSettings>(http)
{
    public override string DisplayName => "Slack";

    public override string? InfoLink => "https://api.slack.com/messaging/webhooks";

    protected override HttpRequestMessage Request(SlackSettings settings, NotificationMessage message) =>
        Post(settings.WebHookUrl, new { text = $"*{Escape(message.Title)}*\n{Escape(message.Body)}" });

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}

public sealed class AppriseSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true, HelpText = "Address of your Apprise API server.")]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "Configuration Key", Required = true)]
    public string ConfigurationKey { get; set; } = string.Empty;

    [Field(2, "Apprise Tags", HelpText = "Only notify services with these Apprise tags.")]
    public string? AppriseTags { get; set; }
}

public sealed class Apprise(IHttpClientFactory http) : HttpNotification<AppriseSettings>(http)
{
    public override string DisplayName => "Apprise";

    public override string? InfoLink => "https://github.com/caronc/apprise-api";

    protected override HttpRequestMessage Request(AppriseSettings settings, NotificationMessage message)
    {
        var body = new Dictionary<string, string>
        {
            ["title"] = message.Title,
            ["body"] = message.Body,
            ["type"] = IsProblem(message.Event) ? "warning" : "info",
        };
        if (!string.IsNullOrWhiteSpace(settings.AppriseTags))
        {
            body["tag"] = settings.AppriseTags;
        }

        return Post($"{settings.ServerUrl.TrimEnd('/')}/notify/{Uri.EscapeDataString(settings.ConfigurationKey)}", body);
    }
}

public sealed class AudiobookshelfSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true)]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "API Token", Type = FieldType.Password, Required = true, HelpText = "Token of an admin user.")]
    public string ApiToken { get; set; } = string.Empty;

    [Field(2, "Library ID", Required = true, HelpText = "The last part of the address when the library is open in Audiobookshelf.")]
    public string LibraryId { get; set; } = string.Empty;
}

/// <summary>Not a message: tells Audiobookshelf to scan its library when files changed, as Sonarr does with Plex and Emby.</summary>
public sealed class Audiobookshelf(IHttpClientFactory http) : HttpNotification<AudiobookshelfSettings>(http)
{
    public override string DisplayName => "Audiobookshelf";

    public override string? InfoLink => "https://www.audiobookshelf.org";

    protected override HttpRequestMessage? Request(AudiobookshelfSettings settings, NotificationMessage message) =>
        FilesChanged(message.Event)
            ? Post($"{settings.ServerUrl.TrimEnd('/')}/api/libraries/{Uri.EscapeDataString(settings.LibraryId)}/scan", null, settings.ApiToken)
            : null;
}
