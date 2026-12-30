using System.Globalization;
using Pagearr.Core.Books;

namespace Pagearr.Core.Configuration;

/// <summary>Settings > Download Clients options, as in Sonarr (Completed/Failed Download Handling).</summary>
public sealed record DownloadClientOptions(bool EnableCompletedDownloadHandling, bool AutoRedownloadFailed);

/// <summary>Settings > Indexers options, as in Sonarr: minimum age (usenet), retention (usenet), maximum size and RSS interval (0 = off).</summary>
public sealed record IndexerOptions(int MinimumAgeMinutes, int RetentionDays, int MaximumSizeMb, int RssSyncIntervalMinutes = 15);

/// <summary>Settings > Media Management > File Management.</summary>
/// <param name="RecycleBin">Empty: files are deleted for good.</param>
/// <param name="RecycleBinCleanupDays">0 keeps files in the bin forever.</param>
/// <param name="UpgradePropers">Replace a recent download when a proper or repack of it appears.</param>
/// <param name="ExtraFileExtensions">Comma separated, "cue,pdf". Imported along with a book; empty imports none.</param>
/// <param name="WriteMetadata">Write metadata.opf and the cover next to the book's files.</param>
/// <param name="ChmodFolder">See <see cref="MediaFiles.FilePermissions"/>.</param>
public sealed record MediaManagementOptions(
    int MinimumFreeSpaceMb = 100,
    string RecycleBin = "",
    int RecycleBinCleanupDays = 7,
    bool UpgradePropers = true,
    string ExtraFileExtensions = "",
    bool WriteMetadata = false,
    string ChmodFolder = "");

/// <summary>Settings > General > Backups.</summary>
public sealed record BackupOptions(int IntervalDays = 7, int RetentionDays = 28);

public static class ArrOptionsExtensions
{
    public static DownloadClientOptions DownloadClientOptions(this ConfigRepository config) =>
        new(config.Get("EnableCompletedDownloadHandling") != "false", config.Get("AutoRedownloadFailed") != "false");

    public static void Save(this ConfigRepository config, DownloadClientOptions options)
    {
        config.Set("EnableCompletedDownloadHandling", options.EnableCompletedDownloadHandling ? "true" : "false");
        config.Set("AutoRedownloadFailed", options.AutoRedownloadFailed ? "true" : "false");
    }

    public static IndexerOptions IndexerOptions(this ConfigRepository config) =>
        new(Int(config, "MinimumAgeMinutes"), Int(config, "RetentionDays"), Int(config, "MaximumSizeMb"), Int(config, "RssSyncIntervalMinutes", 15));

    public static void Save(this ConfigRepository config, IndexerOptions options)
    {
        config.Set("MinimumAgeMinutes", options.MinimumAgeMinutes.ToString(CultureInfo.InvariantCulture));
        config.Set("RetentionDays", options.RetentionDays.ToString(CultureInfo.InvariantCulture));
        config.Set("MaximumSizeMb", options.MaximumSizeMb.ToString(CultureInfo.InvariantCulture));
        config.Set("RssSyncIntervalMinutes", options.RssSyncIntervalMinutes.ToString(CultureInfo.InvariantCulture));
    }

    public static MediaManagementOptions MediaManagementOptions(this ConfigRepository config) =>
        new(Int(config, "MinimumFreeSpaceMb", 100), config.Get("RecycleBin") ?? string.Empty, Int(config, "RecycleBinCleanupDays", 7), config.Get("UpgradePropers") != "false",
            config.Get("ExtraFileExtensions") ?? string.Empty, config.Get("WriteMetadata") == "true", config.Get("ChmodFolder") ?? string.Empty);

    public static void Save(this ConfigRepository config, MediaManagementOptions options)
    {
        config.Set("MinimumFreeSpaceMb", options.MinimumFreeSpaceMb.ToString(CultureInfo.InvariantCulture));
        config.Set("RecycleBin", options.RecycleBin);
        config.Set("RecycleBinCleanupDays", options.RecycleBinCleanupDays.ToString(CultureInfo.InvariantCulture));
        config.Set("UpgradePropers", options.UpgradePropers ? "true" : "false");
        config.Set("ExtraFileExtensions", options.ExtraFileExtensions);
        config.Set("WriteMetadata", options.WriteMetadata ? "true" : "false");
        config.Set("ChmodFolder", options.ChmodFolder);
    }

    public static BackupOptions BackupOptions(this ConfigRepository config) =>
        new(Int(config, "BackupIntervalDays", 7), Int(config, "BackupRetentionDays", 28));

    public static void Save(this ConfigRepository config, BackupOptions options)
    {
        config.Set("BackupIntervalDays", options.IntervalDays.ToString(CultureInfo.InvariantCulture));
        config.Set("BackupRetentionDays", options.RetentionDays.ToString(CultureInfo.InvariantCulture));
    }

    public static NamingOptions NamingOptions(this ConfigRepository config) =>
        new(config.Get("RenameBooks") != "false",
            config.Get("StandardBookFormat") ?? Books.NamingOptions.Default.StandardBookFormat,
            config.Get("AuthorFolderFormat") ?? Books.NamingOptions.Default.AuthorFolderFormat,
            config.Get("BookFolderFormat") ?? Books.NamingOptions.Default.BookFolderFormat,
            config.Get("StandardEpisodeFormat") ?? Books.NamingOptions.Default.StandardEpisodeFormat);

    public static void Save(this ConfigRepository config, NamingOptions options)
    {
        config.Set("RenameBooks", options.RenameBooks ? "true" : "false");
        config.Set("StandardBookFormat", options.StandardBookFormat.Trim());
        config.Set("AuthorFolderFormat", options.AuthorFolderFormat.Trim());
        config.Set("BookFolderFormat", options.BookFolderFormat.Trim());
        config.Set("StandardEpisodeFormat", options.StandardEpisodeFormat.Trim());
    }

    private static int Int(ConfigRepository config, string key, int fallback = 0) =>
        int.TryParse(config.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : fallback;
}
