using Pagearr.Common;
using Pagearr.Core.Authentication;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Host;
using Pagearr.Host.Api.V1;
using Pagearr.Host.Authentication;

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
builder.Services.AddSingleton<ApiKeyService>();
builder.Services.AddSingleton<UserService>();
builder.Services.AddPagearrAuthentication(folders);
builder.Services.AddOpenApi("v1");

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/ping", () => Results.Ok(new { status = "OK" }));
app.MapOpenApi("/api/{documentName}/openapi.json").RequireAuthorization();

var api = app.MapGroup("/api/v1").RequireAuthorization().DisableCookieRedirect();
api.MapAuthEndpoints();
api.MapSystemEndpoints();
api.MapFallback(() => Results.NotFound());

app.MapFallbackToFile("index.html");

// Creates the API key on first start so it can be read from the UI.
app.Services.GetRequiredService<ApiKeyService>().Get();

app.Logger.LogInformation("Pagearr {Version} starting, config folder {ConfigDir}, database {Database}",
    BuildInfo.Version, folders.ConfigDir, database.Type);

await app.RunAsync();
return 0;

public partial class Program;
