using System.Text.RegularExpressions;
using Pagearr.Common;

namespace Pagearr.Core.Books;

/// <summary>Settings > Media Management > Book Naming, as in Sonarr's NamingConfig.</summary>
public sealed record NamingOptions(bool RenameBooks, string StandardBookFormat, string AuthorFolderFormat, string BookFolderFormat, string StandardEpisodeFormat = "{Release Date - }{Episode Title}")
{
    public static readonly NamingOptions Default = new(true, "{Author Name} - {Book Title}{ - Part}", "{Author Name}", "{Book Title} {(Release Year)}");
}

/// <summary>
/// Builds file and folder names from Sonarr-style tokens. Text inside the braces around a token, as in {(Release Year)},
/// disappears together with an empty value.
/// </summary>
public static partial class BookNaming
{
    private const int MaxLength = 150;

    private static readonly string[] Tokens = ["Author Name", "Author SortName", "Book Title", "Book Series", "Release Year", "Quality Title", "Part"];

    private static readonly string[] EpisodeTokens = ["Podcast Title", "Episode Title", "Release Date"];

    /// <summary>Error messages by field; empty when the formats are usable.</summary>
    public static Dictionary<string, string[]> Validate(NamingOptions options)
    {
        var errors = new Dictionary<string, string[]>();
        Check("standardBookFormat", Tokens, options.StandardBookFormat, "Book Title", "Part");
        Check("authorFolderFormat", Tokens, options.AuthorFolderFormat, "Author Name|Author SortName");
        Check("bookFolderFormat", Tokens, options.BookFolderFormat, "Book Title");
        Check("standardEpisodeFormat", EpisodeTokens, options.StandardEpisodeFormat, "Episode Title");
        return errors;

        void Check(string field, string[] tokens, string? format, params string[] required)
        {
            format ??= string.Empty;
            var names = Token().Matches(format).Select(m => m.Groups["name"].Value).ToList();
            var rest = Token().Replace(format, string.Empty);
            if (names.FirstOrDefault(n => !tokens.Contains(n, StringComparer.OrdinalIgnoreCase)) is { } unknown)
            {
                errors[field] = [$"Unknown token {{{unknown}}}."];
            }
            else if (rest.IndexOfAny(['{', '}']) >= 0)
            {
                errors[field] = ["Every { needs a token and a }."];
            }
            else if (format.IndexOfAny(['/', '\\']) >= 0)
            {
                errors[field] = ["Folders cannot be part of a name."];
            }
            else if (required.FirstOrDefault(r => !r.Split('|').Any(t => names.Contains(t, StringComparer.OrdinalIgnoreCase))) is { } missing)
            {
                errors[field] = [$"The format must contain {{{missing.Split('|')[0]}}}."];
            }
        }
    }

    public static string AuthorFolder(NamingOptions options, Book book) => Name(options.AuthorFolderFormat, book, "Unknown Author");

    public static string BookFolder(NamingOptions options, Book book) => Name(options.BookFolderFormat, book, "Untitled");

    /// <summary>File names for files of one format, in order; several files become numbered parts.</summary>
    public static IReadOnlyList<string> FileNamesFor(NamingOptions options, Book book, IReadOnlyList<string> paths)
    {
        if (!options.RenameBooks)
        {
            var original = paths.Select(p => FileNames.Clean(Path.GetFileNameWithoutExtension(p)) + Path.GetExtension(p)).ToList();
            // Discs often repeat "01.mp3"; those need numbered names to fit in one folder.
            if (original.Distinct(StringComparer.OrdinalIgnoreCase).Count() == original.Count)
            {
                return original;
            }
        }

        return [.. paths.Select((path, i) =>
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            return Name(options.StandardBookFormat, book with { Format = extension.TrimStart('.') }, "Untitled", paths.Count > 1 ? i + 1 : null, paths.Count) + extension;
        })];
    }

    /// <summary>File name of a podcast episode, without extension.</summary>
    public static string EpisodeFile(NamingOptions options, string podcast, string episode, DateTime? published, string fallback) =>
        Name(options.StandardEpisodeFormat, episode, fallback, (token, title, _) => token switch
        {
            "PODCAST TITLE" => podcast,
            "EPISODE TITLE" => title,
            "RELEASE DATE" => published?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        });

    /// <summary>Sorts "Chapter 2" before "Chapter 10".</summary>
    public static string SortKey(string path) => Digits().Replace(path.ToLowerInvariant(), m => m.Value.PadLeft(12, '0'));

    private static string Name(string format, Book book, string fallback, int? part = null, int parts = 0) =>
        Name(format, book.Title, fallback, (token, title, pad) => token switch
        {
            "AUTHOR NAME" => book.AuthorName,
            "AUTHOR SORTNAME" => SortName(book.AuthorName),
            "BOOK TITLE" => title,
            "BOOK SERIES" => book.Series,
            "RELEASE YEAR" => book.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "QUALITY TITLE" => book.Format?.ToUpperInvariant(),
            "PART" when part is { } number => "Part " + number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                .PadLeft(Math.Max(Math.Max(2, pad), parts.ToString(System.Globalization.CultureInfo.InvariantCulture).Length), '0'),
            _ => null,
        });

    /// <param name="value">Value of a token (upper case), given the title that fits and the wanted number of digits.</param>
    private static string Name(string format, string fullTitle, string fallback, Func<string, string, int, string?> value)
    {
        var name = Build(fullTitle);
        if (name.Length > MaxLength)
        {
            // Shorten the title, never the part number behind it.
            name = Build(fullTitle[..Math.Max(1, fullTitle.Length - (name.Length - MaxLength))]);
        }

        // A leading dot would hide the file from Pagearr and media servers.
        var cleaned = FileNames.Clean(name, fallback).TrimStart('.', ' ');
        return cleaned.Length == 0 ? fallback : cleaned;

        string Build(string title) => string.Join(' ', Token().Replace(format, m =>
        {
            var text = value(m.Groups["name"].Value.ToUpperInvariant(), title, m.Groups["pad"].Length);
            return string.IsNullOrWhiteSpace(text) ? string.Empty : m.Groups["before"].Value + text.Trim() + m.Groups["after"].Value;
        }).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string SortName(string name) =>
        name.LastIndexOf(' ') is > 0 and var i ? $"{name[(i + 1)..]}, {name[..i]}" : name;

    [GeneratedRegex(@"\{(?<before>[^{}A-Za-z0-9]*)(?<name>[A-Za-z]+( [A-Za-z]+)*)(:(?<pad>0+))?(?<after>[^{}A-Za-z0-9]*)\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
