using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Providers;

/// <summary>A saved integration: which implementation, its settings and its health.</summary>
public sealed record ProviderDefinition
{
    public int Id { get; init; }

    public ProviderKind Kind { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Implementation { get; init; } = string.Empty;

    public bool Enabled { get; init; }

    /// <summary>1 is tried first, as in Sonarr (default 25).</summary>
    public int Priority { get; init; } = 25;

    public string? LastError { get; init; }

    public DateTime? LastFailure { get; init; }

    public int FailureCount { get; init; }

    public DateTime? DisabledUntil { get; init; }

    /// <summary>Indexers: new releases are fetched by RSS sync.</summary>
    public bool EnableRss { get; init; } = true;

    /// <summary>Indexers: used by automatic (scheduled) search.</summary>
    public bool EnableAutomaticSearch { get; init; } = true;

    /// <summary>Indexers: used by manual search on a book page.</summary>
    public bool EnableInteractiveSearch { get; init; } = true;

    /// <summary>Indexers: send grabs to this download client (0 = first enabled for the protocol).</summary>
    public int DownloadClientId { get; init; }

    /// <summary>Download clients: remove from the client after import.</summary>
    public bool RemoveCompletedDownloads { get; init; } = true;

    /// <summary>Download clients: remove failed downloads from the client.</summary>
    public bool RemoveFailedDownloads { get; init; } = true;

    public string Tags { get; init; } = string.Empty;

    /// <summary>Deserialized settings with secrets decrypted. Not serialized to the API directly.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IProviderSettings Settings { get; init; } = null!;

    [System.Text.Json.Serialization.JsonIgnore]
    public IProvider Provider { get; init; } = null!;

    public bool IsAvailable => Enabled && (DisabledUntil is null || DisabledUntil <= DateTime.UtcNow);
}

/// <summary>Input from the API: values keyed by camelCase field name.</summary>
public sealed record ProviderInput(
    string? Name,
    string? Implementation,
    bool Enabled,
    int Priority,
    Dictionary<string, JsonElement>? Fields,
    bool? EnableAutomaticSearch = null,
    bool? EnableInteractiveSearch = null,
    int? DownloadClientId = null,
    bool? RemoveCompletedDownloads = null,
    bool? RemoveFailedDownloads = null,
    bool? EnableRss = null,
    string? Tags = null);

public sealed record ProviderTestResult(int Id, string Name, bool IsValid, string? Message);

public sealed class ProviderValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception(errors.Values.SelectMany(v => v).FirstOrDefault() ?? "Invalid settings.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// Stores and loads integrations for all kinds (indexers, download clients, notifications, metadata),
/// like Sonarr's ProviderFactory + ProviderRepository + ProviderStatusService. Secrets (password-type
/// fields) are encrypted with ASP.NET Data Protection; the keys live in the config folder.
/// </summary>
public sealed class ProviderService(
    IEnumerable<IProvider> providers,
    DbConnectionFactory db,
    IDataProtectionProvider protection,
    ILogger<ProviderService> logger)
{
    private const string EncryptedPrefix = "enc:";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1),
        TimeSpan.FromHours(3), TimeSpan.FromHours(6), TimeSpan.FromHours(12), TimeSpan.FromHours(24),
    ];

    private readonly IReadOnlyList<IProvider> _providers = [.. providers];
    private readonly IDataProtector _protector = protection.CreateProtector("Pagearr.Providers.Secrets");

    public IReadOnlyList<IProvider> Implementations(ProviderKind kind) => [.. _providers.Where(p => p.Kind == kind)];

    public IProvider? Implementation(ProviderKind kind, string? implementation) =>
        _providers.FirstOrDefault(p => p.Kind == kind && string.Equals(p.Implementation, implementation, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<ProviderDefinition> All(ProviderKind kind)
    {
        using var connection = db.Open();
        return [.. connection.Query<Row>("SELECT * FROM \"Providers\" WHERE \"Kind\" = @kind ORDER BY \"Priority\", \"Name\"", new { kind = (int)kind })
            .Select(Load)
            .OfType<ProviderDefinition>()];
    }

    public ProviderDefinition? Get(ProviderKind kind, int id) => All(kind).FirstOrDefault(d => d.Id == id);

    /// <summary>Enabled and not backed off after failures, best priority first.</summary>
    public IReadOnlyList<ProviderDefinition> Available(ProviderKind kind) => [.. All(kind).Where(d => d.IsAvailable)];

    public IReadOnlyList<(ProviderDefinition Definition, T Provider, TSettings Settings)> Available<T, TSettings>(ProviderKind kind)
        where T : class
        where TSettings : class =>
        [.. Available(kind).Where(d => d.Provider is T && d.Settings is TSettings).Select(d => (d, (T)d.Provider, (TSettings)d.Settings))];

    public IProviderSettings DefaultSettings(IProvider provider) => (IProviderSettings)Activator.CreateInstance(provider.SettingsType)!;

    public ProviderDefinition Create(ProviderKind kind, ProviderInput input)
    {
        var (provider, settings) = Build(kind, input, existing: null);
        using var connection = db.Open();
        var id = connection.ExecuteScalar<int>(
            """
            INSERT INTO "Providers" ("Kind", "Name", "Implementation", "Settings", "Enabled", "Priority", "FailureCount",
                "EnableRss", "EnableAutomaticSearch", "EnableInteractiveSearch", "DownloadClientId", "RemoveCompletedDownloads", "RemoveFailedDownloads", "Tags")
            VALUES (@kind, @name, @implementation, @settings, @Enabled, @priority, 0,
                @rss, @auto, @interactive, @clientId, @removeCompleted, @removeFailed, @tags) RETURNING "Id"
            """,
            new
            {
                kind = (int)kind,
                name = input.Name!.Trim(),
                implementation = provider.Implementation,
                settings = Serialize(settings),
                input.Enabled,
                priority = Priority(input),
                rss = input.EnableRss ?? true,
                auto = input.EnableAutomaticSearch ?? true,
                interactive = input.EnableInteractiveSearch ?? true,
                clientId = input.DownloadClientId ?? 0,
                removeCompleted = input.RemoveCompletedDownloads ?? true,
                removeFailed = input.RemoveFailedDownloads ?? true,
                tags = Common.Tags.Normalize(input.Tags),
            });
        return Get(kind, id)!;
    }

    public ProviderDefinition? Update(ProviderKind kind, int id, ProviderInput input)
    {
        var existing = Get(kind, id);
        if (existing is null)
        {
            return null;
        }

        var (_, settings) = Build(kind, input with { Implementation = existing.Implementation }, existing);
        using var connection = db.Open();
        // Saving clears the failure backoff, so a fixed setting takes effect at once.
        connection.Execute(
            """
            UPDATE "Providers" SET "Name" = @name, "Settings" = @settings, "Enabled" = @Enabled, "Priority" = @priority,
                "FailureCount" = 0, "DisabledUntil" = NULL, "LastError" = NULL,
                "EnableRss" = @rss, "EnableAutomaticSearch" = @auto, "EnableInteractiveSearch" = @interactive, "DownloadClientId" = @clientId,
                "RemoveCompletedDownloads" = @removeCompleted, "RemoveFailedDownloads" = @removeFailed, "Tags" = @tags
            WHERE "Id" = @id
            """,
            new
            {
                id,
                name = input.Name!.Trim(),
                settings = Serialize(settings),
                input.Enabled,
                priority = Priority(input),
                rss = input.EnableRss ?? existing.EnableRss,
                auto = input.EnableAutomaticSearch ?? existing.EnableAutomaticSearch,
                interactive = input.EnableInteractiveSearch ?? existing.EnableInteractiveSearch,
                clientId = input.DownloadClientId ?? existing.DownloadClientId,
                removeCompleted = input.RemoveCompletedDownloads ?? existing.RemoveCompletedDownloads,
                removeFailed = input.RemoveFailedDownloads ?? existing.RemoveFailedDownloads,
                tags = input.Tags is null ? existing.Tags : Common.Tags.Normalize(input.Tags),
            });
        return Get(kind, id);
    }

    public bool Delete(ProviderKind kind, int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"Providers\" WHERE \"Id\" = @id AND \"Kind\" = @kind", new { id, kind = (int)kind }) == 1;
    }

    /// <summary>Tests unsaved input (or a saved one when <paramref name="id"/> is set, for masked secrets).</summary>
    public async Task<string?> TestAsync(ProviderKind kind, ProviderInput input, int? id, CancellationToken cancellationToken)
    {
        var existing = id is { } i ? Get(kind, i) : null;
        var (provider, settings) = Build(kind, existing is null ? input : input with { Implementation = existing.Implementation }, existing);
        return await TestAsync(provider, settings, cancellationToken);
    }

    /// <summary>Tests every enabled integration of a kind; the ones that answer are no longer paused.</summary>
    public async Task<IReadOnlyList<ProviderTestResult>> TestAllAsync(ProviderKind kind, CancellationToken cancellationToken) =>
        await Task.WhenAll(All(kind).Where(d => d.Enabled).Select(async d =>
        {
            var error = await TestAsync(d.Provider, d.Settings, cancellationToken);
            if (error is null)
            {
                RecordSuccess(d);
            }

            return new ProviderTestResult(d.Id, d.Name, error is null, error);
        }));

    private static async Task<string?> TestAsync(IProvider provider, IProviderSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            return await provider.TestAsync(settings, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or System.Xml.XmlException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return e is OperationCanceledException ? "No answer within the time limit." : $"Connection failed: {e.Message}";
        }
    }

    public void RecordSuccess(ProviderDefinition definition)
    {
        if (definition.FailureCount == 0 && definition.LastError is null)
        {
            return;
        }

        using var connection = db.Open();
        connection.Execute("UPDATE \"Providers\" SET \"FailureCount\" = 0, \"DisabledUntil\" = NULL, \"LastError\" = NULL WHERE \"Id\" = @Id", new { definition.Id });
    }

    /// <summary>Escalating backoff (5 min up to 24 h) so a broken integration is not hammered.</summary>
    public void RecordFailure(ProviderDefinition definition, string error)
    {
        var failures = definition.FailureCount + 1;
        var until = DateTime.UtcNow + Backoff[Math.Min(failures, Backoff.Length) - 1];
        using var connection = db.Open();
        connection.Execute(
            "UPDATE \"Providers\" SET \"FailureCount\" = @failures, \"LastFailure\" = @now, \"DisabledUntil\" = @until, \"LastError\" = @error WHERE \"Id\" = @Id",
            new { definition.Id, failures, now = DateTime.UtcNow, until, error });
        logger.LogWarning("{Kind} {Name} failed ({Error}); not used again before {Until:u}", definition.Kind, definition.Name, error, until);
    }

    private (IProvider Provider, IProviderSettings Settings) Build(ProviderKind kind, ProviderInput input, ProviderDefinition? existing)
    {
        var errors = new Dictionary<string, List<string>>();
        void Error(string field, string message) => (errors.TryGetValue(field, out var list) ? list : errors[field] = []).Add(message);

        var provider = Implementation(kind, input.Implementation);
        if (provider is null)
        {
            throw new ProviderValidationException(new Dictionary<string, string[]> { ["implementation"] = [$"Unknown implementation '{input.Implementation}'."] });
        }

        if (string.IsNullOrWhiteSpace(input.Name))
        {
            Error("name", "Enter a name.");
        }
        else if (All(kind).Any(d => d.Id != existing?.Id && string.Equals(d.Name, input.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Error("name", "The name is already in use.");
        }

        var settings = existing?.Settings is { } old && old.GetType() == provider.SettingsType
            ? Clone(old)
            : DefaultSettings(provider);
        foreach (var (property, field) in ProviderFields.Of(provider.SettingsType))
        {
            var name = ProviderFields.CamelCase(property.Name);
            if (input.Fields?.TryGetValue(name, out var value) == true)
            {
                if (ProviderFields.IsSecret(field) && value.ValueKind == JsonValueKind.String && value.GetString() == ProviderFields.SecretPlaceholder)
                {
                    continue;
                }

                try
                {
                    property.SetValue(settings, value.ValueKind == JsonValueKind.Null ? null : value.Deserialize(property.PropertyType, Json));
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
                {
                    Error(name, $"{field.Label} has an invalid value.");
                    continue;
                }
            }

            var current = property.GetValue(settings);
            if (field.Required && (current is null || (current is string s && string.IsNullOrWhiteSpace(s))))
            {
                Error(name, $"{field.Label} is required.");
            }
            else if (field.Type == FieldType.Url && current is string url && url.Length > 0 &&
                     (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            {
                Error(name, $"{field.Label} must be a full http:// or https:// address.");
            }
        }

        foreach (var (field, message) in settings.Validate())
        {
            Error(field, message);
        }

        if (errors.Count > 0)
        {
            throw new ProviderValidationException(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }

        return (provider, settings);
    }

    private ProviderDefinition? Load(Row row)
    {
        var provider = Implementation((ProviderKind)row.Kind, row.Implementation);
        if (provider is null)
        {
            logger.LogWarning("Skipping {Name}: implementation {Implementation} no longer exists", row.Name, row.Implementation);
            return null;
        }

        IProviderSettings settings;
        try
        {
            var node = JsonNode.Parse(row.Settings) as JsonObject ?? [];
            foreach (var (property, field) in ProviderFields.Of(provider.SettingsType).Where(f => ProviderFields.IsSecret(f.Field)))
            {
                var key = ProviderFields.CamelCase(property.Name);
                if (node[key]?.GetValue<string>() is { } stored && stored.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
                {
                    node[key] = _protector.Unprotect(stored[EncryptedPrefix.Length..]);
                }
            }

            settings = (IProviderSettings)(node.Deserialize(provider.SettingsType, Json) ?? DefaultSettings(provider));
        }
        catch (Exception e) when (e is JsonException or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            // Lost keys (e.g. a restored database without the keys folder): keep the entry, ask for secrets again.
            logger.LogWarning("Could not read settings of {Name}: {Error}. Re-enter its password or API key.", row.Name, e.Message);
            settings = DefaultSettings(provider);
        }

        return new ProviderDefinition
        {
            Id = row.Id,
            Kind = (ProviderKind)row.Kind,
            Name = row.Name,
            Implementation = provider.Implementation,
            Enabled = row.Enabled,
            Priority = row.Priority,
            LastError = row.LastError,
            LastFailure = row.LastFailure is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null,
            FailureCount = row.FailureCount,
            DisabledUntil = row.DisabledUntil is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null,
            EnableRss = row.EnableRss,
            EnableAutomaticSearch = row.EnableAutomaticSearch,
            EnableInteractiveSearch = row.EnableInteractiveSearch,
            DownloadClientId = row.DownloadClientId,
            RemoveCompletedDownloads = row.RemoveCompletedDownloads,
            RemoveFailedDownloads = row.RemoveFailedDownloads,
            Tags = row.Tags,
            Settings = settings,
            Provider = provider,
        };
    }

    private string Serialize(IProviderSettings settings)
    {
        var node = JsonSerializer.SerializeToNode(settings, settings.GetType(), Json)!.AsObject();
        foreach (var (property, _) in ProviderFields.Of(settings.GetType()).Where(f => ProviderFields.IsSecret(f.Field)))
        {
            var key = ProviderFields.CamelCase(property.Name);
            if (node[key]?.GetValue<string>() is { Length: > 0 } secret)
            {
                node[key] = EncryptedPrefix + _protector.Protect(secret);
            }
        }

        return node.ToJsonString();
    }

    private static IProviderSettings Clone(IProviderSettings settings) =>
        (IProviderSettings)JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, settings.GetType(), Json), settings.GetType(), Json)!;

    private static int Priority(ProviderInput input) => input.Priority is >= 1 and <= 50 ? input.Priority : 25;

    private sealed class Row
    {
        public int Id { get; set; }

        public int Kind { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Implementation { get; set; } = string.Empty;

        public string Settings { get; set; } = "{}";

        public bool Enabled { get; set; }

        public int Priority { get; set; }

        public string? LastError { get; set; }

        public DateTime? LastFailure { get; set; }

        public int FailureCount { get; set; }

        public DateTime? DisabledUntil { get; set; }

        public bool EnableRss { get; set; }

        public bool EnableAutomaticSearch { get; set; }

        public bool EnableInteractiveSearch { get; set; }

        public int DownloadClientId { get; set; }

        public bool RemoveCompletedDownloads { get; set; }

        public bool RemoveFailedDownloads { get; set; }

        public string Tags { get; set; } = string.Empty;
    }
}
