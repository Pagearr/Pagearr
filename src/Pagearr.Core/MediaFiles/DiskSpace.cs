namespace Pagearr.Core.MediaFiles;

public static class DiskSpace
{
    /// <summary>Throws when writing <paramref name="bytes"/> to the folder would leave less than the minimum free.</summary>
    public static void Ensure(string folder, long bytes, int minimumMb)
    {
        long free;
        try
        {
            free = new DriveInfo(folder).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return;
        }

        if (free - bytes < minimumMb * 1024L * 1024)
        {
            throw new IOException($"Not enough free space in '{folder}': {free / 1024 / 1024} MB free, {bytes / 1024 / 1024} MB needed and {minimumMb} MB must stay free.");
        }
    }
}
