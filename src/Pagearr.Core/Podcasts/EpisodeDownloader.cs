using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.History;
using Pagearr.Core.Http;

namespace Pagearr.Core.Podcasts;

public sealed record QueueItem(
    int EpisodeId,
    int PodcastId,
    string PodcastTitle,
    string EpisodeTitle,
    string Status,
    long? Size,
    long Downloaded,
    DateTime? Started,
    string? Error);

/// <summary>
/// Downloads podcast episodes straight from the feed (podcasts need no indexer or download client).
/// Files are written as ".partial" next to the destination and renamed when complete, so a crash or
/// restart never leaves a half file that looks finished.
/// </summary>
public sealed class EpisodeDownloader(
    PodcastService podcasts,
    ExternalHttp http,
    HistoryService history,
    ConfigRepository config,
    ILogger<EpisodeDownloader> logger)
{
    public const int Parallel = 2;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromMinutes(2);

    private static readonly Dictionary<string, string> TypeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["audio/mpeg"] = ".mp3",
        ["audio/mp3"] = ".mp3",
        ["audio/mp4"] = ".m4a",
        ["audio/x-m4a"] = ".m4a",
        ["audio/m4a"] = ".m4a",
        ["audio/aac"] = ".aac",
        ["audio/ogg"] = ".ogg",
        ["audio/opus"] = ".opus",
        ["audio/flac"] = ".flac",
        ["audio/x-flac"] = ".flac",
        ["audio/wav"] = ".wav",
        ["audio/x-wav"] = ".wav",
        ["video/mp4"] = ".mp4",
        ["video/x-m4v"] = ".m4v",
        ["application/pdf"] = ".pdf",
    };

    private static readonly HashSet<string> KnownExtensions =
        [".mp3", ".m4a", ".m4b", ".aac", ".ogg", ".oga", ".opus", ".flac", ".wav", ".mp4", ".m4v", ".mov", ".pdf"];

    private readonly ConcurrentDictionary<int, QueueItem> _active = new();

    /// <summary>Default minimum free space, as in Sonarr's Media Management settings.</summary>
    public const int DefaultMinimumFreeSpaceMb = 100;

    public IReadOnlyList<QueueItem> Active() => [.. _active.Values.OrderBy(i => i.Started)];

    public IReadOnlyList<QueueItem> Queue()
    {
        var active = Active();
        var activeIds = active.Select(a => a.EpisodeId).ToHashSet();
        var waiting = podcasts.Wanted()
            .Where(w => !activeIds.Contains(w.Episode.Id))
            .Select(w => new QueueItem(w.Episode.Id, w.Podcast.Id, w.Podcast.Title, w.Episode.Title, "queued",
                w.Episode.EnclosureLength, 0, null, w.Episode.DownloadError));
        return [.. active, .. waiting];
    }

    public async Task DownloadWantedAsync(int? podcastId, CancellationToken cancellationToken)
    {
        var wanted = podcasts.Wanted().Where(w => podcastId is null || w.Podcast.Id == podcastId).ToList();
        await System.Threading.Tasks.Parallel.ForEachAsync(
            wanted,
            new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = cancellationToken },
            async (item, token) => await DownloadAsync(item.Podcast, item.Episode, token));

        foreach (var id in wanted.Select(w => w.Podcast.Id).Distinct())
        {
            podcasts.ApplyRetention(id);
        }
    }

    public async Task<bool> DownloadAsync(Podcast podcast, Episode episode, CancellationToken cancellationToken)
    {
        if (episode.EnclosureUrl is null || !_active.TryAdd(episode.Id, Item(podcast, episode, "downloading", null, 0)))
        {
            return false;
        }

        var label = $"{podcast.Title} - {episode.Title}";
        string? partial = null;
        try
        {
            if (!Directory.Exists(podcast.Path))
            {
                Directory.CreateDirectory(podcast.Path);
            }

            history.Add(HistoryEventType.DownloadStarted, MediaType.Podcast, label, episode.Id, podcast.Id);
            using var result = await http.GetAsync(new Uri(episode.EnclosureUrl), cancellationToken);
            var status = (int)result.Response.StatusCode;
            if (status is < 200 or >= 300)
            {
                throw new HttpRequestException($"The server answered HTTP {status}.");
            }

            var size = result.Response.Content.Headers.ContentLength ?? episode.EnclosureLength;
            EnsureFreeSpace(podcast.Path, size);

            var extension = Extension(result.FinalUri, result.Response.Content.Headers.ContentType?.MediaType ?? episode.EnclosureType);
            var name = FileNames.Clean($"{episode.PublishDate:yyyy-MM-dd} - {episode.Title}".TrimStart(' ', '-'), $"Episode {episode.Id}");
            var destination = UniquePath(FileNames.Inside(podcast.Path, name + extension), episode);
            partial = destination + ".partial";

            long written = 0;
            await using (var source = await result.Response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                while (true)
                {
                    stall.CancelAfter(StallTimeout);
                    var read = await source.ReadAsync(buffer, stall.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    written += read;
                    _active[episode.Id] = _active[episode.Id] with { Size = size, Downloaded = written };
                }
            }

            if (size is > 0 && result.Response.Content.Headers.ContentLength is not null && written != size)
            {
                throw new IOException($"Download ended early ({written} of {size} bytes).");
            }

            File.Move(partial, destination, overwrite: false);
            partial = null;
            podcasts.MarkDownloaded(episode.Id, destination, written);
            podcasts.ExportCover(podcast);
            history.Add(HistoryEventType.Imported, MediaType.Podcast, label, episode.Id, podcast.Id, destination);
            logger.LogInformation("Downloaded {Episode} to {Path}", label, destination);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException
                                      || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var message = e is OperationCanceledException ? "The download stalled for two minutes." : PodcastService.FriendlyError(e);
            podcasts.MarkAttempt(episode.Id, message);
            history.Add(HistoryEventType.DownloadFailed, MediaType.Podcast, label, episode.Id, podcast.Id, message);
            logger.LogWarning("Downloading {Episode} failed: {Error}", label, message);
            return false;
        }
        finally
        {
            if (partial is not null)
            {
                TryDelete(partial);
            }

            _active.TryRemove(episode.Id, out _);
        }
    }

    /// <summary>Removes ".partial" files left behind by a crash or restart.</summary>
    public void CleanupPartials()
    {
        foreach (var podcast in podcasts.All().Where(p => Directory.Exists(p.Path)))
        {
            foreach (var file in Directory.EnumerateFiles(podcast.Path, "*.partial"))
            {
                TryDelete(file);
            }
        }
    }

    private void EnsureFreeSpace(string folder, long? size)
    {
        var minimumMb = int.TryParse(config.Get("MinimumFreeSpaceMb"), out var mb) ? mb : DefaultMinimumFreeSpaceMb;
        long free;
        try
        {
            free = new DriveInfo(folder).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return;
        }

        if (free - (size ?? 0) < minimumMb * 1024L * 1024)
        {
            throw new IOException($"Not enough free space in '{folder}' ({free / 1024 / 1024} MB free, minimum is {minimumMb} MB).");
        }
    }

    internal static string Extension(Uri uri, string? mediaType)
    {
        var fromUrl = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (KnownExtensions.Contains(fromUrl))
        {
            return fromUrl;
        }

        return mediaType is not null && TypeExtensions.TryGetValue(mediaType.Split(';')[0].Trim(), out var ext) ? ext : ".mp3";
    }

    private static string UniquePath(string path, Episode episode)
    {
        // Two episodes with the same date and title: keep both.
        return File.Exists(path)
            ? Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} ({episode.Id}){Path.GetExtension(path)}")
            : path;
    }

    private static QueueItem Item(Podcast podcast, Episode episode, string status, long? size, long downloaded) =>
        new(episode.Id, podcast.Id, podcast.Title, episode.Title, status, size ?? episode.EnclosureLength, downloaded, DateTime.UtcNow, null);

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not delete {Path}: {Error}", path, e.Message);
        }
    }
}
