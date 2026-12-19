using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.RootFolders;

public sealed record RootFolder
{
    public int Id { get; init; }

    public string Path { get; init; } = string.Empty;

    public MediaType MediaType { get; init; }

    public bool Accessible { get; init; }

    public long? FreeSpace { get; init; }

    public long? TotalSpace { get; init; }
}

public sealed class RootFolderService(DbConnectionFactory db)
{
    public IReadOnlyList<RootFolder> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<RootFolder>("SELECT \"Id\", \"Path\", \"MediaType\" FROM \"RootFolders\" ORDER BY \"Path\"").Select(WithDiskInfo)];
    }

    public RootFolder? Get(int id) => All().FirstOrDefault(r => r.Id == id);

    /// <summary>Validates and adds a root folder. Returns the error to show the user, or the new folder.</summary>
    public (RootFolder? Folder, string? Error) Add(string? path, MediaType mediaType)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
        {
            return (null, "Enter an absolute path, e.g. /podcasts. In Docker this is the path inside the container.");
        }

        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        if (!Directory.Exists(full))
        {
            return (null, $"Folder '{full}' does not exist. In Docker, check that it is mounted as a volume.");
        }

        if (CheckWritable(full) is { } writeError)
        {
            return (null, writeError);
        }

        var existing = All();
        if (existing.Any(r => SamePath(r.Path, full)))
        {
            return (null, "This folder is already a root folder.");
        }

        if (existing.FirstOrDefault(r => IsInside(full, r.Path) || IsInside(r.Path, full)) is { } nested)
        {
            return (null, $"Root folders cannot be inside each other ('{nested.Path}').");
        }

        using var connection = db.Open();
        var id = connection.ExecuteScalar<int>(
            "INSERT INTO \"RootFolders\" (\"Path\", \"MediaType\") VALUES (@full, @mediaType) RETURNING \"Id\"",
            new { full, mediaType = (int)mediaType });
        return (Get(id), null);
    }

    /// <summary>Removes the folder from Pagearr only. Files on disk are never touched.</summary>
    public bool Delete(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"RootFolders\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    public static string? CheckWritable(string folder)
    {
        var probe = System.IO.Path.Combine(folder, $".pagearr-write-test-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return $"Pagearr cannot write to '{folder}': {e.Message} Check the folder permissions for the user Pagearr runs as.";
        }
    }

    private static RootFolder WithDiskInfo(RootFolder folder)
    {
        if (!Directory.Exists(folder.Path))
        {
            return folder with { Accessible = false };
        }

        try
        {
            var drive = new DriveInfo(folder.Path);
            return folder with { Accessible = true, FreeSpace = drive.AvailableFreeSpace, TotalSpace = drive.TotalSize };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return folder with { Accessible = true };
        }
    }

    internal static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static bool IsInside(string child, string parent) =>
        child.StartsWith(System.IO.Path.TrimEndingDirectorySeparator(parent) + System.IO.Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
