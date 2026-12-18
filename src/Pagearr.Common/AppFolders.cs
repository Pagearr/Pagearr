namespace Pagearr.Common;

/// <summary>Resolves the application data folder (database, logs, backups, keys).</summary>
public sealed class AppFolders
{
    public AppFolders(string? configDir)
    {
        ConfigDir = Path.GetFullPath(string.IsNullOrWhiteSpace(configDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pagearr")
            : configDir);
        Directory.CreateDirectory(ConfigDir);
    }

    public string ConfigDir { get; }

    public string MainDatabasePath => Path.Combine(ConfigDir, "pagearr.db");
}
