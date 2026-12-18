using System.Reflection;

namespace Pagearr.Core.Providers;

/// <summary>The kinds of configurable integrations, each with its own Settings page (Sonarr's ThingiProvider).</summary>
public enum ProviderKind
{
    Indexer = 1,
    DownloadClient = 2,
    Notification = 3,
    Metadata = 4,
}

public enum FieldType
{
    Textbox,
    Password,
    Number,
    Checkbox,
    Select,
    Url,
}

/// <summary>Marks a settings property as a form field. The UI renders forms from this schema.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class FieldAttribute(int order, string label) : Attribute
{
    public int Order { get; } = order;

    public string Label { get; } = label;

    public FieldType Type { get; init; } = FieldType.Textbox;

    public string? HelpText { get; init; }

    public bool Advanced { get; init; }

    public bool Required { get; init; }

    /// <summary>For <see cref="FieldType.Select"/>: "value:Label" pairs.</summary>
    public string[]? SelectOptions { get; init; }

    public string? Placeholder { get; init; }
}

/// <summary>Settings of one integration. Properties with <see cref="FieldAttribute"/> are stored as JSON.</summary>
public interface IProviderSettings
{
    /// <summary>Returns field name and message for each invalid field (beyond Required, which is checked generically).</summary>
    IEnumerable<(string Field, string Message)> Validate() => [];
}

/// <summary>One implementation (e.g. qBittorrent). Instances are singletons; settings are passed per call.</summary>
public interface IProvider
{
    ProviderKind Kind { get; }

    /// <summary>Stable id stored in the database, e.g. "QBittorrent".</summary>
    string Implementation { get; }

    string DisplayName { get; }

    /// <summary>Link to the implementation's documentation or website, shown in the UI.</summary>
    string? InfoLink => null;

    Type SettingsType { get; }

    /// <summary>Ready-made settings for well-known services (Sonarr's Newznab presets such as NZBgeek).</summary>
    IEnumerable<ProviderPreset> Presets => [];

    /// <summary>Usenet or torrent, for grouping in the UI (indexers and download clients). Null otherwise.</summary>
    string? ProtocolName => null;

    /// <summary>Checks the connection. Returns null when it works, otherwise a message for the user.</summary>
    Task<string?> TestAsync(IProviderSettings settings, CancellationToken cancellationToken);
}

/// <summary>Convenience base so implementations get typed settings.</summary>
public abstract class Provider<TSettings> : IProvider
    where TSettings : class, IProviderSettings, new()
{
    public abstract ProviderKind Kind { get; }

    public virtual string Implementation => GetType().Name;

    public abstract string DisplayName { get; }

    public virtual string? InfoLink => null;

    public virtual IEnumerable<ProviderPreset> Presets => [];

    public virtual string? ProtocolName => null;

    public Type SettingsType => typeof(TSettings);

    public Task<string?> TestAsync(IProviderSettings settings, CancellationToken cancellationToken) =>
        TestAsync((TSettings)settings, cancellationToken);

    protected abstract Task<string?> TestAsync(TSettings settings, CancellationToken cancellationToken);
}

public sealed record FieldSchema(
    int Order,
    string Name,
    string Label,
    FieldType Type,
    object? Value,
    string? HelpText,
    bool Advanced,
    bool Required,
    IReadOnlyList<SelectOption>? SelectOptions,
    string? Placeholder);

public sealed record SelectOption(string Value, string Label);

/// <param name="Fields">Field values keyed by camelCase field name, applied over the defaults.</param>
public sealed record ProviderPreset(string Name, IReadOnlyDictionary<string, object?> Fields);

public static class ProviderFields
{
    /// <summary>Shown instead of stored secrets; sending it back keeps the stored value.</summary>
    public const string SecretPlaceholder = "********";

    public static IEnumerable<(PropertyInfo Property, FieldAttribute Field)> Of(Type settingsType) =>
        settingsType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (Property: p, Field: p.GetCustomAttribute<FieldAttribute>()))
            .Where(x => x.Field is not null)
            .Select(x => (x.Property, x.Field!))
            .OrderBy(x => x.Item2.Order);

    public static bool IsSecret(FieldAttribute field) => field.Type == FieldType.Password;

    public static string CamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    public static IReadOnlyList<FieldSchema> Schema(IProviderSettings settings, bool maskSecrets) =>
        [.. Of(settings.GetType()).Select(x =>
        {
            var value = x.Property.GetValue(settings);
            if (maskSecrets && IsSecret(x.Field) && value is string s && s.Length > 0)
            {
                value = SecretPlaceholder;
            }

            return new FieldSchema(x.Field.Order, CamelCase(x.Property.Name), x.Field.Label, x.Field.Type, value, x.Field.HelpText,
                x.Field.Advanced, x.Field.Required,
                x.Field.SelectOptions?.Select(o => o.Split(':', 2)).Select(p => new SelectOption(p[0], p.Length > 1 ? p[1] : p[0])).ToList(),
                x.Field.Placeholder);
        })];
}
