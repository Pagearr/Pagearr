using System.Net;
using System.Net.Mail;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

public sealed class EmailSettings : NotificationSettingsBase
{
    [Field(0, "Server", Required = true)]
    public string Server { get; set; } = string.Empty;

    [Field(1, "Port", Type = FieldType.Number, HelpText = "587 or 25. Port 465 is not supported.")]
    public int Port { get; set; } = 587;

    [Field(2, "Use Encryption", Type = FieldType.Checkbox, HelpText = "STARTTLS. Only turn it off for a mail server on your own network.")]
    public bool UseEncryption { get; set; } = true;

    [Field(3, "Username")]
    public string? Username { get; set; }

    [Field(4, "Password", Type = FieldType.Password)]
    public string? Password { get; set; }

    [Field(5, "From Address", Required = true)]
    public string From { get; set; } = string.Empty;

    [Field(6, "Recipient Addresses", Required = true, HelpText = "Separate with commas.")]
    public string To { get; set; } = string.Empty;

    public override IEnumerable<(string Field, string Message)> Validate()
    {
        if (Port is < 1 or > 65535 or 465)
        {
            yield return ("port", Port == 465 ? "Port 465 is not supported. Use 587." : "Enter a port from 1 to 65535.");
        }

        if (From.Length > 0 && !MailAddress.TryCreate(From, out _))
        {
            yield return ("from", "Enter a valid e-mail address.");
        }

        if (Recipients().Any(a => !MailAddress.TryCreate(a, out _)))
        {
            yield return ("to", "Enter valid e-mail addresses.");
        }
    }

    internal string[] Recipients() => To.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class Email : Provider<EmailSettings>, INotification
{
    public override ProviderKind Kind => ProviderKind.Notification;

    public override string DisplayName => "Email";

    public Task SendAsync(IProviderSettings settings, NotificationMessage message, CancellationToken cancellationToken) =>
        SendAsync((EmailSettings)settings, message, cancellationToken);

    protected override async Task<string?> TestAsync(EmailSettings settings, CancellationToken cancellationToken)
    {
        await SendAsync(settings, new NotificationMessage(NotificationEvent.Import, "Test from Pagearr", "If you can read this, notifications work."), cancellationToken);
        return null;
    }

    private static async Task SendAsync(EmailSettings settings, NotificationMessage message, CancellationToken cancellationToken)
    {
        // Titles come from indexers: a line break in a subject is refused by MailMessage.
        using var mail = new MailMessage { From = new MailAddress(settings.From, "Pagearr"), Subject = $"Pagearr - {message.Title.ReplaceLineEndings(" ")}", Body = message.Body };
        foreach (var recipient in settings.Recipients())
        {
            mail.To.Add(recipient);
        }

        // ponytail: SmtpClient has no implicit TLS (port 465); switch to MailKit if someone needs it.
        using var client = new SmtpClient(settings.Server, settings.Port) { EnableSsl = settings.UseEncryption };
        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, settings.Password);
        }

        try
        {
            await client.SendMailAsync(mail, cancellationToken);
        }
        catch (SmtpException e)
        {
            throw new HttpRequestException(e.InnerException?.Message ?? e.Message, e);
        }
    }
}
