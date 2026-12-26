using System.Text.Json;
using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

/// <summary>Sonarr's delay profile: how long automatic grabs wait for something better. Delays are in minutes.</summary>
public sealed record DelayProfile
{
    public int Id { get; init; }

    public DownloadProtocol PreferredProtocol { get; init; } = DownloadProtocol.Usenet;

    public bool EnableUsenet { get; init; } = true;

    public bool EnableTorrent { get; init; } = true;

    public int UsenetDelay { get; init; }

    public int TorrentDelay { get; init; }

    public bool BypassIfHighestQuality { get; init; }

    public string Tags { get; init; } = string.Empty;

    public bool Allows(DownloadProtocol protocol) => protocol == DownloadProtocol.Usenet ? EnableUsenet : EnableTorrent;

    public TimeSpan Delay(DownloadProtocol protocol) => TimeSpan.FromMinutes(protocol == DownloadProtocol.Usenet ? UsenetDelay : TorrentDelay);
}

public sealed record PendingRelease(int Id, int BookId, string Title, DateTime Added, ReleaseInfo Release);

public sealed class DelayProfileService(DbConnectionFactory db)
{
    /// <summary>Profiles with tags come first; the one without tags is the default.</summary>
    public IReadOnlyList<DelayProfile> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<DelayProfile>("SELECT * FROM \"DelayProfiles\" ORDER BY \"Id\"").OrderBy(p => p.Tags.Length == 0)];
    }

    public DelayProfile? For(Book book) => All().FirstOrDefault(p => Common.Tags.Apply(p.Tags, book.Tags));

    public (DelayProfile? Profile, Dictionary<string, string[]>? Errors) Save(int? id, DelayProfile input)
    {
        var tags = Common.Tags.Normalize(input.Tags);
        if (!input.EnableUsenet && !input.EnableTorrent)
        {
            return (null, new() { ["preferredProtocol"] = ["Enable usenet, torrents or both."] });
        }

        if (input.UsenetDelay is < 0 or > 43200 || input.TorrentDelay is < 0 or > 43200)
        {
            return (null, new() { ["usenetDelay"] = ["Delays must be from 0 to 43200 minutes (30 days)."] });
        }

        if (tags.Length == 0 && All().Any(p => p.Tags.Length == 0 && p.Id != id))
        {
            return (null, new() { ["tags"] = ["There is already a profile without tags. Add a tag to choose which books this one applies to."] });
        }

        var args = new
        {
            id,
            protocol = (int)(input.EnableUsenet && input.EnableTorrent ? input.PreferredProtocol : input.EnableUsenet ? DownloadProtocol.Usenet : DownloadProtocol.Torrent),
            input.EnableUsenet,
            input.EnableTorrent,
            input.UsenetDelay,
            input.TorrentDelay,
            input.BypassIfHighestQuality,
            tags,
        };
        using var connection = db.Open();
        id = id is null
            ? connection.ExecuteScalar<int>(
                "INSERT INTO \"DelayProfiles\" (\"PreferredProtocol\", \"EnableUsenet\", \"EnableTorrent\", \"UsenetDelay\", \"TorrentDelay\", \"BypassIfHighestQuality\", \"Tags\") " +
                "VALUES (@protocol, @EnableUsenet, @EnableTorrent, @UsenetDelay, @TorrentDelay, @BypassIfHighestQuality, @tags) RETURNING \"Id\"", args)
            : connection.Execute(
                "UPDATE \"DelayProfiles\" SET \"PreferredProtocol\" = @protocol, \"EnableUsenet\" = @EnableUsenet, \"EnableTorrent\" = @EnableTorrent, " +
                "\"UsenetDelay\" = @UsenetDelay, \"TorrentDelay\" = @TorrentDelay, \"BypassIfHighestQuality\" = @BypassIfHighestQuality, \"Tags\" = @tags WHERE \"Id\" = @id", args) == 1 ? id : null;
        return (All().FirstOrDefault(p => p.Id == id), null);
    }

    public bool Delete(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"DelayProfiles\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    // ----- Releases waiting for their delay -----

    public IReadOnlyList<PendingRelease> Pending()
    {
        using var connection = db.Open();
        return [.. connection.Query<(int Id, int BookId, string Title, DateTime Added, string Release)>(
                "SELECT \"Id\", \"BookId\", \"Title\", \"Added\", \"Release\" FROM \"PendingReleases\" ORDER BY \"Added\"")
            .Select(r => new PendingRelease(r.Id, r.BookId, r.Title, DateTime.SpecifyKind(r.Added, DateTimeKind.Utc), JsonSerializer.Deserialize<ReleaseInfo>(r.Release)!))];
    }

    internal void AddPending(int bookId, ReleaseInfo release)
    {
        if (Pending().Any(p => p.BookId == bookId && p.Release.Guid == release.Guid && p.Release.IndexerId == release.IndexerId))
        {
            return;
        }

        using var connection = db.Open();
        // Without a publish date the delay counts from when Pagearr first saw the release.
        var stored = release with { PublishDate = release.PublishDate ?? DateTime.UtcNow };
        connection.Execute("INSERT INTO \"PendingReleases\" (\"BookId\", \"Title\", \"Release\", \"Added\") VALUES (@bookId, @Title, @json, @now)",
            new { bookId, release.Title, json = JsonSerializer.Serialize(stored), now = DateTime.UtcNow });
    }

    internal void ClearPending(int bookId)
    {
        using var connection = db.Open();
        connection.Execute("DELETE FROM \"PendingReleases\" WHERE \"BookId\" = @bookId", new { bookId });
    }

    public bool DeletePending(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"PendingReleases\" WHERE \"Id\" = @id", new { id }) == 1;
    }
}
