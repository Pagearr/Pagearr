using Pagearr.Common;
using Pagearr.Core.Backup;
using Pagearr.Core.Health;
using Pagearr.Core.History;
using Pagearr.Core.Jobs;
using Pagearr.Core.Podcasts;
using Pagearr.Host.Logging;

namespace Pagearr.Host.Api.V1;

/// <summary>Commands, tasks, queue, history, health, logs and backups.</summary>
internal static class ActivityEndpoints
{
    public sealed record CommandRequest(string? Name, int? ItemId);

    public sealed record HistoryPage(int Page, int PageSize, int TotalRecords, IReadOnlyList<HistoryItem> Records);

    public sealed record LogFile(string Filename, long Size, DateTime LastWriteTime);

    public static void MapActivityEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/command", (TaskManager tasks) => tasks.Commands());

        api.MapGet("/command/{id:int}", (int id, TaskManager tasks) => tasks.Find(id) is { } c ? Results.Ok(c) : Results.NotFound());

        api.MapPost("/command", (CommandRequest request, TaskManager tasks) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name) || !tasks.IsKnown(request.Name))
            {
                return LibraryEndpoints.Validation("name", $"Unknown command '{request.Name}'.");
            }

            var command = tasks.Push(request.Name, request.ItemId);
            return Results.Created($"/api/v1/command/{command.Id}", command);
        });

        api.MapGet("/system/task", (TaskManager tasks) => tasks.ScheduledTasks());

        api.MapGet("/queue", (EpisodeDownloader downloader) => downloader.Queue());

        api.MapGet("/history", (HistoryService history, int page = 1, int pageSize = 50, string? eventType = null, string? mediaType = null, string? search = null) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 250);
            var types = (eventType ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => Enum.TryParse<HistoryEventType>(t, ignoreCase: true, out var v) ? v : (HistoryEventType?)null)
                .OfType<HistoryEventType>().ToList();
            MediaType? media = Enum.TryParse<MediaType>(mediaType, ignoreCase: true, out var m) ? m : null;
            var (records, total) = history.Page(page, pageSize, types, media, search);
            return new HistoryPage(page, pageSize, total, records);
        });

        api.MapGet("/health", (HealthService health) => health.Check());

        api.MapGet("/log/file", (FileLoggerProvider logs) =>
            new DirectoryInfo(logs.Folder).EnumerateFiles("pagearr.*.txt")
                .OrderByDescending(f => f.Name)
                .Select(f => new LogFile(f.Name, f.Length, f.LastWriteTimeUtc)));

        api.MapGet("/log/file/{filename}", (string filename, FileLoggerProvider logs) =>
        {
            // Only names from the list above: no paths.
            var file = new DirectoryInfo(logs.Folder).EnumerateFiles("pagearr.*.txt").FirstOrDefault(f => f.Name == filename);
            if (file is null)
            {
                return Results.NotFound();
            }

            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Results.Text(reader.ReadToEnd(), "text/plain");
        });

        api.MapGet("/system/backup", (BackupService backups) => backups.All());

        api.MapPost("/system/backup", (BackupService backups) =>
            backups.Supported ? Results.Ok(backups.Create("manual")) : LibraryEndpoints.Validation("backup", "Pagearr only backs up SQLite databases. Back up PostgreSQL with pg_dump."));

        api.MapGet("/system/backup/{name}", (string name, BackupService backups) =>
            backups.Find(name) is { } path ? Results.File(path, "application/zip", name) : Results.NotFound());

        api.MapDelete("/system/backup/{name}", (string name, BackupService backups) =>
            backups.Delete(name) ? Results.NoContent() : Results.NotFound());

        api.MapPost("/system/backup/restore/{name}", (string name, BackupService backups) =>
        {
            if (backups.Find(name) is not { } path)
            {
                return Results.NotFound();
            }

            using var stream = File.OpenRead(path);
            return backups.StageRestore(stream) is { } error ? LibraryEndpoints.Validation("backup", error) : Results.Ok(new { restartRequired = true });
        });

        api.MapPost("/system/backup/restore/upload", async (IFormFile file, BackupService backups) =>
        {
            await using var stream = file.OpenReadStream();
            return backups.StageRestore(stream) is { } error ? LibraryEndpoints.Validation("backup", error) : Results.Ok(new { restartRequired = true });
        }).DisableAntiforgery();

        api.MapPost("/system/restart", (IHostApplicationLifetime lifetime) =>
        {
            // Docker's restart policy (or the service manager) starts Pagearr again.
            lifetime.StopApplication();
            return Results.Accepted();
        });
    }
}
