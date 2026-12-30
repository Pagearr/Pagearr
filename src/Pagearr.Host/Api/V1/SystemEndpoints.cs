using System.Runtime.InteropServices;
using Dapper;
using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.Jobs;

namespace Pagearr.Host.Api.V1;

internal static class SystemEndpoints
{
    public sealed record SystemStatus(
        string Version,
        string RuntimeVersion,
        string OsDescription,
        string Architecture,
        bool IsDocker,
        string ConfigFolder,
        string DatabaseType,
        string DatabaseVersion,
        long MigrationVersion,
        DateTime StartTime);

    public sealed record HostConfig(string ApiKey);

    private static readonly DateTime StartTime = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();

    public static void MapSystemEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/system/status", (AppFolders folders, DbConnectionFactory db) =>
        {
            using var connection = db.Open();
            var isPostgres = db.Options.Type == DatabaseType.Postgres;
            var dbVersion = connection.ExecuteScalar<string>(isPostgres ? "SHOW server_version" : "SELECT sqlite_version()") ?? "?";
            var migration = connection.ExecuteScalar<long>("SELECT MAX(\"Version\") FROM \"VersionInfo\"");

            return new SystemStatus(
                BuildInfo.Version,
                RuntimeInformation.FrameworkDescription,
                RuntimeInformation.OSDescription,
                RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
                Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true",
                folders.ConfigDir,
                db.Options.Type.ToString(),
                dbVersion,
                migration,
                StartTime);
        });

        api.MapGet("/system/update", (Pagearr.Core.Update.UpdateService updates, bool? force, CancellationToken ct) => updates.CheckAsync(force == true, ct));

        api.MapGet("/config/backup", (ConfigRepository config) => config.BackupOptions());

        api.MapPut("/config/backup", (BackupOptions request, ConfigRepository config, TaskManager tasks) =>
        {
            if (request.IntervalDays is < 1 or > 30 || request.RetentionDays is < 1 or > 3650)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { [request.IntervalDays is < 1 or > 30 ? "intervalDays" : "retentionDays"] = ["Enter 1 to 30 days between backups, and 1 to 3650 days to keep them."] },
                    detail: "Enter 1 to 30 days between backups, and 1 to 3650 days to keep them.");
            }

            config.Save(request);
            tasks.SetInterval("Backup", request.IntervalDays * 24 * 60);
            return Results.Ok(config.BackupOptions());
        });

        api.MapGet("/config/host", (ApiKeyService apiKeys) => new HostConfig(apiKeys.Get()));

        api.MapPost("/config/host/apikey/reset", (ApiKeyService apiKeys) => new HostConfig(apiKeys.Reset()));
    }
}
