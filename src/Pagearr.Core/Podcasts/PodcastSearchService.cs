using System.Text.Json;
using System.Text.Json.Serialization;
using Pagearr.Core.Http;

namespace Pagearr.Core.Podcasts;

public sealed record PodcastSearchResult(string Title, string? Author, string FeedUrl, string? ImageUrl, string? Genre, int? EpisodeCount, string? Source);

/// <summary>
/// Finds podcasts by name through the public iTunes Search API (no account or key needed).
/// A pasted feed URL skips the search entirely.
/// </summary>
public sealed class PodcastSearchService(ExternalHttp http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(IReadOnlyList<PodcastSearchResult> Results, string? Error)> SearchAsync(string term, CancellationToken cancellationToken)
    {
        term = term.Trim();
        if (term.Length < 2)
        {
            return ([], null);
        }

        if (ExternalHttp.ValidateUrl(term, out _) is null)
        {
            return ([new PodcastSearchResult(term, null, term, null, null, null, "RSS")], null);
        }

        var uri = new Uri($"https://itunes.apple.com/search?media=podcast&entity=podcast&limit=30&term={Uri.EscapeDataString(term)}");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var result = await http.GetAsync(uri, timeout.Token);
            var status = (int)result.Response.StatusCode;
            if (status is 403 or 429)
            {
                return ([], "Apple's podcast search is rate limiting Pagearr. Wait a minute, or paste the podcast's RSS feed URL.");
            }

            if (status is < 200 or >= 300)
            {
                return ([], $"Podcast search failed (HTTP {status}). You can paste the podcast's RSS feed URL instead.");
            }

            var bytes = await ExternalHttp.ReadLimitedAsync(result.Response, 5 * 1024 * 1024, timeout.Token);
            var response = JsonSerializer.Deserialize<ITunesResponse>(bytes, Json);
            return ([.. (response?.Results ?? [])
                .Where(r => ExternalHttp.ValidateUrl(r.FeedUrl, out _) is null && !string.IsNullOrWhiteSpace(r.CollectionName))
                .Select(r => new PodcastSearchResult(r.CollectionName!, r.ArtistName, r.FeedUrl!, r.ArtworkUrl600 ?? r.ArtworkUrl100, r.PrimaryGenreName, r.TrackCount, "iTunes"))],
                null);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ([], $"Podcast search is not reachable ({e.Message}). You can paste the podcast's RSS feed URL instead.");
        }
    }

    private sealed record ITunesResponse([property: JsonPropertyName("results")] List<ITunesResult>? Results);

    private sealed record ITunesResult(
        string? CollectionName,
        string? ArtistName,
        string? FeedUrl,
        string? ArtworkUrl100,
        string? ArtworkUrl600,
        string? PrimaryGenreName,
        int? TrackCount);
}
