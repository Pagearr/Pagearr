using Pagearr.Core.Providers;

namespace Pagearr.Core.Notifications;

// Not messages: these tell a server to look for changed files, as Sonarr does.

public sealed class JellyfinSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true)]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "API Key", Type = FieldType.Password, Required = true, HelpText = "Created in the server's dashboard under API Keys.")]
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class Jellyfin(IHttpClientFactory http) : HttpNotification<JellyfinSettings>(http)
{
    public override string DisplayName => "Jellyfin / Emby";

    public override string? InfoLink => "https://jellyfin.org";

    protected override HttpRequestMessage? Request(JellyfinSettings settings, NotificationMessage message)
    {
        if (!FilesChanged(message.Event))
        {
            return null;
        }

        var request = Post(settings.ServerUrl.TrimEnd('/') + "/Library/Refresh", null);
        // Jellyfin reads the first, Emby the second.
        request.Headers.TryAddWithoutValidation("Authorization", $"MediaBrowser Token=\"{settings.ApiKey}\"");
        request.Headers.Add("X-Emby-Token", settings.ApiKey);
        return request;
    }
}

public sealed class PlexSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true, Placeholder = "http://plex:32400")]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "Token", Type = FieldType.Password, Required = true, HelpText = "Your X-Plex-Token.")]
    public string AuthToken { get; set; } = string.Empty;

    [Field(2, "Library Section ID", Required = true, HelpText = "The number after source= in the address when the library is open in Plex.")]
    public string SectionId { get; set; } = string.Empty;
}

public sealed class Plex(IHttpClientFactory http) : HttpNotification<PlexSettings>(http)
{
    public override string DisplayName => "Plex Media Server";

    public override string? InfoLink => "https://www.plex.tv";

    protected override HttpRequestMessage? Request(PlexSettings settings, NotificationMessage message)
    {
        if (!FilesChanged(message.Event))
        {
            return null;
        }

        var request = new HttpRequestMessage(HttpMethod.Get, $"{settings.ServerUrl.TrimEnd('/')}/library/sections/{Uri.EscapeDataString(settings.SectionId.Trim())}/refresh");
        request.Headers.Add("X-Plex-Token", settings.AuthToken);
        return request;
    }
}

public sealed class KavitaSettings : NotificationSettingsBase
{
    [Field(0, "Server URL", Type = FieldType.Url, Required = true)]
    public string ServerUrl { get; set; } = string.Empty;

    [Field(1, "API Key", Type = FieldType.Password, Required = true, HelpText = "Auth key from your user settings in Kavita. The user must be an admin.")]
    public string ApiKey { get; set; } = string.Empty;

    [Field(2, "Library ID", Required = true, HelpText = "The number after /library/ in the address when the library is open in Kavita.")]
    public string LibraryId { get; set; } = string.Empty;
}

public sealed class Kavita(IHttpClientFactory http) : HttpNotification<KavitaSettings>(http)
{
    public override string DisplayName => "Kavita";

    public override string? InfoLink => "https://www.kavitareader.com";

    protected override HttpRequestMessage? Request(KavitaSettings settings, NotificationMessage message)
    {
        if (!FilesChanged(message.Event))
        {
            return null;
        }

        var request = Post($"{settings.ServerUrl.TrimEnd('/')}/api/Library/scan?libraryId={Uri.EscapeDataString(settings.LibraryId.Trim())}", null);
        request.Headers.Add("x-api-key", settings.ApiKey);
        return request;
    }
}
