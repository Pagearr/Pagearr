using System.Net;
using System.Net.Http.Json;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

public sealed class TelegramSettings : NotificationSettingsBase
{
    [Field(0, "Bot token", Type = FieldType.Password, Required = true)]
    public string BotToken { get; set; } = string.Empty;

    [Field(1, "Chat ID", Required = true, HelpText = "User, group or channel id")]
    public string ChatId { get; set; } = string.Empty;

    [Field(2, "Send silently", Type = FieldType.Checkbox, HelpText = "Delivers without a notification sound.")]
    public bool SendSilently { get; set; }
}

public sealed class Telegram(IHttpClientFactory http) : Provider<TelegramSettings>, INotification
{
    public override ProviderKind Kind => ProviderKind.Notification;

    public override string DisplayName => "Telegram";

    public override string? InfoLink => "https://core.telegram.org/bots#how-do-i-create-a-bot";

    public Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken) =>
        SendAsync((TelegramSettings)settings, message, cancellationToken);

    protected override async Task<string?> TestAsync(TelegramSettings settings, CancellationToken cancellationToken)
    {
        await SendAsync(settings, new NotificationMessage(NotificationEvent.Grab, "Test from Pagearr", "If you can read this, notifications work."), cancellationToken);
        return null;
    }

    private async Task SendAsync(TelegramSettings settings, NotificationMessage message, CancellationToken cancellationToken)
    {
        var payload = new
        {
            chat_id = settings.ChatId,
            text = $"<b>{WebUtility.HtmlEncode(message.Title)}</b>\n{WebUtility.HtmlEncode(message.Body)}",
            parse_mode = "HTML",
            disable_notification = settings.SendSilently,
        };
        using var response = await http.CreateClient(ProviderHttp.ClientName)
            .PostAsJsonAsync($"https://api.telegram.org/bot{settings.BotToken}/sendMessage", payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = NotificationHttp.Description(await response.Content.ReadAsStringAsync(cancellationToken), "description");
            throw new HttpRequestException($"Telegram: {detail ?? "HTTP " + (int)response.StatusCode}");
        }
    }
}
