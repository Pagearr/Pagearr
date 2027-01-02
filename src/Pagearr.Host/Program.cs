using Pagearr.Common;
using Pagearr.Core.Authentication;
using Pagearr.Core.Backup;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.Health;
using Pagearr.Core.History;
using Pagearr.Core.Housekeeping;
using Pagearr.Core.Http;
using Pagearr.Core.Jobs;
using Pagearr.Core.MediaCovers;
using Pagearr.Core.MediaFiles;
using Pagearr.Core.Podcasts;
using Pagearr.Core.Providers;
using Pagearr.Core.RootFolders;
using Pagearr.Host;
using Pagearr.Host.Api;
using Pagearr.Host.Api.V1;
using Pagearr.Host.Authentication;
using Pagearr.Host.Logging;

if (args.Contains("--healthcheck"))
{
    // Used by the Docker HEALTHCHECK: the runtime image has no shell or curl.
    return await HealthProbe.RunAsync(HostSettings.Port(Environment.GetEnvironmentVariable));
}

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.ListenAnyIP(HostSettings.Port(key => config[key]));
    if (config["PAGEARR_SSL_CERT_PATH"] is { Length: > 0 } certificate)
    {
        // Next to HTTP, which the container health check uses. A missing or wrong certificate stops the start.
        kestrel.ListenAnyIP(HostSettings.SslPort(key => config[key]), https => https.UseHttps(certificate, config["PAGEARR_SSL_CERT_PASSWORD"]));
    }
});
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var folders = new AppFolders(config["PAGEARR_CONFIG_DIR"]);
var database = HostSettings.Database(folders, key => config[key]);
var restored = database.Type == DatabaseType.Sqlite && BackupService.ApplyPendingRestore(folders);
// Migrations are forward only, so an existing database is backed up before a new version changes it.
MigrationService.Migrate(database, database.Type == DatabaseType.Sqlite && File.Exists(folders.MainDatabasePath)
    ? () => new BackupService(folders, new DbConnectionFactory(database), Microsoft.Extensions.Logging.Abstractions.NullLogger<BackupService>.Instance).Create("update")
    : null);

var fileLogs = new FileLoggerProvider(folders);
builder.Logging.AddProvider(fileLogs);
builder.Services.AddSingleton(fileLogs);

builder.Services.AddSingleton(folders);
builder.Services.AddSingleton(new DbConnectionFactory(database));
builder.Services.AddSingleton<ConfigRepository>();
builder.Services.AddSingleton<ApiKeyService>();
builder.Services.AddSingleton<UserService>();
ExternalHttp.Register(builder.Services);
builder.Services.AddSingleton<RootFolderService>();
builder.Services.AddSingleton<LiveUpdates>();
builder.Services.AddSingleton<HistoryService>();
builder.Services.AddSingleton<MediaCoverService>();
builder.Services.AddSingleton<RecycleBin>();
builder.Services.AddSingleton<MetadataFileService>();
builder.Services.AddSingleton<PodcastService>();
builder.Services.AddSingleton<PodcastSearchService>();
builder.Services.AddSingleton<EpisodeDownloader>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddSingleton<HealthService>();
ProviderHttp.Register(builder.Services);
foreach (var type in typeof(IProvider).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IProvider).IsAssignableFrom(t)))
{
    builder.Services.AddSingleton(typeof(IProvider), type);
}

builder.Services.AddSingleton<ProviderService>();
builder.Services.AddSingleton<MetadataService>();
builder.Services.AddSingleton<NotificationService>();
builder.Services.AddSingleton<AutoTagService>();
builder.Services.AddSingleton<BookService>();
builder.Services.AddSingleton<FollowService>();
builder.Services.AddSingleton<SeriesService>();
builder.Services.AddSingleton<ReadarrService>();
builder.Services.AddSingleton<IPagearrTask, RefreshFollowsTask>();
builder.Services.AddSingleton<CustomFormatService>();
builder.Services.AddSingleton<DelayProfileService>();
builder.Services.AddSingleton<ReleaseProfileService>();
builder.Services.AddSingleton<ReleaseService>();
builder.Services.AddSingleton<ImportService>();
builder.Services.AddSingleton<BookFileService>();
builder.Services.AddSingleton<DownloadTracker>();
builder.Services.AddSingleton<WatchFolderService>();
builder.Services.AddSingleton<IPagearrTask, ScanWatchFoldersTask>();
builder.Services.AddSingleton<IPagearrTask, CheckHealthTask>();
builder.Services.AddSingleton<IPagearrTask, RssSyncTask>();
builder.Services.AddSingleton<IPagearrTask, BookSearchTask>();
builder.Services.AddSingleton<IPagearrTask, MissingBookSearchTask>();
builder.Services.AddSingleton<IPagearrTask, RescanBooksTask>();
builder.Services.AddSingleton<IPagearrTask, RenameFilesTask>();
builder.Services.AddSingleton<IPagearrTask, CheckDownloadsTask>();
builder.Services.AddSingleton<IPagearrTask, RefreshPodcastsTask>();
builder.Services.AddSingleton<IPagearrTask, DownloadEpisodesTask>();
builder.Services.AddSingleton<IPagearrTask, BackupTask>();
builder.Services.AddSingleton<IPagearrTask, HousekeepingTask>();
builder.Services.AddSingleton<Pagearr.Core.Update.UpdateService>();
builder.Services.AddSingleton<TaskManager>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TaskManager>());
builder.Services.AddHostedService<WatchFolderMonitor>();
builder.Services.AddPagearrAuthentication(folders);
builder.Services.AddOpenApi("v1");

// Enums as camelCase strings in the API ("podcast", "queued"), as in the Arr apps; numbers are still accepted.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));

var app = builder.Build();

var urlBase = HostSettings.UrlBase(key => config[key]);
if (urlBase.Length > 0)
{
    app.UsePathBase(urlBase);
}

app.UseRequestProtection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/ping", () => Results.Ok(new { status = "OK" }));
app.MapOpenApi("/api/{documentName}/openapi.json").RequireAuthorization();

var api = app.MapGroup("/api/v1").RequireAuthorization().DisableCookieRedirect();
api.MapAuthEndpoints();
api.MapSystemEndpoints();
api.MapLibraryEndpoints();
api.MapActivityEndpoints();
api.MapProviderEndpoints();
api.MapBookEndpoints();
api.MapLiveUpdates();
api.MapFallback(() => Results.NotFound());

var arr = app.MapGroup("/arr/api/v1").RequireAuthorization().DisableCookieRedirect().ExcludeFromDescription();
arr.MapArrApi();
app.MapGroup("/arr").MapFallback(() => Results.NotFound());
app.MapGroup("/feed/v1").RequireAuthorization().DisableCookieRedirect().MapCalendarFeed();

app.MapWebInterface(urlBase);

// Creates the API key on first start so it can be read from the UI.
app.Services.GetRequiredService<ApiKeyService>().Get();

// Half-finished downloads from before a crash or restart are started again from scratch.
app.Services.GetRequiredService<EpisodeDownloader>().CleanupPartials();
if (restored)
{
    app.Logger.LogWarning("Restored the database from a backup; the previous database was kept as pagearr.db.before-restore-*");
}

app.Logger.LogInformation("Pagearr {Version} starting, config folder {ConfigDir}, database {Database}",
    BuildInfo.Version, folders.ConfigDir, database.Type);

await app.RunAsync();
return 0;

public partial class Program;
