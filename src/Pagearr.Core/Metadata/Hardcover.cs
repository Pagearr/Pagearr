using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Metadata;

public sealed class HardcoverSettings : IProviderSettings
{
    [Field(0, "API Token", Type = FieldType.Password, Required = true, HelpText = "Create one on hardcover.app under Settings > Hardcover API. Read access is enough. It stops working when it expires.")]
    public string ApiToken { get; set; } = string.Empty;
}

/// <summary>Books, authors, series and public lists from Hardcover's GraphQL API.</summary>
public sealed partial class Hardcover(IHttpClientFactory http) : Provider<HardcoverSettings>, IMetadataProvider
{
    private const string Prefix = "hardcover:";
    private const string Source = "Hardcover";

    // Without books that were merged into another, parts of books and collections.
    private const string RealBook = "canonical_id: {_is_null: true}, is_partial_book: {_eq: false}, compilation: {_eq: false}";

    public const string BookFields = """
        fragment Book on books {
          id title subtitle description release_date release_year alternative_titles
          image { url }
          contributions(where: {contributor_role: {slug: {_eq: "author"}}}) { author { id name } }
          featured_book_series { series { name } }
          default_ebook_edition { isbn_13 language { code3 } }
          default_physical_edition { isbn_13 language { code3 } }
        }
        """;

    public const string SearchQuery = "query($term: String!) { search(query: $term, query_type: \"Book\", per_page: 25) { ids error } }";

    public const string IsbnQuery = "query($isbn: String!) { editions(where: {_or: [{isbn_13: {_eq: $isbn}}, {isbn_10: {_eq: $isbn}}]}, limit: 5) { book_id } }";

    public const string BooksQuery = "query($ids: [Int!]!) { books(where: {id: {_in: $ids}}) { ...Book } } " + BookFields;

    public const string AuthorQuery = "query($id: Int!) { contributions(where: {author_id: {_eq: $id}, contributable_type: {_eq: \"Book\"}, contributor_role: {slug: {_eq: \"author\"}}, book: {" + RealBook + "}}, order_by: {book: {users_count: desc}}, limit: 100) { book { ...Book } } } " + BookFields;

    public const string SeriesQuery = "query($name: String!) { series(where: {name: {_eq: $name}, canonical_id: {_is_null: true}}, order_by: {books_count: desc}, limit: 1) { book_series(where: {compilation: {_eq: false}, book: {" + RealBook + "}}, order_by: [{position: asc}, {book: {users_count: desc}}], limit: 100) { position book { ...Book } } } } " + BookFields;

    public const string ListQuery = "query($user: citext!, $slug: String!) { lists(where: {slug: {_eq: $slug}, user: {username: {_eq: $user}}}, limit: 1) { list_books(order_by: {position: asc}, limit: 100) { book { ...Book } } } } " + BookFields;

    public override ProviderKind Kind => ProviderKind.Metadata;

    public override string DisplayName => "Hardcover";

    public override string? InfoLink => "https://hardcover.app";

    public string? AuthorPrefix => Prefix;

    public async Task<IReadOnlyList<BookMetadata>> SearchAsync(IProviderSettings settings, string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        var s = (HardcoverSettings)settings;
        var isbn = term.Replace("-", "").Replace(" ", "");
        IEnumerable<int> ids;
        if (IsbnRegex().IsMatch(isbn))
        {
            ids = Items((await QueryAsync(s, IsbnQuery, new { isbn }, cancellationToken))["editions"]).Select(e => e["book_id"]!.GetValue<int>());
        }
        else
        {
            var search = (await QueryAsync(s, SearchQuery, new { term }, cancellationToken))["search"];
            if (search?["error"]?.GetValue<string>() is { Length: > 0 } error)
            {
                throw new HttpRequestException($"Hardcover: {error}");
            }

            ids = Items(search?["ids"]).Select(i => i.GetValue<int>());
        }

        return await BooksAsync(s, [.. ids.Distinct()], cancellationToken);
    }

    public async Task<BookMetadata?> GetAsync(IProviderSettings settings, string foreignId, CancellationToken cancellationToken) =>
        Id(foreignId) is { } id ? (await BooksAsync((HardcoverSettings)settings, [id], cancellationToken)).FirstOrDefault() : null;

    public async Task<IReadOnlyList<BookMetadata>?> WorksAsync(IProviderSettings settings, WorkSource source, string id, CancellationToken cancellationToken)
    {
        var s = (HardcoverSettings)settings;
        switch (source)
        {
            case WorkSource.Author when Id(id) is { } author:
                return OneLanguage(Items((await QueryAsync(s, AuthorQuery, new { id = author }, cancellationToken))["contributions"]).Select(c => Book(c["book"])));

            case WorkSource.Series:
                if (Items((await QueryAsync(s, SeriesQuery, new { name = id }, cancellationToken))["series"]).FirstOrDefault() is not { } series)
                {
                    return null;
                }

                // Several books at one position are translations; the one most people read comes first.
                return OneLanguage(Items(series["book_series"]).DistinctBy(b => b["position"]?.ToString() ?? "book" + b["book"]?["id"])
                    .Select(b => Book(b["book"]) is { } book ? book with { SeriesPosition = b["position"]?.ToString() } : null));

            case WorkSource.List when ListRegex().Match(id) is { Success: true } list:
                var found = Items((await QueryAsync(s, ListQuery, new { user = list.Groups["user"].Value, slug = list.Groups["slug"].Value }, cancellationToken))["lists"]).FirstOrDefault()
                    ?? throw new HttpRequestException("The list was not found. It must be public.");
                return [.. Items(found["list_books"]).Select(b => Book(b["book"])).OfType<BookMetadata>()];

            default:
                return null;
        }
    }

    /// <summary>Whether the address is a list on Hardcover.</summary>
    public static bool IsList(string address) => ListRegex().IsMatch(address);

    protected override async Task<string?> TestAsync(HardcoverSettings settings, CancellationToken cancellationToken)
    {
        await QueryAsync(settings, SearchQuery, new { term = "hobbit" }, cancellationToken);
        return null;
    }

    private static int? Id(string foreignId) =>
        foreignId.StartsWith(Prefix, StringComparison.Ordinal) && int.TryParse(foreignId[Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static IEnumerable<JsonNode> Items(JsonNode? array) => (array as JsonArray ?? []).OfType<JsonNode>();

    private async Task<IReadOnlyList<BookMetadata>> BooksAsync(HardcoverSettings settings, IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var books = Items((await QueryAsync(settings, BooksQuery, new { ids }, cancellationToken))["books"]).Select(Book).OfType<BookMetadata>().ToDictionary(b => b.ForeignId);
        return [.. ids.Select(i => books.GetValueOrDefault(Prefix + i)).OfType<BookMetadata>()];
    }

    /// <summary>Leaves out books in another language than most of them, and later books with a title that was already there.</summary>
    private static IReadOnlyList<BookMetadata> OneLanguage(IEnumerable<BookMetadata?> all)
    {
        var books = all.OfType<BookMetadata>().ToList();
        var language = books.Where(b => b.Language is not null).GroupBy(b => b.Language).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        return [.. books.Where(b => b.Language is null || b.Language == language).DistinctBy(b => string.Join(' ', ReleaseTitle.Words(b.Title)))];
    }

    private static BookMetadata? Book(JsonNode? book)
    {
        if (book?["id"]?.GetValue<int>() is not { } id || book["title"]?.GetValue<string>() is not { Length: > 0 } title)
        {
            return null;
        }

        JsonNode?[] editions = [book["default_ebook_edition"], book["default_physical_edition"]];
        var subtitle = book["subtitle"]?.GetValue<string>();
        return new BookMetadata(
            Prefix + id,
            string.IsNullOrWhiteSpace(subtitle) || title.Contains(subtitle, StringComparison.OrdinalIgnoreCase) ? title : $"{title}: {subtitle}",
            [.. Items(book["contributions"]).Select(c => c["author"]).OfType<JsonNode>().Select(a => new AuthorMetadata(Prefix + a["id"], a["name"]!.GetValue<string>())).DistinctBy(a => a.ForeignId)],
            book["release_year"]?.GetValue<int>(),
            [.. editions.Select(e => e?["isbn_13"]?.GetValue<string>()).OfType<string>().Distinct()],
            book["description"]?.GetValue<string>(),
            book["image"]?["url"]?.GetValue<string>(),
            editions.Select(e => e?["language"]?["code3"]?.GetValue<string>()).FirstOrDefault(l => l is not null),
            book["featured_book_series"]?["series"]?["name"]?.GetValue<string>(),
            Source)
        {
            AlternateTitles = ReleaseTitle.Alternates(title, Items(book["alternative_titles"]).OfType<JsonValue>().Select(t => t.TryGetValue<string>(out var text) ? text : null).OfType<string>()),
            // 1 January nearly always means that only the year is known.
            ReleaseDate = DateOnly.TryParseExact(book["release_date"]?.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.DayOfYear > 1 ? day : null,
        };
    }

    private async Task<JsonNode> QueryAsync(HardcoverSettings settings, string query, object variables, CancellationToken cancellationToken)
    {
        // The site shows the token with "Bearer " in front.
        var token = settings.ApiToken.Trim();
        token = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token[7..].Trim() : token;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.hardcover.app/v1/graphql") { Content = JsonContent.Create(new { query, variables }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.CreateClient(ProviderHttp.ClientName).SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException("Hardcover did not accept the API token. It may have expired.");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException("Hardcover is rate limiting Pagearr. Try again later.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Hardcover returned {(int)response.StatusCode}");
        }

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return json?["data"] ?? throw new HttpRequestException($"Hardcover: {Items(json?["errors"]).FirstOrDefault()?["message"] ?? "empty answer"}");
    }

    [GeneratedRegex(@"^(\d{9}[\dXx]|\d{13})$")]
    private static partial Regex IsbnRegex();

    [GeneratedRegex(@"^https://hardcover\.app/@(?<user>[^/?#]+)/lists/(?<slug>[^/?#]+)/?$")]
    private static partial Regex ListRegex();
}
