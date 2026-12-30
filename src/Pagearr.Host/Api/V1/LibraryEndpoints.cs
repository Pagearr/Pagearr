using Microsoft.AspNetCore.Mvc;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Jobs;
using Pagearr.Core.MediaCovers;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Podcasts;
using Pagearr.Core.RootFolders;

namespace Pagearr.Host.Api.V1;

/// <summary>Root folders, folder browsing, media management settings and podcasts.</summary>
internal static class LibraryEndpoints
{
    public sealed record AddRootFolderRequest(string? Path, MediaType MediaType);

    public sealed record DirectoryEntry(string Name, string Path);

    public sealed record FileSystemResult(string? Parent, IReadOnlyList<DirectoryEntry> Directories);

    public sealed record MonitorEpisodesRequest(int[] EpisodeIds, bool Monitored);

    public static void MapLibraryEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/rootfolder", (RootFolderService folders) => folders.All());

        api.MapPost("/rootfolder", (AddRootFolderRequest request, RootFolderService folders) =>
        {
            var (folder, error) = folders.Add(request.Path, request.MediaType);
            return error is null ? Results.Created($"/api/v1/rootfolder/{folder!.Id}", folder) : Validation("path", error);
        });

        api.MapDelete("/rootfolder/{id:int}", (int id, RootFolderService folders, PodcastService podcasts, Pagearr.Core.Books.BookService books) =>
        {
            var folder = folders.Get(id);
            if (folder is null)
            {
                return Results.NotFound();
            }

            var used = podcasts.All().Count(p => p.Path.StartsWith(folder.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                + books.All().Count(b => b.Path.StartsWith(folder.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            return used > 0
                ? Validation("rootFolder", $"{used} item(s) in the library are stored in this folder. Delete them first.")
                : folders.Delete(id) ? Results.NoContent() : Results.NotFound();
        });

        api.MapGet("/calendar", (DateTime start, DateTime end, PodcastService podcasts) =>
            end <= start || end - start > TimeSpan.FromDays(62)
                ? Validation("end", "Choose a range of at most two months.")
                : Results.Ok(podcasts.EpisodesBetween(start.ToUniversalTime(), end.ToUniversalTime())));

        api.MapGet("/calendar/book", (DateOnly start, DateOnly end, BookService books) => books.ReleasedBetween(start, end));

        api.MapGet("/watchfolder", (WatchFolderService watch) => watch.Folders());

        api.MapPost("/watchfolder", (AddRootFolderRequest request, WatchFolderService watch, TaskManager tasks) =>
        {
            var (folder, error) = watch.Add(request.Path, request.MediaType);
            if (error is not null)
            {
                return Validation("path", error);
            }

            watch.RequestScan(tasks);
            return Results.Created($"/api/v1/watchfolder/{folder!.Id}", folder);
        });

        api.MapDelete("/watchfolder/{id:int}", (int id, WatchFolderService watch) => watch.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/watchfolder/pending", (WatchFolderService watch) => watch.Pending());

        api.MapGet("/watchfolder/pending/{id:int}/files", (int id, WatchFolderService watch) =>
            watch.Files(id) is { } files ? Results.Ok(files) : Results.NotFound());

        api.MapPost("/watchfolder/pending/{id:int}/import", (int id, ManualImportRequest request, WatchFolderService watch) =>
            watch.Import(id, request.BookId, request.Paths ?? []) is { } error ? Validation("paths", error) : Results.Ok());

        api.MapDelete("/watchfolder/pending/{id:int}", (int id, WatchFolderService watch) => watch.Ignore(id) ? Results.NoContent() : Results.NotFound());

        // Lets the UI browse the server's (or container's) folders when adding a root folder, like Sonarr.
        api.MapGet("/filesystem", (string? path) =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                var roots = OperatingSystem.IsWindows()
                    ? DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new DirectoryEntry(d.Name, d.Name))
                    : Directory.GetDirectories("/").Order().Select(d => new DirectoryEntry(Path.GetFileName(d), d));
                return Results.Ok(new FileSystemResult(null, [.. roots]));
            }

            if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            {
                return Validation("path", "Folder not found.");
            }

            try
            {
                var full = Path.GetFullPath(path);
                var directories = new DirectoryInfo(full).EnumerateDirectories()
                    .Where(d => !d.Attributes.HasFlag(FileAttributes.Hidden) && !d.Name.StartsWith('.'))
                    .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(d => new DirectoryEntry(d.Name, d.FullName))
                    .ToList();
                return Results.Ok(new FileSystemResult(Directory.GetParent(full)?.FullName ?? string.Empty, directories));
            }
            catch (UnauthorizedAccessException)
            {
                return Validation("path", "Pagearr has no permission to read this folder.");
            }
        });

        api.MapGet("/config/mediamanagement", (ConfigRepository config) => config.MediaManagementOptions());

        api.MapPut("/config/mediamanagement", (MediaManagementOptions request, ConfigRepository config, RootFolderService roots, WatchFolderService watch) =>
        {
            if (request.MinimumFreeSpaceMb is < 0 or > 10_000_000)
            {
                return Validation("minimumFreeSpaceMb", "Enter a value between 0 and 10000000 MB.");
            }

            if (request.RecycleBinCleanupDays is < 0 or > 3650)
            {
                return Validation("recycleBinCleanupDays", "Enter a value between 0 and 3650 days.");
            }

            var bin = (request.RecycleBin ?? string.Empty).Trim();
            if (bin.Length > 0)
            {
                if (!Path.IsPathFullyQualified(bin) || !Directory.Exists(bin))
                {
                    return Validation("recycleBin", "Folder not found. Create it first and enter the full path.");
                }

                bin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bin));
                if (roots.All().Select(r => r.Path).Concat(watch.Folders().Select(w => w.Path)).FirstOrDefault(p => RootFolderService.SamePath(p, bin) || RootFolderService.IsInside(bin, p)) is { } library)
                {
                    return Validation("recycleBin", $"The recycle bin cannot be inside '{library}'; its files would be imported again.");
                }

                if (RootFolderService.CheckWritable(bin) is { } error)
                {
                    return Validation("recycleBin", error);
                }
            }

            var extensions = (request.ExtraFileExtensions ?? string.Empty).Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(e => e.TrimStart('.').ToLowerInvariant()).Distinct().ToList();
            if (extensions.Any(e => e.Length is 0 or > 10 || !e.All(char.IsAsciiLetterOrDigit)))
            {
                return Validation("extraFileExtensions", "Enter file extensions separated by commas, for example cue, pdf, jpg.");
            }

            var chmod = (request.ChmodFolder ?? string.Empty).Trim();
            if (!FilePermissions.IsValid(chmod))
            {
                return Validation("chmodFolder", "Enter three digits from 0 to 7, starting with 7, for example 775.");
            }

            config.Save(request with { RecycleBin = bin, ExtraFileExtensions = string.Join(',', extensions), ChmodFolder = chmod });
            return Results.Ok(config.MediaManagementOptions());
        });

        api.MapGet("/config/naming", (ConfigRepository config) => config.NamingOptions());

        api.MapPut("/config/naming", (NamingOptions request, ConfigRepository config) =>
        {
            if (BookNaming.Validate(request) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors, detail: errors.Values.First()[0]);
            }

            config.Save(request);
            return Results.Ok(config.NamingOptions());
        });

        api.MapGet("/config/naming/examples", ([AsParameters] NamingOptions options) =>
        {
            if (BookNaming.Validate(options) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors, detail: errors.Values.First()[0]);
            }

            var example = new Book { AuthorName = "Frank Herbert", Title = "Dune Messiah", Series = "Dune Chronicles", Year = 1969 };
            return Results.Ok(new
            {
                Book = BookNaming.FileNamesFor(options, example, ["original file name.epub"])[0],
                Audiobook = BookNaming.FileNamesFor(options, example, ["01 original.mp3", "02 original.mp3"])[0],
                AuthorFolder = BookNaming.AuthorFolder(options, example),
                BookFolder = BookNaming.BookFolder(options, example),
                Episode = BookNaming.EpisodeFile(options, "The Daily", "A Sunday Read", new DateTime(2026, 1, 4), "Episode") + ".mp3",
            });
        });

        var podcasts = api.MapGroup("/podcast");

        podcasts.MapGet("/", (PodcastService service) => service.All());

        podcasts.MapGet("/lookup", async (string term, PodcastSearchService search, CancellationToken cancellationToken) =>
        {
            var (results, error) = await search.SearchAsync(term, cancellationToken);
            return error is null ? Results.Ok(results) : Results.Problem(error, statusCode: StatusCodes.Status502BadGateway);
        });

        podcasts.MapGet("/{id:int}", (int id, PodcastService service) => service.Get(id) is { } p ? Results.Ok(p) : Results.NotFound());

        podcasts.MapPost("/", async (AddPodcastRequest request, PodcastService service, TaskManager tasks, CancellationToken cancellationToken) =>
        {
            var (podcast, error) = await service.AddAsync(request, cancellationToken);
            if (error is not null)
            {
                return Validation("feedUrl", error);
            }

            tasks.Push("DownloadEpisodes", podcast!.Id, "added");
            return Results.Created($"/api/v1/podcast/{podcast.Id}", podcast);
        });

        podcasts.MapPut("/{id:int}", (int id, UpdatePodcastRequest request, PodcastService service) =>
            service.Update(id, request) is { } p ? Results.Ok(p) : Results.NotFound());

        podcasts.MapDelete("/{id:int}", (int id, PodcastService service, [FromQuery] bool deleteFiles = false) =>
            service.Delete(id, deleteFiles) ? Results.NoContent() : Results.NotFound());

        podcasts.MapGet("/{id:int}/episodes", (int id, PodcastService service) =>
            service.Get(id) is null ? Results.NotFound() : Results.Ok(service.Episodes(id)));

        api.MapPut("/episode/monitor", (MonitorEpisodesRequest request, PodcastService service, TaskManager tasks) =>
        {
            if (request.EpisodeIds.Length == 0)
            {
                return Validation("episodeIds", "Choose at least one episode.");
            }

            service.SetEpisodesMonitored(request.EpisodeIds, request.Monitored);
            if (request.Monitored)
            {
                tasks.Push("DownloadEpisodes", trigger: "monitored");
            }

            return Results.NoContent();
        });

        api.MapDelete("/episode/{id:int}/file", (int id, PodcastService service) =>
            service.DeleteEpisodeFile(id, "Deleted by user") ? Results.NoContent() : Results.NotFound());

        api.MapGet("/mediacover/{type}/{id:int}", (string type, int id, MediaCoverService covers, HttpContext context) =>
        {
            if (!Enum.TryParse<MediaType>(type, ignoreCase: true, out var mediaType) || covers.Find(mediaType, id) is not { } file)
            {
                return Results.NotFound();
            }

            // Revalidate every time (cheap 304): ids are reused after a restore or a new database, and covers change on refresh.
            context.Response.Headers.CacheControl = "private, no-cache";
            return Results.File(file, MediaCoverService.ContentTypes.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream"),
                lastModified: File.GetLastWriteTimeUtc(file));
        });
    }

    internal static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, detail: message);
}
