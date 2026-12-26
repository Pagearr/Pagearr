using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.History;
using Pagearr.Core.Jobs;
using Pagearr.Core.MediaFiles;

namespace Pagearr.Core.Housekeeping;

/// <summary>Daily cleanup: old history, old log files and the recycle bin.</summary>
public sealed class HousekeepingTask(HistoryService history, AppFolders folders, RecycleBin recycleBin, ILogger<HousekeepingTask> logger) : IPagearrTask
{
    public const int HistoryDays = 365;
    public const int LogDays = 14;

    public string Name => "Housekeeping";

    public string DisplayName => "Housekeeping";

    public TimeSpan DefaultInterval => TimeSpan.FromDays(1);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        var removed = history.DeleteOlderThan(DateTime.UtcNow.AddDays(-HistoryDays));
        recycleBin.Cleanup();
        var logs = Path.Combine(folders.ConfigDir, "logs");
        if (Directory.Exists(logs))
        {
            foreach (var file in new DirectoryInfo(logs).EnumerateFiles("pagearr.*.txt").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-LogDays)))
            {
                file.Delete();
            }
        }

        logger.LogInformation("Housekeeping done, removed {Count} old history records", removed);
        return Task.CompletedTask;
    }
}
