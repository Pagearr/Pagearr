using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Http;

namespace Pagearr.Core.MediaCovers;

/// <summary>
/// Keeps a local copy of cover art in the config folder (as Sonarr's MediaCover does), so the UI never
/// loads images from third-party servers and keeps working offline.
/// </summary>
public sealed class MediaCoverService(AppFolders folders, ExternalHttp http, ILogger<MediaCoverService> logger)
{
    private const long MaxBytes = 10L * 1024 * 1024;
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/jpg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
        ["image/gif"] = ".gif",
    };

    public static readonly IReadOnlyDictionary<string, string> ContentTypes = new Dictionary<string, string>
    {
        [".jpg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".gif"] = "image/gif",
    };

    public string? Find(MediaType type, int id)
    {
        var folder = Folder(type);
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, $"{id}.*").FirstOrDefault() : null;
    }

    public bool Exists(MediaType type, int id) => Find(type, id) is not null;

    /// <returns>Whether there is a new cover; the old one is kept when there is not.</returns>
    public async Task<bool> SaveAsync(MediaType type, int id, string? url, CancellationToken cancellationToken)
    {
        if (ExternalHttp.ValidateUrl(url, out var uri) is not null)
        {
            return false;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var result = await http.GetAsync(uri!, timeout.Token);
            var contentType = result.Response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!result.Response.IsSuccessStatusCode || !Extensions.TryGetValue(contentType, out var extension))
            {
                logger.LogDebug("Skipping cover {Url}: HTTP {Status}, {Type}", url, (int)result.Response.StatusCode, contentType);
                return false;
            }

            var bytes = await ExternalHttp.ReadLimitedAsync(result.Response, MaxBytes, timeout.Token);
            Directory.CreateDirectory(Folder(type));
            Delete(type, id);
            var temp = Path.Combine(Folder(type), $"{id}{extension}.partial");
            await File.WriteAllBytesAsync(temp, bytes, timeout.Token);
            File.Move(temp, Path.Combine(Folder(type), $"{id}{extension}"), overwrite: true);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning("Could not download cover art {Url}: {Error}", url, e.Message);
            return false;
        }
    }

    public void Delete(MediaType type, int id)
    {
        while (Find(type, id) is { } file)
        {
            File.Delete(file);
        }
    }

    private string Folder(MediaType type) => Path.Combine(folders.ConfigDir, "MediaCover", type.ToString());
}
