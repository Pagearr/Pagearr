using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

/// <summary>Searches the enabled metadata providers in priority order and falls back to the next one on failure.</summary>
public sealed class MetadataService(ProviderService providers, ILogger<MetadataService> logger)
{
    public async Task<(IReadOnlyList<BookMetadata> Results, string? Error)> SearchAsync(string term, MediaType mediaType, CancellationToken cancellationToken)
    {
        string? error = null;
        foreach (var (definition, provider, settings) in providers.Available<IMetadataProvider, IProviderSettings>(ProviderKind.Metadata).OrderByDescending(p => p.Item2.OnlyFor == mediaType))
        {
            try
            {
                var results = await provider.SearchAsync(settings, term, mediaType, cancellationToken);
                providers.RecordSuccess(definition);
                if (results.Count > 0)
                {
                    return (results, null);
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                error = $"{definition.Name}: {e.Message}";
                providers.RecordFailure(definition, e.Message);
            }
        }

        return ([], error ?? (providers.Available(ProviderKind.Metadata).Count == 0 ? "No metadata provider is enabled. Add one under Settings > Metadata." : null));
    }

    public async Task<(BookMetadata? Book, string? Error)> GetAsync(string foreignId, CancellationToken cancellationToken)
    {
        foreach (var (definition, provider, settings) in providers.Available<IMetadataProvider, IProviderSettings>(ProviderKind.Metadata))
        {
            try
            {
                if (await provider.GetAsync(settings, foreignId, cancellationToken) is { } book)
                {
                    return (book, null);
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning("{Provider} could not load {Id}: {Error}", definition.Name, foreignId, e.Message);
                return (null, $"{definition.Name}: {e.Message}");
            }
        }

        return (null, null);
    }

    /// <summary>
    /// An author id whose books can be listed: the given one, or that of the same author at another provider
    /// (Apple and Google Books only know single books). Null when nobody knows the author.
    /// </summary>
    public async Task<string?> FollowableAuthorAsync(string foreignId, string name, CancellationToken cancellationToken)
    {
        var sources = providers.Available<IMetadataProvider, IProviderSettings>(ProviderKind.Metadata).Where(p => p.Item2.AuthorPrefix is not null).ToList();
        if (sources.Any(p => foreignId.StartsWith(p.Item2.AuthorPrefix!, StringComparison.Ordinal)))
        {
            return foreignId;
        }

        foreach (var (definition, provider, settings) in sources)
        {
            try
            {
                var authors = (await provider.SearchAsync(settings, name, MediaType.Book, cancellationToken)).SelectMany(b => b.Authors);
                if (authors.FirstOrDefault(a => ReleaseTitle.Words(a.Name).SequenceEqual(ReleaseTitle.Words(name))) is { } author)
                {
                    return author.ForeignId;
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning("{Provider} could not look up {Author}: {Error}", definition.Name, name, e.Message);
            }
        }

        return null;
    }

    /// <summary>The books of a series from the provider that knows most of them: Open Library often lacks the newest ones.</summary>
    public async Task<(IReadOnlyList<BookMetadata> Works, string? Error)> SeriesAsync(string name, CancellationToken cancellationToken)
    {
        IReadOnlyList<BookMetadata> best = [];
        string? error = null;
        foreach (var (definition, provider, settings) in providers.Available<IMetadataProvider, IProviderSettings>(ProviderKind.Metadata))
        {
            try
            {
                if (await provider.WorksAsync(settings, WorkSource.Series, name, cancellationToken) is { } works && works.Count > best.Count)
                {
                    best = works;
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning("{Provider} could not load the series {Name}: {Error}", definition.Name, name, e.Message);
                error ??= $"{definition.Name}: {e.Message}";
            }
        }

        return (best, error);
    }

    public async Task<(IReadOnlyList<BookMetadata> Works, string? Error)> WorksAsync(WorkSource source, string id, CancellationToken cancellationToken)
    {
        foreach (var (definition, provider, settings) in providers.Available<IMetadataProvider, IProviderSettings>(ProviderKind.Metadata))
        {
            try
            {
                if (await provider.WorksAsync(settings, source, id, cancellationToken) is { } works)
                {
                    return (works, null);
                }
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning("{Provider} could not load the books of {Id}: {Error}", definition.Name, id, e.Message);
                return ([], $"{definition.Name}: {e.Message}");
            }
        }

        return ([], source == WorkSource.List ? "No metadata provider can read this list." : "No metadata provider knows this author or series.");
    }
}

/// <summary>Sends events to every enabled notification that wants them. Never throws: failures are logged and backed off.</summary>
public sealed class NotificationService(ProviderService providers, ILogger<NotificationService> logger)
{
    public void Notify(NotificationEvent e, string title, string body, Book? book = null) => _ = SendAllAsync(new NotificationMessage(e, title, body, book), book?.Tags);

    private async Task SendAllAsync(NotificationMessage message, string? bookTags)
    {
        IReadOnlyList<(ProviderDefinition, INotification, NotificationSettingsBase)> targets;
        try
        {
            targets = providers.Available<INotification, NotificationSettingsBase>(ProviderKind.Notification);
        }
        catch (Exception e) when (e is System.Data.Common.DbException or InvalidOperationException)
        {
            logger.LogWarning("Could not load notifications: {Error}", e.Message);
            return;
        }

        foreach (var (definition, provider, settings) in targets.Where(t => t.Item3.Wants(message.Event) && (bookTags is null || Common.Tags.Apply(t.Item1.Tags, bookTags))))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await provider.SendAsync(settings, message, timeout.Token);
                providers.RecordSuccess(definition);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
            {
                providers.RecordFailure(definition, e.Message);
            }
        }
    }
}
