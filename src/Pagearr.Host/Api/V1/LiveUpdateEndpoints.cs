using Pagearr.Core.Jobs;

namespace Pagearr.Host.Api.V1;

/// <summary>Server-sent events: one "changed" message whenever a command ends or something is added to the history.</summary>
internal static class LiveUpdateEndpoints
{
    public static void MapLiveUpdates(this RouteGroupBuilder api) =>
        api.MapGet("/events", async (HttpContext context, LiveUpdates updates, IHostApplicationLifetime lifetime) =>
        {
            // Open streams must not hold back a shutdown.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            var channel = updates.Listen();
            try
            {
                await SendAsync(": connected\n\n");
                while (true)
                {
                    var changed = channel.Reader.WaitToReadAsync(stop.Token).AsTask();
                    while (await Task.WhenAny(changed, Task.Delay(TimeSpan.FromSeconds(25), stop.Token)) != changed)
                    {
                        // Keeps proxies from closing a quiet connection.
                        await SendAsync(": ping\n\n");
                    }

                    await changed;
                    channel.Reader.TryRead(out _);
                    await SendAsync("data: changed\n\n");
                    await Task.Delay(TimeSpan.FromSeconds(1), stop.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException)
            {
                // The browser left or Pagearr is stopping.
            }
            finally
            {
                updates.Stop(channel);
            }

            async Task SendAsync(string text)
            {
                await context.Response.WriteAsync(text, stop.Token);
                await context.Response.Body.FlushAsync(stop.Token);
            }
        }).ExcludeFromDescription();
}
