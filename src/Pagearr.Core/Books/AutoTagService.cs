using Dapper;
using Pagearr.Common;
using Pagearr.Core.Datastore;

namespace Pagearr.Core.Books;

/// <summary>Sonarr's auto tagging: books that match everything filled in get the tags.</summary>
public sealed record AutoTag
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Tags { get; init; } = string.Empty;

    /// <summary>Take the tags away again from books that do not match.</summary>
    public bool RemoveTags { get; init; }

    public MediaType? MediaType { get; init; }

    public int? QualityProfileId { get; init; }

    public string Author { get; init; } = string.Empty;

    public string Series { get; init; } = string.Empty;

    /// <summary>Text the title contains.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Three-letter code, like "eng".</summary>
    public string Language { get; init; } = string.Empty;

    public int? YearFrom { get; init; }

    public int? YearTo { get; init; }

    internal bool HasCondition => MediaType is not null || QualityProfileId is not null || YearFrom is not null || YearTo is not null || (Author + Series + Title + Language).Length > 0;

    public bool Matches(Book book) =>
        (MediaType is null || book.MediaType == MediaType)
        && (QualityProfileId is null || book.QualityProfileId == QualityProfileId)
        && (Author.Length == 0 || string.Equals(book.AuthorName, Author, StringComparison.OrdinalIgnoreCase))
        && (Series.Length == 0 || string.Equals(book.Series, Series, StringComparison.OrdinalIgnoreCase))
        && (Title.Length == 0 || book.Title.Contains(Title, StringComparison.OrdinalIgnoreCase))
        && (Language.Length == 0 || string.Equals(book.Language, Language, StringComparison.OrdinalIgnoreCase))
        && (YearFrom is null || book.Year >= YearFrom)
        && (YearTo is null || book.Year <= YearTo);
}

public sealed class AutoTagService(DbConnectionFactory db)
{
    public IReadOnlyList<AutoTag> All()
    {
        using var connection = db.Open();
        return [.. connection.Query<AutoTag>("SELECT * FROM \"AutoTags\" ORDER BY LOWER(\"Name\")")];
    }

    /// <summary>The tags a book should have: its own, without those of rules that no longer fit, plus those of rules that do.</summary>
    public static string TagsFor(IReadOnlyList<AutoTag> rules, Book book)
    {
        var matching = rules.ToLookup(r => r.Matches(book));
        var remove = matching[false].Where(r => r.RemoveTags).SelectMany(r => Common.Tags.List(r.Tags));
        return Common.Tags.Normalize(string.Join(',', Common.Tags.List(book.Tags).Except(remove).Concat(matching[true].SelectMany(r => Common.Tags.List(r.Tags)))));
    }

    public (AutoTag? Rule, Dictionary<string, string[]>? Errors) Save(int? id, AutoTag input)
    {
        var rule = input with
        {
            Id = id ?? 0,
            Name = input.Name.Trim(),
            Tags = Common.Tags.Normalize(input.Tags),
            Author = input.Author.Trim(),
            Series = input.Series.Trim(),
            Title = input.Title.Trim(),
            Language = input.Language.Trim().ToLowerInvariant(),
        };
        if (rule.Name.Length is 0 or > 200)
        {
            return (null, new() { ["name"] = ["Enter a name of up to 200 characters."] });
        }

        if (rule.Tags.Length is 0 or > 1000)
        {
            return (null, new() { ["tags"] = ["Choose at least one tag."] });
        }

        if (!rule.HasCondition || rule.YearFrom > rule.YearTo)
        {
            return (null, new() { ["conditions"] = [rule.HasCondition ? "The first year must not be after the last." : "Fill in at least one condition, or every book would match."] });
        }

        using var connection = db.Open();
        const string columns = "\"Name\", \"Tags\", \"RemoveTags\", \"MediaType\", \"QualityProfileId\", \"Author\", \"Series\", \"Title\", \"Language\", \"YearFrom\", \"YearTo\"";
        const string values = "@Name, @Tags, @RemoveTags, @MediaType, @QualityProfileId, @Author, @Series, @Title, @Language, @YearFrom, @YearTo";
        id = id is null
            ? connection.ExecuteScalar<int>($"INSERT INTO \"AutoTags\" ({columns}) VALUES ({values}) RETURNING \"Id\"", rule)
            : connection.Execute($"UPDATE \"AutoTags\" SET ({columns}) = ({values}) WHERE \"Id\" = @Id", rule) == 1 ? id : null;
        return (All().FirstOrDefault(r => r.Id == id), null);
    }

    public bool Delete(int id)
    {
        using var connection = db.Open();
        return connection.Execute("DELETE FROM \"AutoTags\" WHERE \"Id\" = @id", new { id }) == 1;
    }
}
