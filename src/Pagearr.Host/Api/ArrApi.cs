using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Indexers;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;
using Pagearr.Core.RootFolders;

namespace Pagearr.Host.Api;

/// <summary>
/// The part of the Arr API (v1 for books) that indexer managers and dashboards use, under /arr. With it such programs
/// work with Pagearr as they are. Pagearr's own API is /api/v1; the shapes differ, which is why this one is separate.
/// </summary>
internal static class ArrApi
{
    private static readonly string[] Implementations = [nameof(Newznab), nameof(Torznab)];

    public sealed record Field(string Name, object? Value, string Type = "textbox", bool Advanced = false, string? Label = null, int Order = 0);

    public sealed record FieldInput(string? Name, JsonElement Value);

    public sealed record Indexer(
        int Id, string Name, bool EnableRss, bool EnableAutomaticSearch, bool EnableInteractiveSearch, int Priority, string Implementation,
        string ImplementationName, string ConfigContract, string? InfoLink, string? Protocol, bool SupportsRss, bool SupportsSearch,
        int DownloadClientId, IReadOnlyList<int> Tags, IReadOnlyList<Field> Fields);

    public sealed record IndexerInput(
        int Id, string? Name, bool EnableRss, bool EnableAutomaticSearch, bool EnableInteractiveSearch, int Priority, string? Implementation,
        int? DownloadClientId, IReadOnlyList<int>? Tags, IReadOnlyList<FieldInput>? Fields);

    public static void MapArrApi(this RouteGroupBuilder api)
    {
        api.MapGet("/system/status", () => new
        {
            appName = "Pagearr",
            instanceName = "Pagearr",
            version = BuildInfo.Version.Split('+', '-')[0],
            isProduction = true,
            authentication = "forms",
            urlBase = string.Empty,
        });

        MapIndexers(api);

        api.MapGet("/tag", (ProviderService providers, BookService books) => Labels(providers, books).Select(label => new { id = TagId(label), label }));
        api.MapGet("/health", (Core.Health.HealthService health) => health.Check().Select(h => new { h.Source, h.Type, h.Message }));
        api.MapGet("/rootfolder", (RootFolderService folders) => folders.All().Where(f => f.MediaType != MediaType.Podcast)
            .Select(f => new { f.Id, name = f.Path, f.Path, f.Accessible, f.FreeSpace, f.TotalSpace, mediaType = f.MediaType }));
        api.MapGet("/qualityprofile", (BookService books) => books.Profiles().Select(p => new { p.Id, p.Name, p.UpgradeAllowed, mediaType = p.MediaType }));

        api.MapGet("/book", (BookService books) => books.All().Select(Book));
        api.MapGet("/wanted/missing", (BookService books, int page = 1, int pageSize = 10) =>
        {
            var missing = books.All().Where(b => b.Monitored && b.FileCount == 0).ToList();
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 1000);
            return new { page, pageSize, totalRecords = missing.Count, records = missing.Skip((page - 1) * pageSize).Take(pageSize).Select(Book) };
        });
        api.MapGet("/queue/status", (DownloadTracker tracker) =>
        {
            var queue = tracker.Queue();
            return new { totalCount = queue.Count, count = queue.Count, unknownCount = 0, errors = false, warnings = queue.Any(q => q.Status == "importBlocked"), unknownErrors = false, unknownWarnings = false };
        });

        // Books whose release day is known, and podcast episodes.
        api.MapGet("/calendar", (PodcastService podcasts, BookService books, DateTime? start, DateTime? end) =>
        {
            var from = (start ?? DateTime.UtcNow.Date).ToUniversalTime();
            var names = podcasts.All().ToDictionary(p => p.Id, p => p.Title);
            var to = end?.ToUniversalTime() ?? from.AddDays(2);
            var released = books.ReleasedBetween(DateOnly.FromDateTime(from), DateOnly.FromDateTime(to)).Select(Book);
            return released.Concat(podcasts.EpisodesBetween(from, to).Select(e => (object)new
            {
                e.Id,
                e.Title,
                releaseDate = e.PublishDate,
                e.Monitored,
                author = new { id = e.PodcastId, authorName = names.GetValueOrDefault(e.PodcastId, string.Empty) },
                statistics = new { bookFileCount = e.FilePath is null ? 0 : 1, bookCount = 1 },
            }));
        });
    }

    private static void MapIndexers(RouteGroupBuilder api)
    {
        api.MapGet("/indexer", (ProviderService providers) => providers.All(ProviderKind.Indexer).Where(IsNewznab).Select(Resource));

        api.MapGet("/indexer/schema", (ProviderService providers) => providers.Implementations(ProviderKind.Indexer)
            .Where(p => Implementations.Contains(p.Implementation))
            .Select(p => Resource(new ProviderDefinition { Name = string.Empty, Implementation = p.Implementation, Provider = p, Settings = providers.DefaultSettings(p) })));

        api.MapGet("/indexer/{id:int}", (int id, ProviderService providers) => Find(providers, id) is { } d ? Results.Ok(Resource(d)) : Results.NotFound());

        api.MapPost("/indexer", (IndexerInput input, ProviderService providers, BookService books) =>
            Validated(() => Results.Created("/arr/api/v1/indexer", Resource(providers.Create(ProviderKind.Indexer, Input(input, null, providers, books))))));

        api.MapPut("/indexer/{id:int}", (int id, IndexerInput input, ProviderService providers, BookService books) =>
            Validated(() => Find(providers, id) is { } existing && providers.Update(ProviderKind.Indexer, id, Input(input, existing, providers, books)) is { } d
                ? Results.Accepted(null, Resource(d))
                : Results.NotFound()));

        api.MapDelete("/indexer/{id:int}", (int id, ProviderService providers) =>
            Find(providers, id) is not null && providers.Delete(ProviderKind.Indexer, id) ? Results.Ok(new { }) : Results.NotFound());

        api.MapPost("/indexer/test", async (IndexerInput input, ProviderService providers, BookService books, CancellationToken ct) =>
        {
            try
            {
                var existing = input.Id > 0 ? Find(providers, input.Id) : null;
                var error = await providers.TestAsync(ProviderKind.Indexer, Input(input, existing, providers, books), existing?.Id, ct);
                return error is null ? Results.Ok(new { }) : Failure(("baseUrl", error));
            }
            catch (ProviderValidationException e)
            {
                return Failure(e);
            }
        });
    }

    private static bool IsNewznab(ProviderDefinition d) => Implementations.Contains(d.Implementation);

    private static ProviderDefinition? Find(ProviderService providers, int id) => providers.Get(ProviderKind.Indexer, id) is { } d && IsNewznab(d) ? d : null;

    private static Indexer Resource(ProviderDefinition d)
    {
        var s = (NewznabSettings)d.Settings;
        var categories = $"{s.AudiobookCategories},{s.Categories}".Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => int.TryParse(c, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(c => c > 0).Distinct().Order().ToArray();
        var fields = new List<Field>
        {
            new("baseUrl", s.BaseUrl, Label: "URL"),
            new("apiPath", s.ApiPath, Advanced: true, Label: "API Path"),
            new("apiKey", s.ApiKey.Length > 0 ? ProviderFields.SecretPlaceholder : string.Empty, Label: "API Key"),
            new("categories", categories, "select", Label: "Categories"),
            new("additionalParameters", s.AdditionalParameters, Advanced: true, Label: "Additional Parameters"),
        };
        if (s is TorznabSettings t)
        {
            fields.Add(new("minimumSeeders", t.MinimumSeeders, "number", true, "Minimum Seeders"));
            fields.Add(new("seedCriteria.seedRatio", t.SeedRatio, "textbox", true, "Seed Ratio"));
            fields.Add(new("seedCriteria.seedTime", t.SeedTime, "number", true, "Seed Time"));
        }

        return new Indexer(d.Id, d.Name, d.Enabled && d.EnableRss, d.Enabled && d.EnableAutomaticSearch, d.Enabled && d.EnableInteractiveSearch, d.Priority,
            d.Implementation, d.Provider.DisplayName, d.Implementation + "Settings", d.Provider.InfoLink, d.Provider.ProtocolName, true, true,
            d.DownloadClientId, [.. Tags.List(d.Tags).Select(TagId)], [.. fields.Select((f, i) => f with { Order = i })]);
    }

    private static ProviderInput Input(IndexerInput input, ProviderDefinition? existing, ProviderService providers, BookService books)
    {
        if (!Implementations.Contains(input.Implementation))
        {
            throw new ProviderValidationException(new Dictionary<string, string[]> { ["implementation"] = ["Only Newznab and Torznab are supported."] });
        }

        var fields = new Dictionary<string, JsonElement>();
        foreach (var field in input.Fields ?? [])
        {
            switch (field.Name)
            {
                case "baseUrl" or "apiPath" or "apiKey" or "additionalParameters" or "minimumSeeders" when field.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined):
                    fields[field.Name] = field.Value;
                    break;
                case "seedCriteria.seedRatio":
                    fields["seedRatio"] = OrNull(field.Value);
                    break;
                case "seedCriteria.seedTime":
                    fields["seedTime"] = OrNull(field.Value);
                    break;
                case "categories" when field.Value.ValueKind == JsonValueKind.Array:
                    // One list for both kinds here; Pagearr searches books and audiobooks in their own categories.
                    var ids = field.Value.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Number).Select(c => c.GetInt32()).ToList();
                    fields["audiobookCategories"] = Join(ids.Where(c => c / 1000 == BookCategories.Audiobook / 1000));
                    fields["categories"] = Join(ids.Where(c => c / 1000 != BookCategories.Audiobook / 1000));
                    break;
            }
        }

        var wanted = (input.Tags ?? []).ToHashSet();
        return new ProviderInput(input.Name, input.Implementation, input.EnableRss || input.EnableAutomaticSearch || input.EnableInteractiveSearch,
            input.Priority, fields, input.EnableAutomaticSearch, input.EnableInteractiveSearch, input.DownloadClientId ?? existing?.DownloadClientId,
            EnableRss: input.EnableRss, Tags: string.Join(',', Labels(providers, books).Where(label => wanted.Contains(TagId(label)))));
    }

    /// <summary>Clients leave "value" out when it is empty.</summary>
    private static JsonElement OrNull(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? JsonSerializer.SerializeToElement<object?>(null) : value;

    private static JsonElement Join(IEnumerable<int> ids) => JsonSerializer.SerializeToElement(string.Join(',', ids));

    private static IReadOnlyList<string> Labels(ProviderService providers, BookService books) =>
        Tags.List(string.Join(',', providers.All(ProviderKind.Indexer).Select(p => p.Tags).Concat(books.All().Select(b => b.Tags))));

    /// <summary>Pagearr's tags have no number, the Arr API wants one: FNV-1a of the label, so it is always the same.</summary>
    internal static int TagId(string label) => (int)(Encoding.UTF8.GetBytes(label).Aggregate(2166136261u, (hash, b) => unchecked((hash ^ b) * 16777619u)) & 0x7FFFFFFF);

    private static object Book(Book b) => new
    {
        b.Id,
        b.Title,
        foreignBookId = b.ForeignId,
        b.AuthorId,
        author = new { id = b.AuthorId, b.AuthorName, foreignAuthorId = b.AuthorForeignId },
        b.Monitored,
        mediaType = b.MediaType,
        b.Added,
        releaseDate = b.ReleaseDate is { } day ? day + "T00:00:00Z" : b.Year is { } year ? $"{year:0000}-01-01T00:00:00Z" : null,
        statistics = new { bookFileCount = b.FileCount, bookCount = 1, totalBookCount = 1, b.SizeOnDisk, percentOfBooks = b.FileCount > 0 ? 100 : 0 },
    };

    private static IResult Validated(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (ProviderValidationException e)
        {
            return Failure(e);
        }
    }

    private static IResult Failure(ProviderValidationException e) => Failure([.. e.Errors.SelectMany(x => x.Value.Select(message => (x.Key, message)))]);

    /// <summary>The Arr apps answer with a list of property and message.</summary>
    private static IResult Failure(params (string Property, string Message)[] errors) =>
        Results.Json(errors.Select(e => new { propertyName = e.Property, errorMessage = e.Message, severity = "error" }), statusCode: StatusCodes.Status400BadRequest);
}
