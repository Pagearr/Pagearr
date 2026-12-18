using Microsoft.Extensions.DependencyInjection;
using Pagearr.Core.Jobs;

namespace Pagearr.Core.Podcasts;

public sealed class RefreshPodcastsTask(PodcastService podcasts, IServiceProvider services) : IPagearrTask
{
    public string Name => "RefreshPodcasts";

    public string DisplayName => "Refresh Podcasts";

    public TimeSpan DefaultInterval => TimeSpan.FromHours(1);

    public async Task ExecuteAsync(int? itemId, CancellationToken cancellationToken)
    {
        var ids = itemId is { } id ? [id] : podcasts.All().Select(p => p.Id).ToList();
        foreach (var podcastId in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await podcasts.RefreshAsync(podcastId, cancellationToken);
        }

        // New episodes are downloaded right away instead of waiting for the next download run.
        services.GetRequiredService<TaskManager>().Push("DownloadEpisodes", itemId, "refresh");
    }
}

public sealed class DownloadEpisodesTask(EpisodeDownloader downloader) : IPagearrTask
{
    public string Name => "DownloadEpisodes";

    public string DisplayName => "Download Episodes";

    public TimeSpan DefaultInterval => TimeSpan.FromMinutes(15);

    public Task ExecuteAsync(int? itemId, CancellationToken cancellationToken) => downloader.DownloadWantedAsync(itemId, cancellationToken);
}
