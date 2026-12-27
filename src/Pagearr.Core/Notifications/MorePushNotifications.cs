using System.Net.Http.Headers;
using System.Text;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

public sealed class PushbulletSettings : NotificationSettingsBase
{
    [Field(0, "Access Token", Type = FieldType.Password, Required = true)]
    public string ApiKey { get; set; } = string.Empty;

    [Field(1, "Channel Tag", HelpText = "Optional. Send to a channel instead of your own devices.")]
    public string? ChannelTag { get; set; }
}

public sealed class Pushbullet(IHttpClientFactory http) : HttpNotification<PushbulletSettings>(http)
{
    public override string DisplayName => "Pushbullet";

    public override string? InfoLink => "https://www.pushbullet.com";

    protected override HttpRequestMessage Request(PushbulletSettings settings, NotificationMessage message)
    {
        var body = new Dictionary<string, string> { ["type"] = "note", ["title"] = message.Title, ["body"] = message.Body };
        if (!string.IsNullOrWhiteSpace(settings.ChannelTag))
        {
            body["channel_tag"] = settings.ChannelTag;
        }

        var request = Post("https://api.pushbullet.com/v2/pushes", body);
        request.Headers.Add("Access-Token", settings.ApiKey);
        return request;
    }
}

public sealed class ProwlSettings : NotificationSettingsBase
{
    [Field(0, "API Key", Type = FieldType.Password, Required = true)]
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class Prowl(IHttpClientFactory http) : HttpNotification<ProwlSettings>(http)
{
    public override string DisplayName => "Prowl";

    public override string? InfoLink => "https://www.prowlapp.com";

    protected override HttpRequestMessage Request(ProwlSettings settings, NotificationMessage message) =>
        Form("https://api.prowlapp.com/publicapi/add", new()
        {
            ["apikey"] = settings.ApiKey,
            ["application"] = "Pagearr",
            ["event"] = message.Title,
            ["description"] = message.Body,
            ["priority"] = IsProblem(message.Event) ? "1" : "0",
        });
}

public sealed class PushcutSettings : NotificationSettingsBase
{
    [Field(0, "Notification Name", Required = true)]
    public string NotificationName { get; set; } = string.Empty;

    [Field(1, "API Key", Type = FieldType.Password, Required = true)]
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class Pushcut(IHttpClientFactory http) : HttpNotification<PushcutSettings>(http)
{
    public override string DisplayName => "Pushcut";

    public override string? InfoLink => "https://www.pushcut.io";

    protected override HttpRequestMessage Request(PushcutSettings settings, NotificationMessage message)
    {
        var request = Post($"https://api.pushcut.io/v1/notifications/{Uri.EscapeDataString(settings.NotificationName)}", new { title = message.Title, text = message.Body, isTimeSensitive = IsProblem(message.Event) });
        request.Headers.Add("API-Key", settings.ApiKey);
        return request;
    }
}

public sealed class SimplepushSettings : NotificationSettingsBase
{
    [Field(0, "Key", Type = FieldType.Password, Required = true)]
    public string Key { get; set; } = string.Empty;

    [Field(1, "Event", HelpText = "Optional. Event that decides ringtone and vibration.")]
    public string? Event { get; set; }
}

public sealed class Simplepush(IHttpClientFactory http) : HttpNotification<SimplepushSettings>(http)
{
    public override string DisplayName => "Simplepush";

    public override string? InfoLink => "https://simplepush.io";

    protected override HttpRequestMessage Request(SimplepushSettings settings, NotificationMessage message) =>
        Form("https://api.simplepush.io/send", new() { ["key"] = settings.Key, ["event"] = settings.Event ?? string.Empty, ["title"] = message.Title, ["msg"] = message.Body });
}

public sealed class JoinSettings : NotificationSettingsBase
{
    [Field(0, "API Key", Type = FieldType.Password, Required = true)]
    public string ApiKey { get; set; } = string.Empty;

    [Field(1, "Device Names", HelpText = "Device names separated by commas; blank sends to all.")]
    public string? DeviceNames { get; set; }
}

public sealed class Join(IHttpClientFactory http) : HttpNotification<JoinSettings>(http)
{
    public override string DisplayName => "Join";

    public override string? InfoLink => "https://joaoapps.com/join/";

    protected override HttpRequestMessage Request(JoinSettings settings, NotificationMessage message)
    {
        var devices = string.IsNullOrWhiteSpace(settings.DeviceNames) ? "deviceId=group.all" : "deviceNames=" + Uri.EscapeDataString(settings.DeviceNames);
        return new(HttpMethod.Get, "https://joinjoaomgcd.appspot.com/_ah/api/messaging/v1/sendPush"
            + $"?{devices}&apikey={Uri.EscapeDataString(settings.ApiKey)}&title={Uri.EscapeDataString(message.Title)}&text={Uri.EscapeDataString(message.Body)}&priority={(IsProblem(message.Event) ? 1 : 0)}");
    }
}

public sealed class SignalSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true, HelpText = "Address of your signal-cli-rest-api server.")]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "Sender Number", Required = true, HelpText = "Number registered in signal-cli, with country code.")]
    public string SenderNumber { get; set; } = string.Empty;

    [Field(2, "Recipients", Required = true, HelpText = "Phone numbers or group ids, separated by commas.")]
    public string Recipients { get; set; } = string.Empty;

    [Field(3, "Username")]
    public string? Username { get; set; }

    [Field(4, "Password", Type = FieldType.Password)]
    public string? Password { get; set; }
}

public sealed class Signal(IHttpClientFactory http) : HttpNotification<SignalSettings>(http)
{
    public override string DisplayName => "Signal";

    public override string? InfoLink => "https://github.com/bbernhard/signal-cli-rest-api";

    protected override HttpRequestMessage Request(SignalSettings settings, NotificationMessage message)
    {
        var request = Post(settings.ServerUrl.TrimEnd('/') + "/v2/send", new
        {
            message = $"{message.Title}\n{message.Body}",
            number = settings.SenderNumber.Trim(),
            recipients = settings.Recipients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        });
        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.Username}:{settings.Password}")));
        }

        return request;
    }
}
