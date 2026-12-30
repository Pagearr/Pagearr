using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Http;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

public sealed record ReadarrInput(string? Url, string? ApiKey, MediaType MediaType);

public sealed record ReadarrWanted(string Title, string Author);

/// <param name="Authors">Monitored authors that are not followed here yet.</param>
/// <param name="Books">Monitored books without a file that are not in the library here yet.</param>
/// <param name="WithFiles">Books that have files; the library import takes those from disk.</param>
public sealed record ReadarrLibrary(IReadOnlyList<string> Authors, IReadOnlyList<ReadarrWanted> Books, int WithFiles);

public sealed record ReadarrBookInput(string? Title, string? Author, MediaType MediaType, int RootFolderId, int QualityProfileId);

/// <summary>Moves authors and wanted books over from Readarr. Its ids are from Goodreads, so books are found again by title and author.</summary>
public sealed partial class ReadarrService(IHttpClientFactory http, BookService books, FollowService follows, MetadataService metadata)
{
    /// <summary>Only reads from Readarr. The address and key are not stored.</summary>
    public async Task<(ReadarrLibrary? Library, string? Error)> ReadAsync(ReadarrInput input, CancellationToken cancellationToken)
    {
        if (ExternalHttp.ValidateUrl(input.Url, out var url) is { } invalid)
        {
            return (null, invalid);
        }

        if (string.IsNullOrWhiteSpace(input.ApiKey))
        {
            return (null, "Enter the API key from Readarr.");
        }

        try
        {
            var authors = (await GetAsync(url!, "author", input.ApiKey, cancellationToken))
                .Select(a => (Id: a!["id"]!.GetValue<int>(), Name: a["authorName"]!.GetValue<string>(), Monitored: a["monitored"]?.GetValue<bool>() == true, New: a["monitorNewItems"]?.GetValue<string>() != "none"))
                .ToList();
            var names = authors.ToDictionary(a => a.Id, a => a.Name);
            var all = (await GetAsync(url!, "book", input.ApiKey, cancellationToken))
                .Where(b => names.ContainsKey(b!["authorId"]!.GetValue<int>()))
                .Select(b => (Wanted: new ReadarrWanted(Title(b!["title"]!.GetValue<string>()), names[b["authorId"]!.GetValue<int>()]),
                    Monitored: b["monitored"]?.GetValue<bool>() == true,
                    HasFile: b["statistics"]?["bookFileCount"]?.GetValue<int>() > 0))
                .ToList();

            var followed = follows.All().Where(f => f.Kind == WorkSource.Author && f.MediaType == input.MediaType).Select(f => Key(f.Name)).ToHashSet();
            var library = books.All(input.MediaType).Select(b => Key(b.Title, b.AuthorName)).ToHashSet();
            return (new ReadarrLibrary(
                [.. authors.Where(a => a.Monitored && a.New && !followed.Contains(Key(a.Name))).Select(a => a.Name).Order(StringComparer.OrdinalIgnoreCase)],
                [.. all.Where(b => b.Monitored && !b.HasFile && !library.Contains(Key(b.Wanted.Title, b.Wanted.Author))).Select(b => b.Wanted)
                    .DistinctBy(w => Key(w.Title, w.Author)).OrderBy(w => w.Author, StringComparer.OrdinalIgnoreCase).ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)],
                all.Count(b => b.HasFile)), null);
        }
        catch (HttpRequestException e)
        {
            return (null, e.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "Readarr did not answer in time.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException or FormatException)
        {
            return (null, "This address did not answer like Readarr. Check the URL.");
        }
    }

    public async Task<(Book? Book, string? Error)> AddBookAsync(ReadarrBookInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Author))
        {
            return (null, "Enter a title and an author.");
        }

        var (results, error) = await metadata.SearchAsync($"{input.Title.Split(':')[0]} {input.Author}", input.MediaType, cancellationToken);
        return results.FirstOrDefault(r => r.Authors.Any(a => Key(r.Title, a.Name) == Key(input.Title, input.Author))) is { } match
            ? await books.AddAsync(new AddBookRequest(match.ForeignId, input.MediaType, input.RootFolderId, input.QualityProfileId, true, false), cancellationToken)
            : (null, error ?? "No match found");
    }

    /// <summary>"Iron Gold (Red Rising Saga, #4)" is the book "Iron Gold".</summary>
    public static string Title(string title) => SeriesRegex().Replace(title, string.Empty) is { Length: > 0 } clean ? clean : title;

    /// <summary>The same for "J.R.R. Tolkien" and "J. R. R. Tolkien".</summary>
    private static string Key(string name) => string.Concat(ReleaseTitle.Words(name));

    private static string Key(string title, string author) => $"{Key(title.Split(':')[0])}|{Key(author)}";

    private async Task<JsonArray> GetAsync(Uri url, string resource, string apiKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{url.GetLeftPart(UriPartial.Path).TrimEnd('/')}/api/v1/{resource}");
        if (!request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey.Trim()))
        {
            throw new HttpRequestException("Readarr did not accept the API key.");
        }

        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException("Readarr did not accept the API key.");
        }

        return response.IsSuccessStatusCode
            ? JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!.AsArray()
            : throw new HttpRequestException($"Readarr returned {(int)response.StatusCode}");
    }

    [GeneratedRegex(@"\s*\([^()]*#[^()]*\)$")]
    private static partial Regex SeriesRegex();
}
