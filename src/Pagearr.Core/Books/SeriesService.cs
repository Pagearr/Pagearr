using System.Globalization;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

/// <param name="Position">Place in the series, null when the source does not say.</param>
/// <param name="BookId">The book in the library, null when it is not there.</param>
public sealed record SeriesBook(string ForeignId, string Title, string Author, int? Year, string? Position, int? BookId);

/// <param name="Source">Where the list of books came from, null when no metadata provider knows the series.</param>
public sealed record SeriesBooks(string Name, string? Source, string? Error, IReadOnlyList<SeriesBook> Books);

/// <summary>Every book of a series next to what the library has, as Sonarr shows the episodes of a season.</summary>
public sealed class SeriesService(BookService books, MetadataService metadata)
{
    public async Task<SeriesBooks> GetAsync(string name, MediaType mediaType, CancellationToken cancellationToken)
    {
        var (works, error) = await metadata.SeriesAsync(name, cancellationToken);
        var library = books.All(mediaType);
        var all = works.Select(w => new SeriesBook(w.ForeignId, w.Title, string.Join(", ", w.Authors.Select(a => a.Name)), w.Year, w.SeriesPosition, library.FirstOrDefault(b => IsSame(b, w))?.Id)).ToList();

        // Books the source does not list, such as a new one or one added by hand.
        var listed = all.Select(b => b.BookId).ToHashSet();
        all.AddRange(library.Where(b => string.Equals(b.Series, name, StringComparison.OrdinalIgnoreCase) && !listed.Contains(b.Id))
            .Select(b => new SeriesBook(b.ForeignId, b.Title, b.AuthorName, b.Year, null, b.Id)));

        return new SeriesBooks(name, works.FirstOrDefault()?.Source, error,
            [.. all.OrderBy(b => decimal.TryParse(b.Position, NumberStyles.Number, CultureInfo.InvariantCulture, out var place) ? place : decimal.MaxValue).ThenBy(b => b.Year ?? int.MaxValue)]);
    }

    private static bool IsSame(Book book, BookMetadata work) =>
        book.ForeignId == work.ForeignId
        || (FollowService.SameAuthor(book.AuthorName, work) && book.AlternateTitleList.Prepend(book.Title).Any(title => FollowService.SameTitle(title, work.Title)));
}
