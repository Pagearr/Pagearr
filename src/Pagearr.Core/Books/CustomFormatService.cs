using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Dapper;
using Pagearr.Core.Datastore;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

public enum FormatConditionType
{
    ReleaseTitle = 1,
    Language = 2,
    Indexer = 3,
    Size = 4,
    Protocol = 5,
}

/// <param name="Value">A regular expression, language code, indexer name, "min-max" in MB, or usenet/torrent.</param>
public sealed record FormatCondition(FormatConditionType Type, string Value, bool Negate = false, bool Required = false);

public sealed record CustomFormat(int Id, string Name, IReadOnlyList<FormatCondition> Conditions);

public sealed record CustomFormatInput(string? Name, IReadOnlyList<FormatCondition>? Conditions);

/// <summary>Sonarr's custom formats: named sets of conditions that quality profiles give a score.</summary>
public sealed class CustomFormatService(DbConnectionFactory db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public IReadOnlyList<CustomFormat> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<(int Id, string Name, string Conditions)>("SELECT \"Id\", \"Name\", \"Conditions\" FROM \"CustomFormats\" ORDER BY LOWER(\"Name\")")
            .Select(r => new CustomFormat(r.Id, r.Name, JsonSerializer.Deserialize<List<FormatCondition>>(r.Conditions, Json) ?? []))];
    }

    public (CustomFormat? Format, Dictionary<string, string[]>? Errors) Save(int? id, CustomFormatInput input)
    {
        var errors = new Dictionary<string, string[]>();
        var conditions = (input.Conditions ?? []).Select(c => c with { Value = (c.Value ?? string.Empty).Trim() }).ToList();
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors["name"] = ["Enter a name."];
        }
        else if (All().Any(f => f.Id != id && string.Equals(f.Name, input.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            errors["name"] = ["The name is already in use."];
        }

        if (conditions.Count == 0)
        {
            errors["conditions"] = ["Add at least one condition."];
        }
        else if (conditions.Select(Problem).FirstOrDefault(p => p is not null) is { } problem)
        {
            errors["conditions"] = [problem];
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        var args = new { id, name = input.Name!.Trim(), conditions = JsonSerializer.Serialize(conditions, Json) };
        using var connection = db.Open();
        id = id is null
            ? connection.ExecuteScalar<int>("INSERT INTO \"CustomFormats\" (\"Name\", \"Conditions\") VALUES (@name, @conditions) RETURNING \"Id\"", args)
            : connection.Execute("UPDATE \"CustomFormats\" SET \"Name\" = @name, \"Conditions\" = @conditions WHERE \"Id\" = @id", args) == 1 ? id : null;
        return (All().FirstOrDefault(f => f.Id == id), null);
    }

    /// <summary>Profiles may keep a score for a deleted format; it no longer matches anything.</summary>
    public bool Delete(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"CustomFormats\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    /// <summary>As in Sonarr: every condition type needs one match, and every required condition must match.</summary>
    public static bool Matches(CustomFormat format, ReleaseInfo release, string language) =>
        format.Conditions.Count > 0 && format.Conditions.GroupBy(c => c.Type).All(group =>
        {
            var results = group.Select(c => (c.Required, Met: IsMet(c, release, language) != c.Negate)).ToList();
            return results.Any(r => r.Met) && results.All(r => r.Met || !r.Required);
        });

    private static bool IsMet(FormatCondition condition, ReleaseInfo release, string language) => condition.Type switch
    {
        FormatConditionType.ReleaseTitle => RegexMatches(release.Title, condition.Value),
        FormatConditionType.Language => string.Equals(language, condition.Value, StringComparison.OrdinalIgnoreCase),
        FormatConditionType.Indexer => string.Equals(release.Indexer, condition.Value, StringComparison.OrdinalIgnoreCase),
        FormatConditionType.Protocol => string.Equals(release.Protocol.ToString(), condition.Value, StringComparison.OrdinalIgnoreCase),
        FormatConditionType.Size => SizeRange(condition.Value) is { } range && release.Size > 0
            && release.Size / 1024d / 1024d is var mb && mb >= range.Min && mb <= range.Max,
        _ => false,
    };

    /// <summary>A pattern that takes too long counts as no match instead of stopping the search.</summary>
    public static bool RegexMatches(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static string? Problem(FormatCondition condition)
    {
        switch (condition.Type)
        {
            case FormatConditionType.ReleaseTitle:
                try
                {
                    _ = new Regex(condition.Value);
                    return condition.Value.Length == 0 ? "Enter a regular expression." : null;
                }
                catch (ArgumentException)
                {
                    return $"Invalid regular expression: {condition.Value}";
                }

            case FormatConditionType.Language:
                return condition.Value != "any" && ReleaseLanguage.Names.ContainsKey(condition.Value) ? null : "Choose a language.";
            case FormatConditionType.Indexer:
                return condition.Value.Length > 0 ? null : "Enter the name of an indexer.";
            case FormatConditionType.Protocol:
                return condition.Value is "usenet" or "torrent" ? null : "Choose usenet or torrent.";
            case FormatConditionType.Size:
                return SizeRange(condition.Value) is not null ? null : "Enter a size in MB as minimum-maximum, for example 50-500.";
            default:
                return "Unknown condition.";
        }
    }

    private static (double Min, double Max)? SizeRange(string value) =>
        value.Split('-') is [var a, var b]
        && double.TryParse(a, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var min)
        && double.TryParse(b, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var max) && min <= max
            ? (min, max)
            : null;
}
