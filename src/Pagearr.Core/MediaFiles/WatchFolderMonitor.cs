using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pagearr.Core.Jobs;

namespace Pagearr.Core.MediaFiles;

/// <summary>
/// Reacts to new files in watched folders: once changes stop for <see cref="WatchFolderService.SettleTime"/>, it queues a scan.
/// Network shares often send no events; the 15-minute <see cref="ScanWatchFoldersTask"/> covers those.
/// </summary>
public sealed class WatchFolderMonitor(WatchFolderService watchFolders, TaskManager tasks, ILogger<WatchFolderMonitor> logger) : IHostedService, IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Lock _lock = new();
    private Timer? _debounce;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _debounce = new Timer(_ => watchFolders.RequestScan(tasks));
        watchFolders.FoldersChanged += Reload;
        Reload();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        watchFolders.FoldersChanged -= Reload;
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _watchers.ForEach(w => w.Dispose());
            _watchers.Clear();
        }

        _debounce?.Dispose();
        _debounce = null;
    }

    private void Reload()
    {
        lock (_lock)
        {
            _watchers.ForEach(w => w.Dispose());
            _watchers.Clear();
            foreach (var folder in watchFolders.Folders().Where(f => f.Accessible))
            {
                try
                {
                    var watcher = new FileSystemWatcher(folder.Path) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite };
                    watcher.Created += Changed;
                    watcher.Changed += Changed;
                    watcher.Renamed += Changed;
                    watcher.Error += (_, e) => logger.LogWarning("Watching {Path} failed: {Error}. The scheduled scan still runs.", folder.Path, e.GetException().Message);
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
                {
                    logger.LogWarning("Cannot watch {Path}: {Error}. The scheduled scan still runs.", folder.Path, e.Message);
                }
            }
        }
    }

    private void Changed(object sender, FileSystemEventArgs e) =>
        _debounce?.Change(WatchFolderService.SettleTime + TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
}
