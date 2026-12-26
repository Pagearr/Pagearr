namespace Pagearr.Common;

/// <summary>Sonarr's tags, stored as comma-separated labels on whatever they are set on.</summary>
public static class Tags
{
    public static IReadOnlyList<string> List(string? tags) =>
        [.. (tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => t.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal)];

    public static string Normalize(string? tags) => string.Join(',', List(tags));

    /// <summary>Something without tags applies to every book; with tags only to books that share one.</summary>
    public static bool Apply(string? tags, string? bookTags) => List(tags) is not { Count: > 0 } own || own.Intersect(List(bookTags)).Any();
}
