using System.Text.RegularExpressions;
using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Books;

/// <summary>Sonarr's release profile: a release must contain one Required term and none of the Ignored terms.</summary>
public sealed record ReleaseProfile
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public bool Enabled { get; init; } = true;

    /// <summary>Comma-separated terms; /regex/ is a regular expression, as in Sonarr.</summary>
    public string Required { get; init; } = string.Empty;

    public string Ignored { get; init; } = string.Empty;

    /// <summary>Null = books and audiobooks.</summary>
    public MediaType? MediaType { get; init; }

    /// <summary>0 = all indexers.</summary>
    public int IndexerId { get; init; }

    public string Tags { get; init; } = string.Empty;
}

public sealed record ReleaseProfileInput(string? Name, bool Enabled, string? Required, string? Ignored, MediaType? MediaType, int IndexerId, string? Tags = null);

public sealed partial class ReleaseProfileService(DbConnectionFactory db)
{
    public IReadOnlyList<ReleaseProfile> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<ReleaseProfile>("SELECT * FROM \"ReleaseProfiles\" ORDER BY \"Name\"")];
    }

    public (ReleaseProfile? Profile, Dictionary<string, string[]>? Errors) Save(int? id, ReleaseProfileInput input)
    {
        var errors = new Dictionary<string, string[]>();
        var required = Normalize(input.Required);
        var ignored = Normalize(input.Ignored);
        if (required.Length == 0 && ignored.Length == 0)
        {
            errors["required"] = ["Enter at least one term in Must Contain or Must Not Contain."];
        }

        foreach (var term in required.Split(',').Concat(ignored.Split(',')).Where(t => IsRegex(t)))
        {
            try
            {
                _ = new Regex(term[1..^1], RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException)
            {
                errors["required"] = [$"Invalid regular expression: {term}"];
            }
        }

        if (input.MediaType is { } type && type == MediaType.Podcast)
        {
            errors["mediaType"] = ["Release profiles apply to books and audiobooks."];
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        var args = new
        {
            id,
            name = string.IsNullOrWhiteSpace(input.Name) ? "Release profile" : input.Name.Trim(),
            input.Enabled,
            required,
            ignored,
            mediaType = (int?)input.MediaType,
            indexerId = Math.Max(0, input.IndexerId),
            tags = Tags.Normalize(input.Tags),
        };
        using var connection = db.Open();
        id = id is null
            ? connection.ExecuteScalar<int>(
                "INSERT INTO \"ReleaseProfiles\" (\"Name\", \"Enabled\", \"Required\", \"Ignored\", \"MediaType\", \"IndexerId\", \"Tags\") " +
                "VALUES (@name, @Enabled, @required, @ignored, @mediaType, @indexerId, @tags) RETURNING \"Id\"", args)
            : connection.Execute(
                "UPDATE \"ReleaseProfiles\" SET \"Name\" = @name, \"Enabled\" = @Enabled, \"Required\" = @required, \"Ignored\" = @ignored, " +
                "\"MediaType\" = @mediaType, \"IndexerId\" = @indexerId, \"Tags\" = @tags WHERE \"Id\" = @id", args) == 1 ? id : null;
        return (All().FirstOrDefault(p => p.Id == id), null);
    }

    public bool Delete(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"ReleaseProfiles\" WHERE \"Id\" = @id", new { id }) == 1;
    }

    /// <summary>Reasons the release breaks the enabled profiles that apply to it; empty when it passes.</summary>
    public static IEnumerable<string> Check(IEnumerable<ReleaseProfile> profiles, ReleaseInfo release, MediaType mediaType)
    {
        foreach (var profile in profiles.Where(p => p.Enabled && (p.MediaType is null || p.MediaType == mediaType)
                     && (p.IndexerId == 0 || p.IndexerId == release.IndexerId)))
        {
            var required = Terms(profile.Required);
            if (required.Length > 0 && !required.Any(t => Contains(release.Title, t)))
            {
                yield return $"Does not contain any of the required terms in '{profile.Name}': {string.Join(", ", required)}.";
            }

            if (Terms(profile.Ignored).FirstOrDefault(t => Contains(release.Title, t)) is { } hit)
            {
                yield return $"Contains '{hit}', which '{profile.Name}' does not allow.";
            }
        }
    }

    private static bool Contains(string title, string term) =>
        IsRegex(term)
            ? CustomFormatService.RegexMatches(title, term[1..^1])
            : title.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static bool IsRegex(string term) => term.Length > 2 && term[0] == '/' && term[^1] == '/';

    private static string[] Terms(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Normalize(string? value) => string.Join(',', Terms(value ?? string.Empty));
}

/// <summary>Release language from words in the title, like Radarr's parser. No language word means English.</summary>
public static partial class ReleaseLanguage
{
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["any"] = "Any",
        ["en"] = "English",
        ["no"] = "Norwegian",
        ["sv"] = "Swedish",
        ["da"] = "Danish",
        ["fi"] = "Finnish",
        ["de"] = "German",
        ["nl"] = "Dutch",
        ["fr"] = "French",
        ["es"] = "Spanish",
        ["it"] = "Italian",
        ["pt"] = "Portuguese",
        ["pl"] = "Polish",
        ["ru"] = "Russian",
        ["ja"] = "Japanese",
    };

    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["english"] = "en",
        ["eng"] = "en",
        ["norwegian"] = "no",
        ["norsk"] = "no",
        ["nor"] = "no",
        ["bokmal"] = "no",
        ["nynorsk"] = "no",
        ["swedish"] = "sv",
        ["svenska"] = "sv",
        ["swe"] = "sv",
        ["danish"] = "da",
        ["dansk"] = "da",
        ["dan"] = "da",
        ["finnish"] = "fi",
        ["suomi"] = "fi",
        ["fin"] = "fi",
        ["german"] = "de",
        ["deutsch"] = "de",
        ["ger"] = "de",
        ["dutch"] = "nl",
        ["nederlands"] = "nl",
        ["french"] = "fr",
        ["francais"] = "fr",
        ["fre"] = "fr",
        ["spanish"] = "es",
        ["espanol"] = "es",
        ["spa"] = "es",
        ["italian"] = "it",
        ["italiano"] = "it",
        ["ita"] = "it",
        ["portuguese"] = "pt",
        ["portugues"] = "pt",
        ["por"] = "pt",
        ["polish"] = "pl",
        ["polski"] = "pl",
        ["russian"] = "ru",
        ["rus"] = "ru",
        ["japanese"] = "ja",
        ["jpn"] = "ja",
    };

    public static IEnumerable<string> LanguageWords => Words.Keys;

    /// <param name="ignore">Book title and author: "The German Girl" and "Dan Brown" say nothing about the language.</param>
    public static string Detect(string title, params string[] ignore)
    {
        var ignored = ignore.SelectMany(ReleaseTitle.Words).ToHashSet();
        foreach (Match word in WordRegex().Matches(title))
        {
            // Codes like DAN, FIN and POR are also names and words, so they only count in capitals or as a [tag] or .tag.
            if (Words.TryGetValue(word.Value, out var code)
                && !ReleaseTitle.Words(word.Value).Any(ignored.Contains)
                && (word.Length > 3 || word.Value == word.Value.ToUpperInvariant() || IsTag(title, word)))
            {
                return code;
            }
        }

        return SceneCountry().Match(title) is { Success: true } country ? SceneCountries[country.Groups[1].Value] : "en";
    }

    private static readonly Dictionary<string, string> SceneCountries = new()
    {
        ["NO"] = "no",
        ["SE"] = "sv",
        ["DK"] = "da",
        ["FI"] = "fi",
        ["DE"] = "de",
        ["NL"] = "nl",
        ["FR"] = "fr",
        ["ES"] = "es",
        ["IT"] = "it",
        ["PT"] = "pt",
        ["PL"] = "pl",
        ["RU"] = "ru",
    };

    // Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-DK-2019-GROUP
    [GeneratedRegex(@"-(NO|SE|DK|FI|DE|NL|FR|ES|IT|PT|PL|RU)-(19|20)\d{2}-")]
    private static partial Regex SceneCountry();

    private static bool IsTag(string title, Match word) =>
        word.Index > 0 && "[(._".Contains(title[word.Index - 1]) && word.Index + word.Length < title.Length && "])._".Contains(title[word.Index + word.Length]);

    [GeneratedRegex(@"[\p{L}]+")]
    private static partial Regex WordRegex();
}
