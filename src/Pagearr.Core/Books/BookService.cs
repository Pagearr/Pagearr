using System.Collections.Concurrent;
using Dapper;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.History;
using Pagearr.Core.MediaCovers;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Providers;
using Pagearr.Core.RootFolders;

namespace Pagearr.Core.Books;

public sealed record Author
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? ForeignId { get; init; }
}

public sealed record Book
{
    public int Id { get; init; }

    public int AuthorId { get; init; }

    public string AuthorName { get; init; } = string.Empty;

    public string? AuthorForeignId { get; init; }

    public MediaType MediaType { get; init; }

    public string Title { get; init; } = string.Empty;

    public string ForeignId { get; init; } = string.Empty;

    public string? Isbn { get; init; }

    public int? Year { get; init; }

    public string? Description { get; init; }

    public string? Language { get; init; }

    public string? Series { get; init; }

    public string Path { get; init; } = string.Empty;

    public bool Monitored { get; init; }

    public int QualityProfileId { get; init; }

    public DateTime Added { get; init; }

    public DateTime? LastSearch { get; init; }

    public int FileCount { get; init; }

    public long SizeOnDisk { get; init; }

    public string Tags { get; init; } = string.Empty;

    /// <summary>Other titles of the same book, one per line; null until they are looked up.</summary>
    public string? AlternateTitles { get; init; }

    internal IReadOnlyList<string> AlternateTitleList => (AlternateTitles ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>"yyyy-MM-dd", null when only the year is known.</summary>
    public string? ReleaseDate { get; init; }

    /// <summary>Readers of an audiobook, separated by commas.</summary>
    public string? Narrators { get; init; }

    public int? RuntimeMinutes { get; init; }

    /// <summary>Where the cover came from.</summary>
    public string? ImageUrl { get; init; }

    /// <summary>Best format on disk (lower-case extension), null when missing.</summary>
    public string? Format { get; init; }
}

public sealed record BookFile
{
    public int Id { get; init; }

    public int BookId { get; init; }

    public string Path { get; init; } = string.Empty;

    public long Size { get; init; }

    public string Format { get; init; } = string.Empty;

    public DateTime DateAdded { get; init; }
}

public sealed record QualityProfile
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public MediaType MediaType { get; init; }

    /// <summary>Allowed formats, most preferred first, comma-separated (e.g. "epub,azw3,mobi,pdf").</summary>
    public string Formats { get; init; } = string.Empty;

    public string Cutoff { get; init; } = string.Empty;

    public bool UpgradeAllowed { get; init; }

    /// <summary>ISO 639-1 code, or "any" (Radarr's profile language).</summary>
    public string Language { get; init; } = "any";

    public int? MinSizeMb { get; init; }

    public int? MaxSizeMb { get; init; }

    /// <summary>Custom format scores as "id:score,id:score".</summary>
    public string FormatScores { get; init; } = string.Empty;

    /// <summary>Releases that score lower are rejected.</summary>
    public int MinFormatScore { get; init; }

    /// <summary>Upgrades continue until this score is reached.</summary>
    public int CutoffFormatScore { get; init; }

    public int Score(int customFormatId) => ParseScores(FormatScores).GetValueOrDefault(customFormatId);

    internal static Dictionary<int, int> ParseScores(string? scores)
    {
        var result = new Dictionary<int, int>();
        foreach (var part in (scores ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(':') is [var id, var score]
                && int.TryParse(id, System.Globalization.CultureInfo.InvariantCulture, out var i)
                && int.TryParse(score, System.Globalization.CultureInfo.InvariantCulture, out var s) && s != 0)
            {
                result[i] = Math.Clamp(s, -1_000_000, 1_000_000);
            }
        }

        return result;
    }

    public IReadOnlyList<string> FormatList => [.. Formats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => f.ToLowerInvariant())];

    /// <summary>0 is best; int.MaxValue when not allowed.</summary>
    public int Rank(string? format) => format is not null && FormatList.ToList().IndexOf(format.ToLowerInvariant()) is >= 0 and var i ? i : int.MaxValue;
}

/// <param name="ExistingPath">Library import: use this folder (inside the root folder) as is and register its files.</param>
public sealed record AddBookRequest(string? ForeignId, MediaType MediaType, int RootFolderId, int QualityProfileId, bool Monitored, bool SearchNow, string? ExistingPath = null, string? Tags = null);

/// <summary>A folder in a root folder that no book points to (Sonarr: unmapped folder).</summary>
public sealed record UnmappedFolder(string Path, string RelativePath, string Author, string Title, int FileCount, long Size);

/// <summary>What the user says about a book, instead of the metadata source.</summary>
/// <param name="ForeignId">Another id when the book was matched with the wrong one; null keeps it.</param>
/// <param name="AuthorForeignId">The author's id at the source of the new match.</param>
/// <param name="CoverUrl">A new cover; null keeps the current one, except for a new match without a cover.</param>
public sealed record BookDetailsRequest(string? Title, string? Author, int? Year, string? Series, string? Language, string? Isbn, string? ReleaseDate, string? Description,
    string? Narrators, int? RuntimeMinutes, string? CoverUrl = null, string? ForeignId = null, string? AuthorForeignId = null);

/// <param name="Tags">Null keeps the current tags.</param>
public sealed record UpdateBookRequest(bool Monitored, int QualityProfileId, string? Tags = null);

/// <summary>Changes many books at once; null leaves a value as it is.</summary>
public sealed record BookEditorRequest(IReadOnlyList<int>? BookIds, bool? Monitored = null, int? QualityProfileId = null, string? Tags = null, TagChange ApplyTags = TagChange.Add);

public sealed record DeleteBooksRequest(IReadOnlyList<int>? BookIds, bool DeleteFiles);

public enum TagChange
{
    Add = 1,
    Remove = 2,
    Replace = 3,
}

public sealed record QualityProfileInput(string? Name, MediaType MediaType, string? Formats, string? Cutoff, bool UpgradeAllowed, int? MinSizeMb, int? MaxSizeMb, string? Language = null,
    string? FormatScores = null, int MinFormatScore = 0, int CutoffFormatScore = 0);

/// <summary>Books and audiobooks: one row per work and media type, so the same work can be both.</summary>
public sealed partial class BookService(
    DbConnectionFactory db,
    MetadataService metadata,
    AutoTagService autoTags,
    RootFolderService rootFolders,
    HistoryService history,
    MediaCoverService covers,
    NotificationService notifications,
    ConfigRepository config,
    RecycleBin recycleBin,
    MetadataFileService metadataFiles,
    ILogger<BookService> logger)
{
    private readonly ConcurrentDictionary<int, Lock> _fileLocks = new();

    public static readonly IReadOnlyDictionary<MediaType, string[]> KnownFormats = new Dictionary<MediaType, string[]>
    {
        [MediaType.Book] = ["epub", "azw3", "azw", "mobi", "pdf", "cbz", "cbr", "djvu", "fb2", "txt"],
        [MediaType.Audiobook] = ["m4b", "mp3", "m4a", "aac", "flac", "ogg", "opus", "wma"],
    };

    private const string BookSelect = """
        SELECT b.*, a."Name" AS "AuthorName", a."ForeignId" AS "AuthorForeignId",
               (SELECT COUNT(*) FROM "BookFiles" f WHERE f."BookId" = b."Id") AS "FileCount",
               (SELECT COALESCE(SUM(f."Size"), 0) FROM "BookFiles" f WHERE f."BookId" = b."Id") AS "SizeOnDisk"
        FROM "Books" b JOIN "Authors" a ON a."Id" = b."AuthorId"
        """;

    /// <summary>Held while a book's files change, so import, rename, rescan and delete do not see each other half done.</summary>
    internal Lock FileLock(int bookId) => _fileLocks.GetOrAdd(bookId, _ => new Lock());

    public IReadOnlyList<Book> All(MediaType? mediaType = null)
    {
        using var connection = db.Open();
        var books = connection.Query<Book>(BookSelect + (mediaType is null ? string.Empty : " WHERE b.\"MediaType\" = @mediaType") + " ORDER BY LOWER(a.\"Name\"), LOWER(b.\"Title\")",
            new { mediaType = (int?)mediaType }).ToList();
        var files = connection.Query<BookFile>("SELECT * FROM \"BookFiles\"").ToLookup(f => f.BookId);
        var profiles = Profiles().ToDictionary(p => p.Id);
        return [.. books.Select(b => WithFormat(b, files[b.Id], profiles.GetValueOrDefault(b.QualityProfileId)))];
    }

    public Book? Get(int id) => All().FirstOrDefault(b => b.Id == id);

    public IReadOnlyList<BookFile> Files(int bookId)
    {
        using var connection = db.Open();
        return [.. connection.Query<BookFile>("SELECT * FROM \"BookFiles\" WHERE \"BookId\" = @bookId ORDER BY \"Path\"", new { bookId })
            .Select(f => f with { DateAdded = DateTime.SpecifyKind(f.DateAdded, DateTimeKind.Utc) })];
    }

    /// <summary>Why books of this type cannot be added with this root folder and profile, or null.</summary>
    internal string? ValidateTarget(MediaType mediaType, int rootFolderId, int qualityProfileId)
    {
        if (mediaType is not (MediaType.Book or MediaType.Audiobook))
        {
            return "Choose books or audiobooks.";
        }

        if (Profile(qualityProfileId) is not { } profile || profile.MediaType != mediaType)
        {
            return "Choose a profile for this media type.";
        }

        if (rootFolders.Get(rootFolderId) is not { } root || root.MediaType != mediaType)
        {
            return $"Choose a root folder for {(mediaType == MediaType.Book ? "books" : "audiobooks")}. Add one under Settings > Media Management.";
        }

        return root.Accessible ? null : $"Root folder '{root.Path}' is not available.";
    }

    public async Task<(Book? Book, string? Error)> AddAsync(AddBookRequest request, CancellationToken cancellationToken)
    {
        if (ValidateTarget(request.MediaType, request.RootFolderId, request.QualityProfileId) is { } targetError)
        {
            return (null, targetError);
        }

        var root = rootFolders.Get(request.RootFolderId)!;
        if (string.IsNullOrWhiteSpace(request.ForeignId))
        {
            return (null, "Choose a book from the search results.");
        }

        if (All(request.MediaType).FirstOrDefault(b => b.ForeignId == request.ForeignId) is { } existing)
        {
            return (null, $"'{existing.Title}' is already in your library.");
        }

        string? existingFolder = null;
        if (!string.IsNullOrWhiteSpace(request.ExistingPath))
        {
            var relative = Path.GetRelativePath(root.Path, request.ExistingPath);
            var candidate = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? string.Empty : FileNames.Inside(root.Path, relative);
            if (candidate.Length == 0 || !Directory.Exists(candidate))
            {
                return (null, $"'{request.ExistingPath}' is not a folder inside '{root.Path}'.");
            }

            existingFolder = candidate;
            if (All().Any(b => string.Equals(b.Path, candidate, StringComparison.Ordinal)))
            {
                return (null, $"'{candidate}' already belongs to a book.");
            }
        }

        var (meta, metaError) = await metadata.GetAsync(request.ForeignId, cancellationToken);
        if (meta is null)
        {
            return (null, metaError ?? "The book was not found at the metadata provider.");
        }

        // The provider may answer with another id, when the one asked for was merged into another book.
        if (All(request.MediaType).FirstOrDefault(b => b.ForeignId == meta.ForeignId) is { } merged)
        {
            return (null, $"'{merged.Title}' is already in your library.");
        }

        var authorMeta = meta.Authors.FirstOrDefault() ?? new AuthorMetadata(string.Empty, "Unknown Author");
        string folder;
        if (existingFolder is not null)
        {
            folder = existingFolder;
        }
        else
        {
            var naming = config.NamingOptions();
            var named = new Book { AuthorName = authorMeta.Name, Title = meta.Title, Year = meta.Year, Series = meta.Series };
            var (author, title) = (BookNaming.AuthorFolder(naming, named), BookNaming.BookFolder(naming, named));
            folder = FileNames.Inside(root.Path, author, title);
            if (All().Any(b => string.Equals(b.Path, folder, StringComparison.OrdinalIgnoreCase)))
            {
                // Two books with the same name (or a format without the year) must not share files.
                folder = FileNames.Inside(root.Path, author, FileNames.Clean($"{title} [{meta.ForeignId.Split(':')[^1]}]"));
            }
        }

        int id;
        using (var connection = db.Open())
        using (var transaction = connection.BeginTransaction())
        {
            var authorId = FindOrCreateAuthor(connection, transaction, authorMeta);
            id = connection.ExecuteScalar<int>(
                """
                INSERT INTO "Books" ("AuthorId", "MediaType", "Title", "ForeignId", "Isbn", "Year", "Description", "Language", "Series",
                    "ImageUrl", "Path", "Monitored", "QualityProfileId", "Added", "Tags", "AlternateTitles", "ReleaseDate", "Narrators", "RuntimeMinutes")
                VALUES (@authorId, @mediaType, @Title, @ForeignId, @isbn, @Year, @Description, @Language, @Series, @CoverUrl, @folder,
                    @Monitored, @QualityProfileId, @now, @tags, @alternateTitles, @releaseDate, @narrators, @RuntimeMinutes)
                RETURNING "Id"
                """,
                new
                {
                    authorId,
                    mediaType = (int)request.MediaType,
                    meta.Title,
                    meta.ForeignId,
                    isbn = meta.Isbns.FirstOrDefault(),
                    meta.Year,
                    meta.Description,
                    meta.Language,
                    meta.Series,
                    meta.CoverUrl,
                    folder,
                    request.Monitored,
                    request.QualityProfileId,
                    now = DateTime.UtcNow,
                    tags = Tags.Normalize(request.Tags),
                    alternateTitles = string.Join('\n', meta.AlternateTitles),
                    releaseDate = Day(meta.ReleaseDate),
                    narrators = meta.Narrators.Count == 0 ? null : string.Join(", ", meta.Narrators),
                    meta.RuntimeMinutes,
                },
                transaction);
            transaction.Commit();
        }

        ApplyAutoTags([id]);
        if (!string.IsNullOrWhiteSpace(request.ExistingPath) && Get(id) is { } imported)
        {
            ReplaceFiles(imported, ScanFiles(folder, request.MediaType));
        }

        await covers.SaveAsync(request.MediaType, id, meta.CoverUrl, cancellationToken);
        var label = $"{authorMeta.Name} - {meta.Title}";
        history.Add(HistoryEventType.Added, request.MediaType, label, id);
        notifications.Notify(NotificationEvent.Added, $"Added {(request.MediaType == MediaType.Book ? "book" : "audiobook")}", label, Get(id));
        logger.LogInformation("Added {MediaType} {Label}", request.MediaType, label);
        return (Get(id), null);
    }

    private static string? Day(DateOnly? date) => date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Books with a known release day in the range; the last day is not included.</summary>
    public IReadOnlyList<Book> ReleasedBetween(DateOnly start, DateOnly end) =>
        [.. All().Where(b => b.ReleaseDate is { } day && string.CompareOrdinal(day, Day(start)) >= 0 && string.CompareOrdinal(day, Day(end)) < 0).OrderBy(b => b.ReleaseDate, StringComparer.Ordinal)];

    /// <summary>Books from before alternate titles existed get them the first time they are searched for.</summary>
    internal async Task<Book> WithAlternateTitlesAsync(Book book, CancellationToken cancellationToken)
    {
        if (book.AlternateTitles is not null || (await metadata.GetAsync(book.ForeignId, cancellationToken)).Book is not { } meta)
        {
            return book;
        }

        var titles = string.Join('\n', meta.AlternateTitles);
        using var connection = db.Open();
        connection.Execute("UPDATE \"Books\" SET \"AlternateTitles\" = @titles, \"ReleaseDate\" = COALESCE(\"ReleaseDate\", @releaseDate) WHERE \"Id\" = @Id", new { titles, releaseDate = Day(meta.ReleaseDate), book.Id });
        return book with { AlternateTitles = titles };
    }

    public Book? Update(int id, UpdateBookRequest request)
    {
        var book = Get(id);
        var profile = Profile(request.QualityProfileId);
        if (book is null || profile is null || profile.MediaType != book.MediaType)
        {
            return null;
        }

        using var connection = db.Open();
        connection.Execute("UPDATE \"Books\" SET \"Monitored\" = @Monitored, \"QualityProfileId\" = @QualityProfileId, \"Tags\" = @tags WHERE \"Id\" = @id",
            new { id, request.Monitored, request.QualityProfileId, tags = request.Tags is null ? book.Tags : Tags.Normalize(request.Tags) });
        ApplyAutoTags([id]);
        return Get(id);
    }

    /// <summary>Corrects what the metadata source said. The folder and files keep their names.</summary>
    /// <returns>The field that is wrong and why, or null when the book was saved.</returns>
    public async Task<(string Field, string Message)?> UpdateDetailsAsync(int id, BookDetailsRequest request, CancellationToken cancellationToken)
    {
        if (Get(id) is not { } book)
        {
            return ("book", "This book is no longer in the library.");
        }

        var (title, author, isbn) = (request.Title?.Trim() ?? string.Empty, request.Author?.Trim() ?? string.Empty, Text(request.Isbn)?.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal));
        var match = request.ForeignId is { Length: > 0 } foreignId && foreignId != book.ForeignId ? foreignId : null;
        var error = title.Length is 0 or > 500 ? ("title", "Enter a title of at most 500 characters.")
            : author.Length is 0 or > 500 ? ("author", "Enter an author of at most 500 characters.")
            : request.Series?.Trim().Length > 500 ? ("series", "Enter a series of at most 500 characters.")
            : request.Year is < 1 or > 9999 ? ("year", "Enter a year from 1 to 9999.")
            : Text(request.Language) is { } language && !(language.Length is 2 or 3 && language.All(char.IsAsciiLetter)) ? ("language", "Enter a two or three letter language code, for example eng.")
            : isbn is not null && !(isbn.Length is 10 or 13 && isbn[..^1].All(char.IsAsciiDigit) && (char.IsAsciiDigit(isbn[^1]) || (isbn.Length == 10 && isbn[^1] is 'X' or 'x'))) ? ("isbn", "An ISBN has 10 or 13 digits.")
            : Text(request.ReleaseDate) is { } day && !DateOnly.TryParseExact(day, "yyyy-MM-dd", out _) ? ("releaseDate", "Enter the release date as year-month-day.")
            : request.RuntimeMinutes is < 1 or > 100_000 ? ("runtimeMinutes", "Enter the length in minutes.")
            : match is not null && All(book.MediaType).FirstOrDefault(b => b.ForeignId == match) is { } other ? ("foreignId", $"'{other.Title}' is already in your library.")
            : ((string, string)?)null;
        if (error is not null)
        {
            return error;
        }

        // The cover first: nothing is changed when the address is wrong.
        var ownCover = metadataFiles.OwnCover(book);
        var coverUrl = Text(request.CoverUrl);
        if (coverUrl is not null && !await covers.SaveAsync(book.MediaType, id, coverUrl, cancellationToken))
        {
            return ("coverUrl", "The cover could not be downloaded. Check the address, or leave it blank to keep the current one.");
        }

        if (coverUrl is null && match is not null)
        {
            covers.Delete(book.MediaType, id);
        }

        using (var connection = db.Open())
        using (var transaction = connection.BeginTransaction())
        {
            var authorId = author == book.AuthorName && match is null ? book.AuthorId
                : !string.IsNullOrEmpty(request.AuthorForeignId) ? FindOrCreateAuthor(connection, transaction, new AuthorMetadata(request.AuthorForeignId, author))
                : connection.ExecuteScalar<int?>("SELECT \"Id\" FROM \"Authors\" WHERE LOWER(\"Name\") = LOWER(@author) ORDER BY \"Id\"", new { author }, transaction)
                    ?? FindOrCreateAuthor(connection, transaction, new AuthorMetadata(string.Empty, author));

            // Only upper and lower case differ: the author is the same, spelled better.
            connection.Execute("UPDATE \"Authors\" SET \"Name\" = @author WHERE \"Id\" = @authorId AND LOWER(\"Name\") = LOWER(@author)", new { author, authorId }, transaction);
            connection.Execute(
                """
                UPDATE "Books" SET "AuthorId" = @authorId, "Title" = @title, "Year" = @Year, "Series" = @series, "Language" = @language, "Isbn" = @isbn, "ReleaseDate" = @releaseDate,
                    "Description" = @description, "Narrators" = @narrators, "RuntimeMinutes" = @RuntimeMinutes, "ForeignId" = @foreignId, "AlternateTitles" = @alternateTitles, "ImageUrl" = @imageUrl
                WHERE "Id" = @id
                """,
                new
                {
                    id,
                    authorId,
                    title,
                    request.Year,
                    series = Text(request.Series),
                    language = Text(request.Language)?.ToLowerInvariant(),
                    isbn,
                    releaseDate = Text(request.ReleaseDate),
                    description = Text(request.Description),
                    narrators = Text(request.Narrators),
                    request.RuntimeMinutes,
                    foreignId = match ?? book.ForeignId,

                    // Those of the wrong book would find the wrong releases; null looks them up again.
                    alternateTitles = match is null ? book.AlternateTitles : null,
                    imageUrl = coverUrl ?? (match is null ? book.ImageUrl : null),
                },
                transaction);
            DeleteAuthorWithoutBooks(connection, transaction, book.AuthorId);
            transaction.Commit();
        }

        ApplyAutoTags([id]);
        lock (FileLock(id))
        {
            metadataFiles.Update(Get(id)!, ownCover);
        }

        logger.LogInformation("Changed the details of {Author} - {Title}", author, title);
        return null;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void DeleteAuthorWithoutBooks(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction? transaction, int authorId) =>
        connection.Execute("DELETE FROM \"Authors\" WHERE \"Id\" = @authorId AND NOT EXISTS (SELECT 1 FROM \"Books\" WHERE \"AuthorId\" = @authorId)", new { authorId }, transaction);

    /// <summary>Runs the auto tagging rules on these books, or on the whole library.</summary>
    public void ApplyAutoTags(IReadOnlyCollection<int>? ids = null)
    {
        var rules = autoTags.All();
        if (rules.Count == 0)
        {
            return;
        }

        var changed = All().Where(b => ids is null || ids.Contains(b.Id)).Select(b => new { b.Id, b.Tags, tags = AutoTagService.TagsFor(rules, b) }).Where(b => b.tags != b.Tags).Select(b => new { b.Id, b.tags }).ToList();
        using var connection = db.Open();
        connection.Execute("UPDATE \"Books\" SET \"Tags\" = @tags WHERE \"Id\" = @Id", changed);
    }

    /// <returns>Why nothing was changed, or null.</returns>
    public string? UpdateMany(BookEditorRequest request)
    {
        var ids = (request.BookIds ?? []).ToHashSet();
        var selected = All().Where(b => ids.Contains(b.Id)).ToList();
        if (selected.Count == 0)
        {
            return "Choose at least one book.";
        }

        if (request.QualityProfileId is { } profileId && (Profile(profileId) is not { } profile || selected.Any(b => b.MediaType != profile.MediaType)))
        {
            return "Choose a profile that fits all the selected books.";
        }

        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var book in selected)
        {
            var tags = Tags.List(book.Tags);
            var change = Tags.List(request.Tags);
            connection.Execute("UPDATE \"Books\" SET \"Monitored\" = @monitored, \"QualityProfileId\" = @profile, \"Tags\" = @tags WHERE \"Id\" = @Id",
                new
                {
                    book.Id,
                    monitored = request.Monitored ?? book.Monitored,
                    profile = request.QualityProfileId ?? book.QualityProfileId,
                    tags = request.Tags is null ? book.Tags : Tags.Normalize(string.Join(',', request.ApplyTags switch
                    {
                        TagChange.Remove => tags.Except(change),
                        TagChange.Replace => change,
                        _ => tags.Concat(change),
                    })),
                },
                transaction);
        }

        transaction.Commit();
        ApplyAutoTags(ids);
        return null;
    }

    public bool Delete(int id, bool deleteFiles)
    {
        var book = Get(id);
        if (book is null)
        {
            return false;
        }

        if (deleteFiles)
        {
            lock (FileLock(id))
            {
                foreach (var file in Files(id))
                {
                    TryDeleteFile(book, file.Path);
                }

                DeleteEmptyFolders(book.Path, includeRoot: false);
                metadataFiles.DeleteIfAlone(book);
                DeleteEmptyFolders(book.Path, includeRoot: true);
            }
        }

        using (var connection = db.Open())
        {
            connection.Execute("DELETE FROM \"Books\" WHERE \"Id\" = @id", new { id });
            DeleteAuthorWithoutBooks(connection, null, book.AuthorId);
        }

        covers.Delete(book.MediaType, id);
        notifications.Notify(NotificationEvent.Deleted, deleteFiles ? "Deleted with files" : "Removed from library", $"{book.AuthorName} - {book.Title}", book);
        return true;
    }

    /// <returns>Null when there is no such file, false when it could not be deleted (it then stays in the library).</returns>
    public bool? DeleteFile(int fileId)
    {
        using var connection = db.Open();
        var file = connection.QuerySingleOrDefault<BookFile>("SELECT * FROM \"BookFiles\" WHERE \"Id\" = @fileId", new { fileId });
        var book = file is null ? null : Get(file.BookId);
        if (file is null || book is null)
        {
            return null;
        }

        lock (FileLock(book.Id))
        {
            if (!TryDeleteFile(book, file.Path))
            {
                return false;
            }
        }

        connection.Execute("DELETE FROM \"BookFiles\" WHERE \"Id\" = @fileId", new { fileId });
        history.Add(HistoryEventType.FileDeleted, book.MediaType, $"{book.AuthorName} - {book.Title}", book.Id, message: file.Path);
        notifications.Notify(NotificationEvent.Deleted, "File deleted", $"{book.AuthorName} - {book.Title}\n{file.Path}", book);
        return true;
    }

    /// <summary>Replaces the book's files with newly imported ones (an upgrade deletes or recycles the old files).</summary>
    internal void ReplaceFiles(Book book, IReadOnlyList<(string Path, long Size, string Format)> imported)
    {
        var old = Files(book.Id);
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var file in old.Where(o => imported.All(i => i.Path != o.Path)))
        {
            connection.Execute("DELETE FROM \"BookFiles\" WHERE \"Id\" = @Id", new { file.Id }, transaction);
        }

        foreach (var (path, size, format) in imported)
        {
            connection.Execute("DELETE FROM \"BookFiles\" WHERE \"Path\" = @path", new { path }, transaction);
            connection.Execute("INSERT INTO \"BookFiles\" (\"BookId\", \"Path\", \"Size\", \"Format\", \"DateAdded\") VALUES (@Id, @path, @size, @format, @now)",
                new { book.Id, path, size, format, now = DateTime.UtcNow }, transaction);
        }

        transaction.Commit();
        foreach (var file in old.Where(o => imported.All(i => i.Path != o.Path)))
        {
            TryDeleteFile(book, file.Path);
        }
    }

    /// <summary>Media files of the type in a folder (recursive), as library import registers them.</summary>
    public static IReadOnlyList<(string Path, long Size, string Format)> ScanFiles(string folder, MediaType mediaType)
    {
        var formats = KnownFormats.GetValueOrDefault(mediaType) ?? [];
        return [.. new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => !f.Name.StartsWith('.') && formats.Contains(f.Extension.TrimStart('.').ToLowerInvariant()))
            .OrderBy(f => f.FullName, StringComparer.Ordinal)
            .Select(f => (f.FullName, f.Length, f.Extension.TrimStart('.').ToLowerInvariant()))];
    }

    /// <summary>
    /// Folders in a root folder that hold media but belong to no book, like Sonarr's library import.
    /// Layout Author/Title is read as author and title; a folder with media directly under the root is a title.
    /// </summary>
    public IReadOnlyList<UnmappedFolder> Unmapped(int rootFolderId)
    {
        var root = rootFolders.Get(rootFolderId);
        if (root is null || root.MediaType is not (MediaType.Book or MediaType.Audiobook) || !Directory.Exists(root.Path))
        {
            return [];
        }

        var mapped = All().Select(b => b.Path).ToHashSet(StringComparer.Ordinal);
        var result = new List<UnmappedFolder>();
        foreach (var top in Visible(root.Path))
        {
            if (mapped.Contains(top.FullName))
            {
                continue;
            }

            var direct = top.EnumerateFiles().Any(f => BookFormat(f.Name, root.MediaType));
            var children = Visible(top.FullName).ToList();
            if (direct || children.Count == 0)
            {
                Add(top, string.Empty, top.Name);
                continue;
            }

            foreach (var child in children.Where(c => !mapped.Contains(c.FullName)))
            {
                Add(child, top.Name, child.Name);
            }
        }

        return [.. result.OrderBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase)];

        void Add(DirectoryInfo folder, string author, string title)
        {
            var files = ScanFiles(folder.FullName, root.MediaType);
            if (files.Count > 0)
            {
                result.Add(new UnmappedFolder(folder.FullName, Path.GetRelativePath(root.Path, folder.FullName), author, CleanTitle(title), files.Count, files.Sum(f => f.Size)));
            }
        }
    }

    private static IEnumerable<DirectoryInfo> Visible(string path) =>
        new DirectoryInfo(path).EnumerateDirectories().Where(d => !d.Name.StartsWith('.'));

    private static bool BookFormat(string name, MediaType mediaType) =>
        KnownFormats.GetValueOrDefault(mediaType)?.Contains(Path.GetExtension(name).TrimStart('.').ToLowerInvariant()) == true;

    /// <summary>"The Martian (2014) (Unabridged)" -> "The Martian", for the metadata search.</summary>
    public static string CleanTitle(string folderName) =>
        TitleNoise().Replace(folderName, " ").Trim(' ', '-', '_', '.');

    [System.Text.RegularExpressions.GeneratedRegex(@"[\(\[]\s*(\d{4}|unabridged|abridged|retail|epub|mp3|m4b|audiobook)\s*[\)\]]|\s{2,}", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex TitleNoise();

    internal void MarkSearched(int id)
    {
        using var connection = db.Open();
        connection.Execute("UPDATE \"Books\" SET \"LastSearch\" = @now WHERE \"Id\" = @id", new { id, now = DateTime.UtcNow });
    }

    // ----- Quality profiles -----

    public IReadOnlyList<QualityProfile> Profiles()
    {
        using var connection = db.Open();
        return [.. connection.Query<QualityProfile>("SELECT * FROM \"QualityProfiles\" ORDER BY \"MediaType\", \"Name\"")];
    }

    public QualityProfile? Profile(int id) => Profiles().FirstOrDefault(p => p.Id == id);

    public (QualityProfile? Profile, Dictionary<string, string[]>? Errors) SaveProfile(int? id, QualityProfileInput input)
    {
        var errors = new Dictionary<string, string[]>();
        var formats = (input.Formats ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.ToLowerInvariant()).Distinct().ToList();
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors["name"] = ["Enter a name."];
        }

        if (!KnownFormats.TryGetValue(input.MediaType, out var known))
        {
            errors["mediaType"] = ["Choose books or audiobooks."];
        }
        else if (formats.Count == 0 || formats.Any(f => !known.Contains(f)))
        {
            errors["formats"] = [$"Choose one or more of: {string.Join(", ", known)}."];
        }

        if (input.Cutoff is null || !formats.Contains(input.Cutoff.ToLowerInvariant()))
        {
            errors["cutoff"] = ["The cutoff must be one of the allowed formats."];
        }

        if (input.MinSizeMb is < 0 || input.MaxSizeMb is < 0 || (input.MinSizeMb is { } min && input.MaxSizeMb is { } max && min > max))
        {
            errors["maxSizeMb"] = ["Sizes must be positive and the minimum not above the maximum."];
        }

        var language = string.IsNullOrWhiteSpace(input.Language) ? "any" : input.Language.Trim().ToLowerInvariant();
        if (!ReleaseLanguage.Names.ContainsKey(language))
        {
            errors["language"] = ["Choose a language from the list."];
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        using var connection = db.Open();
        var args = new
        {
            id,
            language,
            name = input.Name!.Trim(),
            mediaType = (int)input.MediaType,
            formats = string.Join(',', formats),
            cutoff = input.Cutoff!.ToLowerInvariant(),
            input.UpgradeAllowed,
            input.MinSizeMb,
            input.MaxSizeMb,
            scores = string.Join(',', QualityProfile.ParseScores(input.FormatScores).Select(s => $"{s.Key}:{s.Value}")),
            input.MinFormatScore,
            input.CutoffFormatScore,
        };
        try
        {
            id = id is null
                ? connection.ExecuteScalar<int>(
                    "INSERT INTO \"QualityProfiles\" (\"Name\", \"MediaType\", \"Formats\", \"Cutoff\", \"UpgradeAllowed\", \"MinSizeMb\", \"MaxSizeMb\", \"Language\", \"FormatScores\", \"MinFormatScore\", \"CutoffFormatScore\") " +
                    "VALUES (@name, @mediaType, @formats, @cutoff, @UpgradeAllowed, @MinSizeMb, @MaxSizeMb, @language, @scores, @MinFormatScore, @CutoffFormatScore) RETURNING \"Id\"", args)
                : connection.Execute(
                    "UPDATE \"QualityProfiles\" SET \"Name\" = @name, \"Formats\" = @formats, \"Cutoff\" = @cutoff, \"UpgradeAllowed\" = @UpgradeAllowed, " +
                    "\"MinSizeMb\" = @MinSizeMb, \"MaxSizeMb\" = @MaxSizeMb, \"Language\" = @language, " +
                    "\"FormatScores\" = @scores, \"MinFormatScore\" = @MinFormatScore, \"CutoffFormatScore\" = @CutoffFormatScore WHERE \"Id\" = @id", args) == 1 ? id : null;
        }
        catch (System.Data.Common.DbException)
        {
            return (null, new() { ["name"] = ["A profile with this name already exists."] });
        }

        return (id is { } saved ? Profile(saved) : null, null);
    }

    public string? DeleteProfile(int id)
    {
        using var connection = db.Open();
        if (connection.ExecuteScalar<int>("SELECT COUNT(*) FROM \"Books\" WHERE \"QualityProfileId\" = @id", new { id }) > 0)
        {
            return "The profile is in use by one or more books.";
        }

        return connection.Execute("DELETE FROM \"QualityProfiles\" WHERE \"Id\" = @id", new { id }) == 1 ? null : "Profile not found.";
    }

    private static int FindOrCreateAuthor(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction, AuthorMetadata author)
    {
        var foreignId = string.IsNullOrEmpty(author.ForeignId) ? null : author.ForeignId;
        var existing = connection.ExecuteScalar<int?>(
            foreignId is null
                ? "SELECT \"Id\" FROM \"Authors\" WHERE \"ForeignId\" IS NULL AND LOWER(\"Name\") = LOWER(@Name)"
                : "SELECT \"Id\" FROM \"Authors\" WHERE \"ForeignId\" = @foreignId",
            new { foreignId, author.Name }, transaction);
        // The same author from another metadata provider has another id. Two with the same name at one provider are two people.
        existing ??= foreignId is null ? null : connection.Query<(int Id, string? ForeignId)>(
                "SELECT \"Id\", \"ForeignId\" FROM \"Authors\" WHERE LOWER(\"Name\") = LOWER(@Name) ORDER BY \"Id\"", new { author.Name }, transaction)
            .Where(a => a.ForeignId?.Split(':')[0] != foreignId.Split(':')[0]).Select(a => (int?)a.Id).FirstOrDefault();
        return existing ?? connection.ExecuteScalar<int>(
            "INSERT INTO \"Authors\" (\"Name\", \"ForeignId\", \"Added\") VALUES (@Name, @foreignId, @now) RETURNING \"Id\"",
            new { author.Name, foreignId, now = DateTime.UtcNow }, transaction);
    }

    private static Book WithFormat(Book book, IEnumerable<BookFile> files, QualityProfile? profile) => book with
    {
        Added = DateTime.SpecifyKind(book.Added, DateTimeKind.Utc),
        LastSearch = book.LastSearch is { } s ? DateTime.SpecifyKind(s, DateTimeKind.Utc) : null,
        Format = files.Select(f => f.Format).OrderBy(f => profile?.Rank(f) ?? 0).FirstOrDefault(),
    };

    private bool TryDeleteFile(Book book, string path)
    {
        try
        {
            recycleBin.Delete(FileNames.Inside(book.Path, System.IO.Path.GetRelativePath(book.Path, path)));
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogWarning("Could not delete {Path}: {Error}", path, e.Message);
            return false;
        }
    }

    internal static void DeleteEmptyFolders(string path, bool includeRoot)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var child in new DirectoryInfo(path).EnumerateDirectories().Where(d => d.LinkTarget is null).ToList())
            {
                DeleteEmptyFolders(child.FullName, includeRoot: true);
            }

            if (includeRoot && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
