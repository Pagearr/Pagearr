using System.Globalization;

namespace Pagearr.Core.Configuration;

/// <summary>Settings > Download Clients options, as in Sonarr (Completed/Failed Download Handling).</summary>
public sealed record DownloadClientOptions(bool EnableCompletedDownloadHandling, bool AutoRedownloadFailed);

/// <summary>Settings > Indexers options, as in Sonarr: minimum age (usenet), retention (usenet) and maximum size.</summary>
public sealed record IndexerOptions(int MinimumAgeMinutes, int RetentionDays, int MaximumSizeMb);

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
        new(Int(config, "MinimumAgeMinutes"), Int(config, "RetentionDays"), Int(config, "MaximumSizeMb"));

    public static void Save(this ConfigRepository config, IndexerOptions options)
    {
        config.Set("MinimumAgeMinutes", options.MinimumAgeMinutes.ToString(CultureInfo.InvariantCulture));
        config.Set("RetentionDays", options.RetentionDays.ToString(CultureInfo.InvariantCulture));
        config.Set("MaximumSizeMb", options.MaximumSizeMb.ToString(CultureInfo.InvariantCulture));
    }

    private static int Int(ConfigRepository config, string key) =>
        int.TryParse(config.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 0;
}
