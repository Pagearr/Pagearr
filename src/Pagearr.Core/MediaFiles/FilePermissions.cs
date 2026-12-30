using Microsoft.Extensions.Logging;

namespace Pagearr.Core.MediaFiles;

/// <summary>
/// Permissions for folders and files Pagearr creates (Sonarr: chmod Folder). Given as the folder mode, "775";
/// files get the same without execute. Empty leaves it to the umask. Does nothing on Windows.
/// </summary>
public static class FilePermissions
{
    /// <summary>The owner needs full access, or Pagearr would lock itself out.</summary>
    public static bool IsValid(string mode) => mode.Length == 0 || (mode.Length == 3 && mode[0] == '7' && mode.All(c => c is >= '0' and <= '7'));

    /// <summary>Creates the folder and its missing parents. Folders that already exist keep their permissions.</summary>
    public static void CreateFolder(string path, string mode, ILogger logger)
    {
        var created = new List<string>();
        for (var folder = Path.GetFullPath(path); folder is not null && !Directory.Exists(folder); folder = Path.GetDirectoryName(folder))
        {
            created.Add(folder);
        }

        Directory.CreateDirectory(path);
        Set(created, mode, UnixFileMode.None, logger);
    }

    public static void Apply(IEnumerable<string> files, string mode, ILogger logger) =>
        Set(files, mode, UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute, logger);

    private static void Set(IEnumerable<string> paths, string mode, UnixFileMode without, ILogger logger)
    {
        if (mode.Length == 0 || OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var path in paths)
        {
            try
            {
                File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32(mode, 8) & ~without);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Could not set permissions on {Path}: {Error}", path, e.Message);
            }
        }
    }
}
