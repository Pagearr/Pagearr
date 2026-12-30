using System.Globalization;
using Microsoft.Extensions.Logging;
using Pagearr.Core.Configuration;

namespace Pagearr.Core.MediaFiles;

/// <summary>
/// Deleted and replaced files go to the recycle bin when one is set, like Sonarr's RecycleBinProvider. Each day has its own
/// folder, so cleanup never touches anything else in there and file times (shared with hardlinked downloads) stay as they are.
/// </summary>
public sealed class RecycleBin(ConfigRepository config, ILogger<RecycleBin> logger)
{
    private const string DayFormat = "yyyy-MM-dd";

    /// <summary>Deletes the file, or moves it to the bin. Throws and leaves the file alone when the bin cannot take it.</summary>
    public void Delete(string path)
    {
        var bin = config.MediaManagementOptions().RecycleBin;
        if (bin.Length == 0)
        {
            File.Delete(path);
            return;
        }

        if (!File.Exists(path))
        {
            return;
        }

        // Not created here: a missing bin is usually an unmounted disk.
        if (!Directory.Exists(bin))
        {
            throw new IOException($"The recycle bin '{bin}' is not available.");
        }

        var folder = Directory.CreateDirectory(Path.Combine(bin, DateTime.UtcNow.ToString(DayFormat, CultureInfo.InvariantCulture),
            Path.GetFileName(Path.GetDirectoryName(path)) ?? string.Empty)).FullName;
        var target = Path.Combine(folder, Path.GetFileName(path));
        for (var i = 1; File.Exists(target); i++)
        {
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}");
        }

        File.Move(path, target);
        logger.LogInformation("Moved {Path} to the recycle bin", path);
    }

    /// <summary>Removes days older than the configured number of days; 0 keeps everything.</summary>
    public void Cleanup()
    {
        var options = config.MediaManagementOptions();
        var (bin, days) = (options.RecycleBin, options.RecycleBinCleanupDays);
        if (bin.Length == 0 || days == 0 || !Directory.Exists(bin))
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(bin))
        {
            if (DateTime.TryParseExact(Path.GetFileName(folder), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day < DateTime.UtcNow.Date.AddDays(-days))
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Could not empty {Path} from the recycle bin: {Error}", folder, e.Message);
                }
            }
        }
    }
}
