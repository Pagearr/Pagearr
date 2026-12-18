using Pagearr.Core.Backup;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;
using Pagearr.Core.RootFolders;

namespace Pagearr.Core.Health;

public enum HealthLevel
{
    Ok,
    Notice,
    Warning,
    Error,
}

/// <param name="Source">Stable id of the check, like Sonarr's health check names.</param>
public sealed record HealthCheckResult(string Source, HealthLevel Type, string Message, string? Hint);

/// <summary>Problems the user should fix, shown on System > Status. Checks run on request; they are cheap.</summary>
public sealed class HealthService(
    RootFolderService rootFolders,
    PodcastService podcasts,
    BackupService backups,
    ConfigRepository config,
    ProviderService providers,
    BookService books,
    DownloadTracker downloads)
{
    public IReadOnlyList<HealthCheckResult> Check()
    {
        var results = new List<HealthCheckResult>();
        var folders = rootFolders.All();
        var minimumMb = int.TryParse(config.Get("MinimumFreeSpaceMb"), out var mb) ? mb : EpisodeDownloader.DefaultMinimumFreeSpaceMb;

        if (folders.Count == 0)
        {
            results.Add(new("RootFolderCheck", HealthLevel.Warning, "No root folders are set up.",
                "Add one under Settings > Media Management so Pagearr knows where to store media."));
        }

        foreach (var folder in folders)
        {
            if (!folder.Accessible)
            {
                results.Add(new("RootFolderCheck", HealthLevel.Error, $"Root folder '{folder.Path}' is missing.",
                    "Check that the disk or share is mounted. In Docker, check the volume mapping."));
            }
            else if (RootFolderService.CheckWritable(folder.Path) is { } error)
            {
                results.Add(new("RootFolderCheck", HealthLevel.Error, error, null));
            }
            else if (folder.FreeSpace is { } free && free < minimumMb * 1024L * 1024)
            {
                results.Add(new("DiskSpaceCheck", HealthLevel.Error, $"Root folder '{folder.Path}' has only {free / 1024 / 1024} MB free.",
                    $"Downloads stop below the minimum free space ({minimumMb} MB)."));
            }
        }

        var all = podcasts.All();
        var failing = all.Where(p => p.LastRefreshError is not null).ToList();
        if (failing.Count > 0)
        {
            results.Add(new("PodcastFeedCheck", HealthLevel.Warning,
                $"{failing.Count} podcast feed(s) could not be refreshed: {string.Join(", ", failing.Take(5).Select(p => p.Title))}.",
                "Open the podcast to see the error. The feed is retried every hour."));
        }

        var stuck = podcasts.Wanted().Count(w => w.Episode.DownloadAttempts >= 3);
        var waiting = all.Sum(p => p.MonitoredMissingCount);
        if (waiting > 0 && stuck > 0)
        {
            results.Add(new("DownloadCheck", HealthLevel.Warning, $"{stuck} episode(s) failed to download three times or more.",
                "See Activity > History for the reason. Pagearr keeps retrying once a day."));
        }

        var wanted = books.All().Where(b => b.Monitored).ToList();
        if (wanted.Count > 0 && providers.Available(ProviderKind.Indexer).Count == 0)
        {
            results.Add(new("IndexerCheck", HealthLevel.Warning, "No indexer is enabled, so Pagearr cannot search for books.",
                "Add Prowlarr or a Torznab/Newznab indexer under Settings > Indexers."));
        }

        if (wanted.Count > 0 && providers.Available(ProviderKind.DownloadClient).Count == 0)
        {
            results.Add(new("DownloadClientCheck", HealthLevel.Warning, "No download client is enabled.",
                "Add qBittorrent or SABnzbd under Settings > Download Clients."));
        }

        foreach (var kind in Enum.GetValues<ProviderKind>())
        {
            foreach (var provider in providers.All(kind).Where(p => p.Enabled && p.DisabledUntil > DateTime.UtcNow))
            {
                results.Add(new($"{kind}StatusCheck", HealthLevel.Warning,
                    $"{provider.Name} is unavailable: {provider.LastError}", "Pagearr tries again later. Check its settings and press Test."));
            }
        }

        var blocked = downloads.Active().Count(d => d.Status == DownloadStatus.ImportBlocked);
        if (blocked > 0)
        {
            results.Add(new("ImportCheck", HealthLevel.Warning, $"{blocked} download(s) could not be imported.",
                "See Queue for the reason, often a path Pagearr cannot see (Docker volume or remote path mapping)."));
        }

        if (!backups.Supported)
        {
            results.Add(new("BackupCheck", HealthLevel.Notice, "Pagearr does not back up PostgreSQL databases.",
                "Back up the database with pg_dump."));
        }

        return results;
    }
}
