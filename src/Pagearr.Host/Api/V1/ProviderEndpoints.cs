using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Jobs;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Providers;

namespace Pagearr.Host.Api.V1;

/// <summary>
/// /indexer, /downloadclient, /notification and /metadata share one shape, like Sonarr's ProviderControllerBase:
/// list, schema (one template per implementation), create, update, delete and test.
/// </summary>
internal static class ProviderEndpoints
{
    public sealed record ProviderResource(
        int Id,
        string Name,
        string Implementation,
        string ImplementationName,
        string? InfoLink,
        bool Enabled,
        int Priority,
        string? LastError,
        DateTime? DisabledUntil,
        IReadOnlyList<FieldSchema> Fields,
        string? Protocol,
        bool EnableRss,
        bool EnableAutomaticSearch,
        bool EnableInteractiveSearch,
        int DownloadClientId,
        bool RemoveCompletedDownloads,
        bool RemoveFailedDownloads,
        string Tags,
        IReadOnlyList<PresetResource> Presets);

    public sealed record PresetResource(string Name, IReadOnlyList<FieldSchema> Fields);

    public sealed record TestResult(bool IsValid, string? Message);

    public static void MapProviderEndpoints(this RouteGroupBuilder api)
    {
        Map(api, "/indexer", ProviderKind.Indexer);
        Map(api, "/downloadclient", ProviderKind.DownloadClient);
        Map(api, "/notification", ProviderKind.Notification);
        Map(api, "/metadata", ProviderKind.Metadata);

        api.MapGet("/config/downloadclient", (ConfigRepository config) => config.DownloadClientOptions());
        api.MapPut("/config/downloadclient", (DownloadClientOptions options, ConfigRepository config) =>
        {
            config.Save(options);
            return options;
        });
        api.MapGet("/config/indexer", (ConfigRepository config) => config.IndexerOptions());
        api.MapPut("/config/indexer", (IndexerOptions options, ConfigRepository config, TaskManager tasks) =>
        {
            if (options.MinimumAgeMinutes < 0 || options.RetentionDays < 0 || options.MaximumSizeMb < 0)
            {
                return LibraryEndpoints.Validation("options", "Values cannot be negative. Use 0 for no limit.");
            }

            if (options.RssSyncIntervalMinutes is not (0 or (>= 10 and <= 120)))
            {
                return LibraryEndpoints.Validation("rssSyncIntervalMinutes", "Enter 10 to 120 minutes, or 0 to turn RSS sync off.");
            }

            config.Save(options);
            tasks.SetInterval("RssSync", options.RssSyncIntervalMinutes);
            return Results.Ok(options);
        });
    }

    private static void Map(RouteGroupBuilder api, string route, ProviderKind kind)
    {
        api.MapGet(route, (ProviderService providers) => providers.All(kind).Select(Resource));

        api.MapGet(route + "/schema", (ProviderService providers) => providers.Implementations(kind).Select(p =>
            new ProviderResource(0, p.DisplayName, p.Implementation, p.DisplayName, p.InfoLink, true, 25, null, null,
                ProviderFields.Schema(providers.DefaultSettings(p), maskSecrets: false), p.ProtocolName, true, true, true, 0, true, true, string.Empty,
                [.. p.Presets.Select(preset => new PresetResource(preset.Name, ProviderFields.Schema(providers.DefaultSettings(p), maskSecrets: false)
                    .Select(field => preset.Fields.TryGetValue(field.Name, out var value) ? field with { Value = value } : field).ToList()))])));

        api.MapGet(route + "/{id:int}", (int id, ProviderService providers) =>
            providers.Get(kind, id) is { } d ? Results.Ok(Resource(d)) : Results.NotFound());

        api.MapPost(route, (ProviderInput input, ProviderService providers) =>
            Validated(() =>
            {
                var created = providers.Create(kind, input);
                return Results.Created($"/api/v1{route}/{created.Id}", Resource(created));
            }));

        api.MapPut(route + "/{id:int}", (int id, ProviderInput input, ProviderService providers) =>
            Validated(() => providers.Update(kind, id, input) is { } d ? Results.Ok(Resource(d)) : Results.NotFound()));

        api.MapDelete(route + "/{id:int}", (int id, ProviderService providers) =>
            providers.Delete(kind, id) ? Results.Ok() : Results.NotFound());

        api.MapPost(route + "/testall", (ProviderService providers, CancellationToken ct) => providers.TestAllAsync(kind, ct));

        api.MapPost(route + "/test", async (ProviderInput input, int? id, ProviderService providers, CancellationToken ct) =>
            await ValidatedAsync(async () =>
            {
                var error = await providers.TestAsync(kind, input, id, ct);
                return Results.Ok(new TestResult(error is null, error));
            }));
    }

    private static ProviderResource Resource(ProviderDefinition d) =>
        new(d.Id, d.Name, d.Implementation, d.Provider.DisplayName, d.Provider.InfoLink, d.Enabled, d.Priority, d.LastError,
            d.DisabledUntil > DateTime.UtcNow ? d.DisabledUntil : null, ProviderFields.Schema(d.Settings, maskSecrets: true), d.Provider.ProtocolName,
            d.EnableRss, d.EnableAutomaticSearch, d.EnableInteractiveSearch, d.DownloadClientId, d.RemoveCompletedDownloads, d.RemoveFailedDownloads, d.Tags, []);

    private static IResult Validated(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (ProviderValidationException e)
        {
            return Results.ValidationProblem(e.Errors.ToDictionary(x => x.Key, x => x.Value), detail: e.Message);
        }
    }

    private static async Task<IResult> ValidatedAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (ProviderValidationException e)
        {
            return Results.ValidationProblem(e.Errors.ToDictionary(x => x.Key, x => x.Value), detail: e.Message);
        }
    }
}

/// <summary>Books and audiobooks (same endpoints, filtered by mediaType) and quality profiles.</summary>
internal static class BookEndpoints
{
    /// <summary>No errors and no item: the id does not exist.</summary>
    private static IResult SavedRule((AutoTag? Rule, Dictionary<string, string[]>? Errors) result, BookService books)
    {
        if (result.Rule is not null)
        {
            books.ApplyAutoTags();
        }

        return Saved(result);
    }

    private static IResult Saved<T>((T? Item, Dictionary<string, string[]>? Errors) result)
        where T : class =>
        result.Item is not null ? Results.Ok(result.Item) : result.Errors is not null ? Results.ValidationProblem(result.Errors) : Results.NotFound();

    public static void MapBookEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/book", (string? mediaType, string? foreignId, BookService books) =>
            books.All(ParseMediaType(mediaType)).Where(b => foreignId is null || b.ForeignId == foreignId));

        api.MapGet("/book/lookup", async (string? term, string? mediaType, MetadataService metadata, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                return LibraryEndpoints.Validation("term", "Enter a title, author or ISBN.");
            }

            var (results, error) = await metadata.SearchAsync(term.Trim(), ParseMediaType(mediaType) ?? MediaType.Book, ct);
            return error is not null && results.Count == 0 ? LibraryEndpoints.Validation("term", error) : Results.Ok(results);
        });

        api.MapPost("/book", async (AddBookRequest request, BookService books, TaskManager tasks, CancellationToken ct) =>
        {
            var (book, error) = await books.AddAsync(request, ct);
            if (book is null)
            {
                return LibraryEndpoints.Validation("book", error!);
            }

            if (request.SearchNow)
            {
                tasks.Push("BookSearch", book.Id, "added");
            }

            return Results.Created($"/api/v1/book/{book.Id}", book);
        });

        api.MapGet("/series", async (string? name, string? mediaType, SeriesService series, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(name)
                ? LibraryEndpoints.Validation("name", "Enter the name of a series.")
                : Results.Ok(await series.GetAsync(name.Trim(), ParseMediaType(mediaType) ?? MediaType.Book, ct)));

        api.MapGet("/follow", (FollowService follows) => follows.All());

        api.MapPost("/follow", async (FollowInput input, FollowService follows, TaskManager tasks, CancellationToken ct) =>
        {
            var (follow, error) = await follows.AddAsync(input, ct);
            if (follow is null)
            {
                return LibraryEndpoints.Validation("follow", error!);
            }

            tasks.Push("RefreshAuthors", follow.Id, "added");
            return Results.Created($"/api/v1/follow/{follow.Id}", follow);
        });

        api.MapDelete("/follow/{id:int}", (int id, FollowService follows) => follows.Delete(id) ? Results.Ok() : Results.NotFound());

        api.MapPost("/readarr/library", async (ReadarrInput input, ReadarrService readarr, CancellationToken ct) =>
        {
            var (library, error) = await readarr.ReadAsync(input, ct);
            return library is null ? LibraryEndpoints.Validation("url", error!) : Results.Ok(library);
        });

        api.MapPost("/readarr/book", async (ReadarrBookInput input, ReadarrService readarr, CancellationToken ct) =>
        {
            var (book, error) = await readarr.AddBookAsync(input, ct);
            return book is null ? LibraryEndpoints.Validation("book", error!) : Results.Created($"/api/v1/book/{book.Id}", book);
        });

        api.MapPut("/book/editor", (BookEditorRequest request, BookService books) =>
            books.UpdateMany(request) is { } error ? LibraryEndpoints.Validation("bookIds", error) : Results.NoContent());

        api.MapPost("/book/editor/delete", (DeleteBooksRequest request, BookService books) =>
        {
            foreach (var id in request.BookIds ?? [])
            {
                books.Delete(id, request.DeleteFiles);
            }

            return Results.NoContent();
        });

        api.MapGet("/book/unmapped", (int rootFolderId, BookService books) => books.Unmapped(rootFolderId));

        api.MapGet("/book/{id:int}", (int id, BookService books) => books.Get(id) is { } b ? Results.Ok(b) : Results.NotFound());

        api.MapPut("/book/{id:int}", (int id, UpdateBookRequest request, BookService books) =>
            books.Update(id, request) is { } b ? Results.Ok(b) : LibraryEndpoints.Validation("qualityProfileId", "Book or profile not found."));

        api.MapPut("/book/{id:int}/details", async (int id, BookDetailsRequest request, BookService books, CancellationToken ct) =>
            books.Get(id) is null ? Results.NotFound()
            : await books.UpdateDetailsAsync(id, request, ct) is { } error ? LibraryEndpoints.Validation(error.Field, error.Message)
            : Results.Ok(books.Get(id)));

        // Everything the source knows about one search result, to fill in the details of a book.
        api.MapGet("/book/lookup/details", async (string? foreignId, MetadataService metadata, CancellationToken ct) =>
        {
            var (book, error) = await metadata.GetAsync(foreignId ?? string.Empty, ct);
            return book is null ? LibraryEndpoints.Validation("foreignId", error ?? "The book was not found at the metadata provider.") : Results.Ok(book);
        });

        api.MapDelete("/book/{id:int}", (int id, bool? deleteFiles, BookService books) =>
            books.Delete(id, deleteFiles == true) ? Results.Ok() : Results.NotFound());

        api.MapGet("/book/{id:int}/files", (int id, BookService books) => books.Files(id));

        api.MapDelete("/bookfile/{id:int}", (int id, BookService books) => books.DeleteFile(id) switch
        {
            true => Results.Ok(),
            false => LibraryEndpoints.Validation("file", "The file could not be deleted. See System > Log Files."),
            null => Results.NotFound(),
        });

        api.MapPut("/bookfile/move", (MoveFilesRequest request, BookService books, BookFileService files) =>
        {
            if (books.Get(request.FromBookId) is not { } source || books.Get(request.ToBookId) is not { } target)
            {
                return Results.NotFound();
            }

            return files.MoveTo(target, source, request.BookFileIds ?? []) is { } error ? LibraryEndpoints.Validation("files", error) : Results.NoContent();
        });

        api.MapGet("/rename", (int bookId, BookService books, BookFileService files) =>
            books.Get(bookId) is { } book ? Results.Ok(files.Preview(book)) : Results.NotFound());

        api.MapGet("/release", async (int bookId, BookService books, ReleaseService releases, CancellationToken ct) =>
        {
            if (books.Get(bookId) is not { } book)
            {
                return Results.NotFound();
            }

            var (decisions, errors) = await releases.SearchAsync(book, ct);
            return Results.Ok(new { decisions, errors });
        });

        api.MapPost("/release", async (GrabRequest request, ReleaseService releases, TaskManager tasks, CancellationToken ct) =>
        {
            var error = await releases.GrabAsync(request, ct);
            return error is null ? Results.Ok() : LibraryEndpoints.Validation("release", error);
        });

        api.MapGet("/queue/book", (DownloadTracker tracker) => tracker.Queue());

        api.MapDelete("/queue/book/{id:int}", async (int id, bool? removeFromClient, bool? blocklist, DownloadTracker tracker, CancellationToken ct) =>
            await tracker.RemoveAsync(id, removeFromClient != false, blocklist == true, ct) ? Results.Ok() : Results.NotFound());

        api.MapPost("/queue/book/{id:int}/pause", async (int id, DownloadTracker tracker, CancellationToken ct) =>
            await tracker.SetPausedAsync(id, true, ct) is { } error ? LibraryEndpoints.Validation("id", error) : Results.Ok());

        api.MapPost("/queue/book/{id:int}/resume", async (int id, DownloadTracker tracker, CancellationToken ct) =>
            await tracker.SetPausedAsync(id, false, ct) is { } error ? LibraryEndpoints.Validation("id", error) : Results.Ok());

        api.MapPost("/queue/book/{id:int}/retry", (int id, DownloadTracker tracker, TaskManager tasks) =>
        {
            if (!tracker.RetryImport(id))
            {
                return Results.NotFound();
            }

            tasks.Push("CheckDownloads", null);
            return Results.Ok();
        });

        api.MapGet("/queue/book/{id:int}/import", (int id, DownloadTracker tracker) =>
        {
            var (source, files, error) = tracker.ManualImportFiles(id);
            return error is null ? Results.Ok(new { source, files }) : LibraryEndpoints.Validation("id", error);
        });

        api.MapPost("/queue/book/{id:int}/import", async (int id, ManualImportRequest request, DownloadTracker tracker, CancellationToken ct) =>
            await tracker.ManualImportAsync(id, request.BookId, request.Paths ?? [], ct) is { } error ? LibraryEndpoints.Validation("paths", error) : Results.Ok());

        api.MapGet("/remotepathmapping", (DownloadTracker tracker) => tracker.Mappings());

        api.MapPost("/remotepathmapping", (RemotePathMapping input, DownloadTracker tracker) =>
        {
            var (mapping, error) = tracker.AddMapping(input.Host, input.RemotePath, input.LocalPath);
            return mapping is null ? LibraryEndpoints.Validation("localPath", error!) : Results.Created($"/api/v1/remotepathmapping/{mapping.Id}", mapping);
        });

        api.MapDelete("/remotepathmapping/{id:int}", (int id, DownloadTracker tracker) => tracker.DeleteMapping(id) ? Results.Ok() : Results.NotFound());

        api.MapGet("/blocklist", (DownloadTracker tracker) => tracker.BlocklistItems());

        api.MapDelete("/blocklist/{id:int}", (int id, DownloadTracker tracker) => tracker.DeleteBlocklistItem(id) ? Results.Ok() : Results.NotFound());

        api.MapGet("/qualityprofile", (BookService books) => books.Profiles());

        api.MapGet("/language", () => ReleaseLanguage.Names.Select(l => new { Code = l.Key, l.Value }));

        api.MapGet("/customformat", (CustomFormatService formats) => formats.All());
        api.MapPost("/customformat", (CustomFormatInput input, CustomFormatService formats) => Saved(formats.Save(null, input)));
        api.MapPut("/customformat/{id:int}", (int id, CustomFormatInput input, CustomFormatService formats) => Saved(formats.Save(id, input)));
        api.MapDelete("/customformat/{id:int}", (int id, CustomFormatService formats) => formats.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/delayprofile", (DelayProfileService delays) => delays.All());
        api.MapPost("/delayprofile", (DelayProfile input, DelayProfileService delays) => Saved(delays.Save(null, input)));
        api.MapPut("/delayprofile/{id:int}", (int id, DelayProfile input, DelayProfileService delays) => Saved(delays.Save(id, input)));
        api.MapDelete("/delayprofile/{id:int}", (int id, DelayProfileService delays) => delays.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/autotagging", (AutoTagService rules) => rules.All());
        api.MapPost("/autotagging", (AutoTag input, AutoTagService rules, BookService books) => SavedRule(rules.Save(null, input), books));
        api.MapPut("/autotagging/{id:int}", (int id, AutoTag input, AutoTagService rules, BookService books) => SavedRule(rules.Save(id, input), books));
        api.MapDelete("/autotagging/{id:int}", (int id, AutoTagService rules) => rules.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/queue/pending", (DelayProfileService delays) => delays.Pending().Select(p => new { p.Id, p.BookId, p.Title, p.Added, p.Release.Indexer, p.Release.Protocol }));
        api.MapDelete("/queue/pending/{id:int}", (int id, DelayProfileService delays) => delays.DeletePending(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/tag", (BookService books, ProviderService providers, ReleaseProfileService releases, DelayProfileService delays, FollowService follows, AutoTagService rules) =>
            books.All().Select(b => (b.Tags, Use: "books"))
                .Concat(Enum.GetValues<ProviderKind>().Where(k => k != ProviderKind.Metadata).SelectMany(k => providers.All(k).Select(p => (p.Tags, Use: k switch
                {
                    ProviderKind.Indexer => "indexers",
                    ProviderKind.DownloadClient => "download clients",
                    _ => "notifications",
                }))))
                .Concat(releases.All().Select(p => (p.Tags, Use: "release profiles")))
                .Concat(delays.All().Select(p => (p.Tags, Use: "delay profiles")))
                .Concat(follows.All().Select(f => (f.Tags, Use: "followed")))
                .Concat(rules.All().Select(r => (r.Tags, Use: "auto tagging rules")))
                .SelectMany(x => Tags.List(x.Tags).Select(label => (label, x.Use)))
                .GroupBy(x => x.label).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new { Label = g.Key, Uses = g.GroupBy(x => x.Use).Select(u => new { Name = u.Key, Count = u.Count() }) }));

        api.MapGet("/releaseprofile", (ReleaseProfileService profiles) => profiles.All());

        api.MapPost("/releaseprofile", (ReleaseProfileInput input, ReleaseProfileService profiles) =>
        {
            var (profile, errors) = profiles.Save(null, input);
            return profile is null ? Results.ValidationProblem(errors!) : Results.Created($"/api/v1/releaseprofile/{profile.Id}", profile);
        });

        api.MapPut("/releaseprofile/{id:int}", (int id, ReleaseProfileInput input, ReleaseProfileService profiles) =>
        {
            var (profile, errors) = profiles.Save(id, input);
            return profile is not null ? Results.Ok(profile) : errors is not null ? Results.ValidationProblem(errors) : Results.NotFound();
        });

        api.MapDelete("/releaseprofile/{id:int}", (int id, ReleaseProfileService profiles) =>
            profiles.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/qualityprofile/formats", () => BookService.KnownFormats.ToDictionary(k => k.Key.ToString().ToLowerInvariant(), k => k.Value));

        api.MapPost("/qualityprofile", (QualityProfileInput input, BookService books) =>
        {
            var (profile, errors) = books.SaveProfile(null, input);
            return profile is null ? Results.ValidationProblem(errors!) : Results.Created($"/api/v1/qualityprofile/{profile.Id}", profile);
        });

        api.MapPut("/qualityprofile/{id:int}", (int id, QualityProfileInput input, BookService books) =>
        {
            var (profile, errors) = books.SaveProfile(id, input);
            return profile is null ? (errors is null ? Results.NotFound() : Results.ValidationProblem(errors)) : Results.Ok(profile);
        });

        api.MapDelete("/qualityprofile/{id:int}", (int id, BookService books) =>
            books.DeleteProfile(id) is { } error ? LibraryEndpoints.Validation("qualityProfile", error) : Results.Ok());
    }

    // Query strings use the same lower-case names as JSON ("book", "audiobook").
    private static MediaType? ParseMediaType(string? value) =>
        Enum.TryParse<MediaType>(value, ignoreCase: true, out var type) ? type : null;
}

public sealed record MoveFilesRequest(int FromBookId, int ToBookId, IReadOnlyList<int>? BookFileIds);
