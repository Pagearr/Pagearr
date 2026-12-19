using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

public sealed class WebhookSettings : NotificationSettingsBase
{
    [Field(0, "URL", Type = FieldType.Url, Required = true)]
    public string Url { get; set; } = string.Empty;

    [Field(1, "Method", Type = FieldType.Select, SelectOptions = ["POST:POST", "PUT:PUT"])]
    public string Method { get; set; } = "POST";

    [Field(2, "Username", HelpText = "Enables Basic authentication when set.")]
    public string? Username { get; set; }

    [Field(3, "Password", Type = FieldType.Password)]
    public string? Password { get; set; }
}

public sealed class Webhook(IHttpClientFactory http) : Provider<WebhookSettings>, INotification
{
    public override ProviderKind Kind => ProviderKind.Notification;

    public override string DisplayName => "Webhook";

    public Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken) =>
        SendAsync((WebhookSettings)settings, EventType(message.Event), message, cancellationToken);

    protected override async Task<string?> TestAsync(WebhookSettings settings, CancellationToken cancellationToken)
    {
        await SendAsync(settings, "test", new NotificationMessage(NotificationEvent.Grab, "Test from Pagearr", "If you can read this, notifications work."), cancellationToken);
        return null;
    }

    private static string EventType(NotificationEvent e) => e switch
    {
        NotificationEvent.Grab => "grab",
        NotificationEvent.Import => "import",
        NotificationEvent.DownloadFailed => "downloadFailed",
        NotificationEvent.HealthIssue => "healthIssue",
        NotificationEvent.ImportFailed => "importFailed",
        _ => "added",
    };

    private async Task SendAsync(WebhookSettings settings, string eventType, NotificationMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            settings.Method.Equals("PUT", StringComparison.OrdinalIgnoreCase) ? HttpMethod.Put : HttpMethod.Post, settings.Url)
        {
            Content = JsonContent.Create(new
            {
                eventType,
                title = message.Title,
                message = message.Body,
                instanceName = "Pagearr",
                date = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            }),
        };
        if (!string.IsNullOrEmpty(settings.Username))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.Username}:{settings.Password}")));
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Webhook returned {(int)response.StatusCode}");
        }
    }
}
