using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace Pagearr.Host.Test;

/// <summary>Runs the real app against a fresh SQLite database in a temp folder.</summary>
internal sealed class PagearrFactory : WebApplicationFactory<Program>
{
    private static readonly Lock EnvLock = new();

    public PagearrFactory()
    {
        ConfigDir = Directory.CreateTempSubdirectory("pagearr-host-").FullName;
    }

    public string ConfigDir { get; }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads PAGEARR_CONFIG_DIR before the host is built, so it must come from the environment.
        lock (EnvLock)
        {
            Environment.SetEnvironmentVariable("PAGEARR_CONFIG_DIR", ConfigDir);
            try
            {
                return base.CreateHost(builder);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PAGEARR_CONFIG_DIR", null);
            }
        }
    }

    public HttpClient CreateCookieClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
}
