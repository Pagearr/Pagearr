using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Datastore;
using Pagearr.Core.Jobs;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

public sealed record Follow
{
    public int Id { get; init; }

    public WorkSource Kind { get; init; }

    /// <summary>Author id from the metadata provider, the series name, or the address of a reading list.</summary>
    public string ForeignId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public MediaType MediaType { get; init; }

    public int RootFolderId { get; init; }

    public int QualityProfileId { get; init; }

    /// <summary>Only books published from now on, not the ones that exist already.</summary>
    public bool NewOnly { get; init; }

    public DateTime Added { get; init; }

    public DateTime? LastRefresh { get; init; }

    public string? LastError { get; init; }

    /// <summary>Given to the books it adds.</summary>
    public string Tags { get; init; } = string.Empty;
}

public sealed record FollowInput(WorkSource Kind, string? ForeignId, string? Name, MediaType MediaType, int RootFolderId, int QualityProfileId, bool NewOnly, string? Tags = null);

/// <summary>Adds the books of followed authors and series, as Sonarr adds the episodes of a series.</summary>
public sealed class FollowService(DbConnectionFactory db, BookService books, MetadataService metadata, ILogger<FollowService> logger)
{
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    public IReadOnlyList<Follow> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<Follow>("SELECT * FROM \"Follows\" ORDER BY LOWER(\"Name\"), \"MediaType\"").Select(f => f with
        {
            Added = DateTime.SpecifyKind(f.Added, DateTimeKind.Utc),
            LastRefresh = f.LastRefresh is { } r ? DateTime.SpecifyKind(r, DateTimeKind.Utc) : null,
        })];
    }

    public async Task<(Follow? Follow, string? Error)> AddAsync(FollowInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.ForeignId) || string.IsNullOrWhiteSpace(input.Name) || !Enum.IsDefined(input.Kind))
        {
            return (null, "Choose an author, a series or a list.");
        }

        if (input.Kind == WorkSource.List && Metadata.OpenLibrary.ListPath(input.ForeignId) is null && !Metadata.AppleBooks.IsChart(input.ForeignId) && !Metadata.Hardcover.IsList(input.ForeignId))
        {
            return (null, "Choose an Apple Books chart, or enter the address of a public list on Open Library or Hardcover, such as https://openlibrary.org/people/name/books/want-to-read");
        }

        if (books.ValidateTarget(input.MediaType, input.RootFolderId, input.QualityProfileId) is { } error)
        {
            return (null, error);
        }

        if (All().Any(f => f.Kind == input.Kind && f.ForeignId == input.ForeignId && f.MediaType == input.MediaType))
        {
            return (null, $"You already follow {input.Name}.");
        }

        if (input.Kind == WorkSource.Author)
        {
            if (await metadata.FollowableAuthorAsync(input.ForeignId, input.Name, cancellationToken) is not { } author)
            {
                return (null, $"No metadata provider can list the books of {input.Name}.");
            }

            if (author != input.ForeignId)
            {
                using (var authors = db.Open())
                {
                    authors.Execute("UPDATE \"Authors\" SET \"ForeignId\" = @author WHERE \"ForeignId\" = @old AND NOT EXISTS (SELECT 1 FROM \"Authors\" WHERE \"ForeignId\" = @author)", new { author, old = input.ForeignId });
                }

                return await AddAsync(input with { ForeignId = author }, cancellationToken);
            }
        }

        using var connection = db.Open();
        var id = connection.ExecuteScalar<int>(
            """
            INSERT INTO "Follows" ("Kind", "ForeignId", "Name", "MediaType", "RootFolderId", "QualityProfileId", "NewOnly", "Added", "Tags")
            VALUES (@kind, @ForeignId, @Name, @mediaType, @RootFolderId, @QualityProfileId, @NewOnly, @now, @tags) RETURNING "Id"
            """,
            new { kind = (int)input.Kind, input.ForeignId, input.Name, mediaType = (int)input.MediaType, input.RootFolderId, input.QualityProfileId, input.NewOnly, now = DateTime.UtcNow, tags = Tags.Normalize(input.Tags) });
        return (All().Single(f => f.Id == id), null);
    }

    public bool Delete(int id)
    {
        using var connection = db.Open();
        connection.Execute("DELETE FROM \"FollowWorks\" WHERE \"FollowId\" = @id", new { id });
        return connection.Execute("DELETE FROM \"Follows\" WHERE \"Id\" = @id", new { id }) > 0;
    }

    /// <returns>The ids of the books that were added.</returns>
    public async Task<IReadOnlyList<int>> RefreshAsync(int followId, CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken);
        try
        {
            return All().FirstOrDefault(f => f.Id == followId) is { } follow ? await RefreshAsync(follow, cancellationToken) : [];
        }
        finally
        {
            _refreshing.Release();
        }
    }

    private async Task<IReadOnlyList<int>> RefreshAsync(Follow follow, CancellationToken cancellationToken)
    {
        var (works, error) = await metadata.WorksAsync(follow.Kind, follow.ForeignId, cancellationToken);
        if (error is not null)
        {
            // Not a first look: LastRefresh stays, so "new only" does not take old books for new ones next time.
            Save(follow.Id, follow.LastRefresh, error);
            return [];
        }

        var seen = Seen(follow.Id);
        var library = books.All(follow.MediaType);
        var added = new List<int>();
        foreach (var work in works.Where(w => !seen.Contains(w.ForeignId)))
        {
            var known = library.Any(b => b.ForeignId == work.ForeignId || (SameTitle(b.Title, work.Title) && SameAuthor(b.AuthorName, work)));
            var old = follow.NewOnly && (follow.LastRefresh is null || (follow.Kind != WorkSource.List && work.Year < follow.Added.Year));
            if (!known && !old)
            {
                var (book, addError) = await books.AddAsync(new AddBookRequest(work.ForeignId, follow.MediaType, follow.RootFolderId, follow.QualityProfileId, true, false, Tags: follow.Tags), cancellationToken);
                if (book is null)
                {
                    // Not marked as seen: tried again at the next refresh.
                    logger.LogWarning("Could not add {Title} for {Follow}: {Error}", work.Title, follow.Name, addError);
                    error ??= $"{work.Title}: {addError}";
                    continue;
                }

                added.Add(book.Id);
            }

            MarkSeen(follow.Id, work.ForeignId);
        }

        Save(follow.Id, DateTime.UtcNow, error);
        logger.LogInformation("Refreshed {Follow}: {Count} books added", follow.Name, added.Count);
        return added;
    }

    internal static bool SameTitle(string a, string b) => ReleaseTitle.Words(a.Split(':')[0]).SequenceEqual(ReleaseTitle.Words(b.Split(':')[0]));

    internal static bool SameAuthor(string author, BookMetadata work) => work.Authors.Any(a => ReleaseTitle.Words(a.Name).SequenceEqual(ReleaseTitle.Words(author)));

    private HashSet<string> Seen(int id)
    {
        using var connection = db.Open();
        return [.. connection.Query<string>("SELECT \"ForeignId\" FROM \"FollowWorks\" WHERE \"FollowId\" = @id", new { id })];
    }

    private void MarkSeen(int id, string foreignId)
    {
        using var connection = db.Open();
        // Nothing to mark when the follow was deleted during the refresh.
        connection.Execute("INSERT INTO \"FollowWorks\" (\"FollowId\", \"ForeignId\") SELECT \"Id\", @foreignId FROM \"Follows\" WHERE \"Id\" = @id", new { id, foreignId });
    }

    private void Save(int id, DateTime? refreshed, string? error)
    {
        using var connection = db.Open();
        connection.Execute("UPDATE \"Follows\" SET \"LastRefresh\" = @refreshed, \"LastError\" = @error WHERE \"Id\" = @id", new { id, refreshed, error });
    }
}

public sealed class RefreshFollowsTask(FollowService follows, IServiceProvider services) : IPagearrTask
{
    public string Name => "RefreshAuthors";

    public string DisplayName => "Refresh Authors and Series";

    public TimeSpan DefaultInterval => TimeSpan.FromHours(12);

    public async Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        foreach (var id in itemId is { } one ? [one] : follows.All().Select(f => f.Id).ToList())
        {
            foreach (var bookId in await follows.RefreshAsync(id, cancellationToken))
            {
                services.GetRequiredService<TaskManager>().Push("BookSearch", bookId, "followed");
            }
        }
    }
}
