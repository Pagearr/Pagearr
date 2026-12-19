using System.Security.Cryptography;
using System.Text;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Download.Clients;

public sealed class TorrentBlackholeSettings : IDownloadClientSettings
{
    [Field(1, "Torrent Folder", Required = true, HelpText = "Folder in which Pagearr will store the .torrent file")]
    public string TorrentFolder { get; set; } = string.Empty;

    [Field(2, "Watch Folder", Required = true, HelpText = "Folder from which Pagearr should import completed downloads")]
    public string WatchFolder { get; set; } = string.Empty;

    [Field(3, "Save Magnet Files", Type = FieldType.Checkbox,
        HelpText = "Save the magnet link if no .torrent file is available (only useful if the download client supports magnets saved to a file)")]
    public bool SaveMagnetFiles { get; set; }

    [Field(4, "Save Magnet Files Extension", Advanced = true)]
    public string MagnetFileExtension { get; set; } = ".magnet";

    [Field(5, "Read Only", Type = FieldType.Checkbox,
        HelpText = "Instead of moving files this will instruct Pagearr to copy or hardlink (depending on settings/system configuration)")]
    public bool ReadOnly { get; set; } = true;

    public string Category => string.Empty;

    public string AudiobookCategory => string.Empty;

    public IEnumerable<(string Field, string Message)> Validate() =>
        BlackholeFiles.ValidateFolders((nameof(TorrentFolder), TorrentFolder), (nameof(WatchFolder), WatchFolder));
}

public sealed class UsenetBlackholeSettings : IDownloadClientSettings
{
    [Field(1, "Nzb Folder", Required = true, HelpText = "Folder in which Pagearr will store the .nzb file")]
    public string NzbFolder { get; set; } = string.Empty;

    [Field(2, "Watch Folder", Required = true, HelpText = "Folder from which Pagearr should import completed downloads")]
    public string WatchFolder { get; set; } = string.Empty;

    public string Category => string.Empty;

    public string AudiobookCategory => string.Empty;

    public IEnumerable<(string Field, string Message)> Validate() =>
        BlackholeFiles.ValidateFolders((nameof(NzbFolder), NzbFolder), (nameof(WatchFolder), WatchFolder));
}

public sealed class TorrentBlackhole : Provider<TorrentBlackholeSettings>, IDownloadClient
{
    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "Torrent Blackhole";

    public override string? ProtocolName => "torrent";

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public bool CanPause => false;

    public Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken)
    {
        var s = (TorrentBlackholeSettings)settings;
        if (file is not null)
        {
            return BlackholeFiles.WriteAsync(s.TorrentFolder, release.Title, ".torrent", file, cancellationToken);
        }

        if (!s.SaveMagnetFiles)
        {
            throw new InvalidOperationException("Magnet links are not supported. Enable 'Save Magnet Files'.");
        }

        var ext = s.MagnetFileExtension.StartsWith('.') ? s.MagnetFileExtension : "." + s.MagnetFileExtension;
        return BlackholeFiles.WriteAsync(s.TorrentFolder, release.Title, ext, Encoding.UTF8.GetBytes(release.DownloadUrl), cancellationToken);
    }

    public Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken)
    {
        var s = (TorrentBlackholeSettings)settings;
        return Task.FromResult(BlackholeFiles.List(s.WatchFolder, !s.ReadOnly));
    }

    public Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken) =>
        BlackholeFiles.Remove(((TorrentBlackholeSettings)settings).WatchFolder, downloadId, deleteData);

    protected override Task<string?> TestAsync(TorrentBlackholeSettings settings, CancellationToken cancellationToken) =>
        Task.FromResult(BlackholeFiles.Test(("Torrent folder", settings.TorrentFolder), ("Watch folder", settings.WatchFolder)));
}

public sealed class UsenetBlackhole : Provider<UsenetBlackholeSettings>, IDownloadClient
{
    public override ProviderKind Kind => ProviderKind.DownloadClient;

    public override string DisplayName => "Usenet Blackhole";

    public override string? ProtocolName => "usenet";

    public DownloadProtocol Protocol => DownloadProtocol.Usenet;

    public bool CanPause => false;

    public Task<string> AddAsync(IProviderSettings settings, ReleaseInfo release, byte[]? file, CancellationToken cancellationToken) =>
        file is null
            ? throw new InvalidOperationException("Usenet Blackhole needs an NZB file.")
            : BlackholeFiles.WriteAsync(((UsenetBlackholeSettings)settings).NzbFolder, release.Title, ".nzb", file, cancellationToken);

    public Task<IReadOnlyList<DownloadClientItem>> GetItemsAsync(IProviderSettings settings, CancellationToken cancellationToken) =>
        Task.FromResult(BlackholeFiles.List(((UsenetBlackholeSettings)settings).WatchFolder, true));

    public Task RemoveAsync(IProviderSettings settings, string downloadId, bool deleteData, CancellationToken cancellationToken) =>
        BlackholeFiles.Remove(((UsenetBlackholeSettings)settings).WatchFolder, downloadId, deleteData);

    protected override Task<string?> TestAsync(UsenetBlackholeSettings settings, CancellationToken cancellationToken) =>
        Task.FromResult(BlackholeFiles.Test(("Nzb folder", settings.NzbFolder), ("Watch folder", settings.WatchFolder)));
}

internal static class BlackholeFiles
{
    // A file touched within this window is assumed to still be written by the download client.
    private static readonly TimeSpan Settle = TimeSpan.FromMinutes(1);

    public static IEnumerable<(string Field, string Message)> ValidateFolders(params (string Field, string Path)[] folders)
    {
        foreach (var (field, path) in folders)
        {
            if (!string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path))
            {
                yield return (field, "Folder must be an absolute path.");
            }
        }
    }

    public static string? Test(params (string Label, string Path)[] folders)
    {
        foreach (var (label, path) in folders)
        {
            if (!Directory.Exists(path))
            {
                return $"{label} '{path}' does not exist.";
            }

            var probe = Path.Combine(path, $".pagearr-test-{Guid.NewGuid():N}");
            try
            {
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"{label} '{path}' is not writable: {ex.Message}";
            }
        }

        return null;
    }

    public static string IdFor(string name) => "blackhole_" + Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(name)));

    public static async Task<string> WriteAsync(string folder, string title, string extension, byte[] content, CancellationToken ct)
    {
        var name = FileNames.Clean(title);
        if (!Directory.Exists(folder))
        {
            throw new InvalidOperationException($"Folder '{folder}' does not exist.");
        }

        await File.WriteAllBytesAsync(FileNames.Inside(folder, name + extension), content, ct);
        return IdFor(name);
    }

    // ponytail: matching is by name only. A download whose folder/file name differs from the cleaned release
    // title is never found (same limit as Sonarr's blackhole matching by title); fine until clients rename output.
    public static IReadOnlyList<DownloadClientItem> List(string watchFolder, bool canBeRemoved)
    {
        if (!Directory.Exists(watchFolder))
        {
            throw new InvalidOperationException($"Watch folder '{watchFolder}' does not exist.");
        }

        var items = new List<DownloadClientItem>();
        foreach (var entry in new DirectoryInfo(watchFolder).EnumerateFileSystemInfos())
        {
            var isDir = entry is DirectoryInfo;
            var name = isDir ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name);
            var files = isDir ? ((DirectoryInfo)entry).EnumerateFiles("*", SearchOption.AllDirectories).ToList() : [(FileInfo)entry];
            var busy = files.Any(f => DateTime.UtcNow - f.LastWriteTimeUtc < Settle);
            items.Add(new DownloadClientItem(
                IdFor(name), name, null, files.Sum(f => f.Length), 0,
                busy ? DownloadItemStatus.Downloading : DownloadItemStatus.Completed,
                entry.FullName, null, canBeRemoved));
        }

        return items;
    }

    public static Task Remove(string watchFolder, string downloadId, bool deleteData)
    {
        if (!deleteData || !Directory.Exists(watchFolder))
        {
            return Task.CompletedTask;
        }

        foreach (var entry in new DirectoryInfo(watchFolder).EnumerateFileSystemInfos())
        {
            var name = entry is DirectoryInfo ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name);
            if (IdFor(name) != downloadId)
            {
                continue;
            }

            var path = FileNames.Inside(watchFolder, entry.Name);
            if (entry is DirectoryInfo)
            {
                Directory.Delete(path, true);
            }
            else
            {
                File.Delete(path);
            }
        }

        return Task.CompletedTask;
    }
}
