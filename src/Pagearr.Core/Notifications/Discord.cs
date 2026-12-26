using System.Globalization;
using System.Net.Http.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

public sealed class DiscordSettings : NotificationSettingsBase
{
    [Field(0, "Webhook URL", Type = FieldType.Url, Required = true, HelpText = "Server settings > Integrations > Webhooks.")]
    public string WebHookUrl { get; set; } = string.Empty;

    [Field(1, "Username")]
    public string Username { get; set; } = "Pagearr";

    [Field(2, "Avatar URL", Type = FieldType.Url, Advanced = true)]
    public string? AvatarUrl { get; set; }

    public override IEnumerable<(string Field, string Message)> Validate()
    {
        if (!WebHookUrl.StartsWith("https://discord.com/api/webhooks/", StringComparison.OrdinalIgnoreCase)
            && !WebHookUrl.StartsWith("https://discordapp.com/api/webhooks/", StringComparison.OrdinalIgnoreCase))
        {
            yield return ("webHookUrl", "Must be a Discord webhook URL (https://discord.com/api/webhooks/...).");
        }
    }
}

public sealed class Discord(IHttpClientFactory http) : Provider<DiscordSettings>, INotification
{
    public override ProviderKind Kind => ProviderKind.Notification;

    public override string DisplayName => "Discord";

    public override string? InfoLink => "https://support.discord.com/hc/en-us/articles/228383668";

    public Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken) =>
        SendAsync((DiscordSettings)settings, message, cancellationToken);

    protected override async Task<string?> TestAsync(DiscordSettings settings, CancellationToken cancellationToken)
    {
        await SendAsync(settings, new NotificationMessage(NotificationEvent.Grab, "Test from Pagearr", "If you can read this, notifications work."), cancellationToken);
        return null;
    }

    private static int Color(NotificationEvent e) => e switch
    {
        NotificationEvent.Grab => 0x7C3AED,
        NotificationEvent.Import or NotificationEvent.HealthRestored => 0x27C24C,
        NotificationEvent.DownloadFailed or NotificationEvent.ImportFailed => 0xF05050,
        NotificationEvent.HealthIssue or NotificationEvent.ManualInteraction => 0xFF902B,
        _ => 0x5D9CEC,
    };

    private async Task SendAsync(DiscordSettings settings, NotificationMessage message, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["username"] = settings.Username,
            ["embeds"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["title"] = message.Title,
                    ["description"] = message.Body,
                    ["color"] = Color(message.Event),
                    ["timestamp"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(settings.AvatarUrl))
        {
            payload["avatar_url"] = settings.AvatarUrl;
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).PostAsJsonAsync(settings.WebHookUrl, payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = NotificationHttp.Description(await response.Content.ReadAsStringAsync(cancellationToken), "message");
            throw new HttpRequestException($"Discord returned {(int)response.StatusCode}{(detail is null ? "" : ": " + detail)}");
        }
    }
}
