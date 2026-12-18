using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.History;

public enum HistoryEventType
{
    Added = 1,
    DownloadStarted = 2,
    Imported = 3,
    DownloadFailed = 4,
    FileDeleted = 5,
    RefreshFailed = 6,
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

public sealed class HistoryService(DbConnectionFactory db)
{
    public void Add(HistoryEventType type, MediaType mediaType, string title, int? itemId = null, int? parentId = null, string? message = null)
    {
        using var connection = db.Open();
        connection.Execute(
            "INSERT INTO \"History\" (\"Date\", \"EventType\", \"MediaType\", \"ItemId\", \"ParentId\", \"Title\", \"Message\") " +
            "VALUES (@now, @type, @mediaType, @itemId, @parentId, @title, @message)",
            new { now = DateTime.UtcNow, type = (int)type, mediaType = (int)mediaType, itemId, parentId, title, message });
    }

    public (IReadOnlyList<HistoryItem> Records, int Total) Page(int page, int pageSize)
    {
        using var connection = db.Open();
        var total = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM \"History\"");
        var records = connection.Query<HistoryItem>(
            "SELECT * FROM \"History\" ORDER BY \"Date\" DESC, \"Id\" DESC LIMIT @take OFFSET @skip",
            new { take = pageSize, skip = (page - 1) * pageSize }).Select(r => r with { Date = DateTime.SpecifyKind(r.Date, DateTimeKind.Utc) });
        return ([.. records], total);
    }

    public int DeleteOlderThan(DateTime cutoff)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"History\" WHERE \"Date\" < @cutoff", new { cutoff });
    }
}
