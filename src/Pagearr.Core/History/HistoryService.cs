using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;
using Pagearr.Core.Jobs;

namespace Pagearr.Core.History;

public enum HistoryEventType
{
    Added = 1,
    DownloadStarted = 2,
    Imported = 3,
    DownloadFailed = 4,
    FileDeleted = 5,
    RefreshFailed = 6,
    ImportFailed = 7,
    DownloadRemoved = 8,
    ManuallyImported = 9,
    ImportUnmatched = 10,
    FileRenamed = 11,
}

public sealed record HistoryItem
{
    public int Id { get; init; }

    public DateTime Date { get; init; }

    public HistoryEventType EventType { get; init; }

    public MediaType MediaType { get; init; }

    public int? ItemId { get; init; }

    public int? ParentId { get; init; }

    public string Title { get; init; } = string.Empty;

    public string? Message { get; init; }
}

public sealed class HistoryService(DbConnectionFactory db, LiveUpdates updates)
{
    public void Add(HistoryEventType type, MediaType mediaType, string title, int? itemId = null, int? parentId = null, string? message = null)
    {
        using var connection = db.Open();
        connection.Execute(
            "INSERT INTO \"History\" (\"Date\", \"EventType\", \"MediaType\", \"ItemId\", \"ParentId\", \"Title\", \"Message\") " +
            "VALUES (@now, @type, @mediaType, @itemId, @parentId, @title, @message)",
            new { now = DateTime.UtcNow, type = (int)type, mediaType = (int)mediaType, itemId, parentId, title, message });
        updates.Changed();
    }

    /// <param name="eventTypes">Only these events; empty for all.</param>
    /// <param name="search">Case-insensitive text in the title or details.</param>
    public (IReadOnlyList<HistoryItem> Records, int Total) Page(int page, int pageSize, IReadOnlyList<HistoryEventType>? eventTypes = null, MediaType? mediaType = null, string? search = null)
    {
        var where = new List<string>();
        if (eventTypes is { Count: > 0 })
        {
            where.Add("\"EventType\" IN @types");
        }

        if (mediaType is not null)
        {
            where.Add("\"MediaType\" = @mediaType");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            where.Add("(LOWER(\"Title\") LIKE @search OR LOWER(COALESCE(\"Message\", '')) LIKE @search)");
        }

        var filter = where.Count == 0 ? string.Empty : " WHERE " + string.Join(" AND ", where);
        var args = new
        {
            types = eventTypes?.Select(t => (int)t).ToArray() ?? [],
            mediaType = (int?)mediaType,
            search = "%" + (search ?? string.Empty).Trim().ToLowerInvariant().Replace("%", string.Empty, StringComparison.Ordinal) + "%",
            take = pageSize,
            skip = (page - 1) * pageSize,
        };
        using var connection = db.Open();
        var total = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM \"History\"" + filter, args);
        var records = connection.Query<HistoryItem>(
            "SELECT * FROM \"History\"" + filter + " ORDER BY \"Date\" DESC, \"Id\" DESC LIMIT @take OFFSET @skip", args)
            .Select(r => r with { Date = DateTime.SpecifyKind(r.Date, DateTimeKind.Utc) });
        return ([.. records], total);
    }

    public int DeleteOlderThan(DateTime cutoff)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"History\" WHERE \"Date\" < @cutoff", new { cutoff });
    }
}
