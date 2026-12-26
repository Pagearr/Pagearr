namespace Pagearr.Host;

/// <summary>Serves index.html for every page of the web interface, with the URL base filled in.</summary>
internal static class WebInterface
{
    public static void MapWebInterface(this WebApplication app, string urlBase) =>
        app.MapFallback(async context =>
        {
            if (urlBase.Length > 0 && !context.Request.PathBase.HasValue)
            {
                // The app only works under its base, so send http://host:8585/ there, as Sonarr does.
                context.Response.Redirect(urlBase + context.Request.Path + context.Request.QueryString);
                return;
            }

            var file = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
            if (!file.Exists)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            using var reader = new StreamReader(file.CreateReadStream());
            var html = await reader.ReadToEndAsync(context.RequestAborted);
            context.Response.ContentType = "text/html; charset=utf-8";
            // The page names the current scripts, so an old copy would break after an upgrade.
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.WriteAsync(html.Replace("<base href=\"/\"", $"<base href=\"{urlBase}/\"", StringComparison.Ordinal), context.RequestAborted);
        });
}
