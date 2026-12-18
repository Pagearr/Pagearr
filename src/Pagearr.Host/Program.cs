using Pagearr.Common;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Host;

if (args.Contains("--healthcheck"))
{
    // Used by the Docker HEALTHCHECK: the runtime image has no shell or curl.
    return await HealthProbe.RunAsync(HostSettings.Port(Environment.GetEnvironmentVariable));
}

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(HostSettings.Port(key => config[key])));
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var folders = new AppFolders(config["PAGEARR_CONFIG_DIR"]);
var database = HostSettings.Database(folders, key => config[key]);
MigrationService.Migrate(database);

builder.Services.AddSingleton(folders);
builder.Services.AddSingleton(new DbConnectionFactory(database));
builder.Services.AddSingleton<ConfigRepository>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/ping", () => Results.Ok(new { status = "OK" }));
app.MapFallbackToFile("index.html");

app.Logger.LogInformation("Pagearr {Version} starting, config folder {ConfigDir}, database {Database}",
    BuildInfo.Version, folders.ConfigDir, database.Type);

await app.RunAsync();
return 0;

public partial class Program;
