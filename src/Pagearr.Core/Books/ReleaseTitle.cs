using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pagearr.Core.Books;

/// <summary>Compares release names with books. Strict on purpose: a missed release can be grabbed by hand, a wrong book ends up in the library.</summary>
public static partial class ReleaseTitle
{
    private static readonly HashSet<string> StopWords = ["the", "a", "an", "and", "of", "en", "et", "og", "i", "der", "die", "das", "le", "la"];

    // Words around a title that say nothing about which book it is.
    private static readonly HashSet<string> Noise =
    [
        .. BookService.KnownFormats.Values.SelectMany(f => f),
        .. ReleaseLanguage.LanguageWords.Select(Key),
        "ebook", "ebooks", "book", "audiobook", "audiobooks", "audio", "unabridged", "abridged", "uforkortet", "lydbok", "ebok", "retail", "scan", "ocr",
        "kindle", "novel", "edition", "illustrated", "read", "narrated", "written", "kbps", "vbr", "proper", "repack", "drm", "free", "nmr", "1", "01",
    ];

    // "Dune - Dune Chronicles 01" names the series, "Dune - Dune Messiah" another book.
    private static readonly HashSet<string> SeriesWords = ["chronicles", "saga", "series", "trilogy", "cycle", "universe", "vol", "volume", "part", "no"];

    /// <summary>1 for a normal release, 2 for a proper or repack, 3 for "REPACK2" and so on.</summary>
    public static int Revision(string releaseTitle, string bookTitle) =>
        RevisionWord().Match(releaseTitle) is { Success: true } m && !Words(bookTitle).Contains(m.Groups["word"].Value.ToLowerInvariant())
            ? 1 + (m.Groups["number"].Success ? int.Parse(m.Groups["number"].Value, System.Globalization.CultureInfo.InvariantCulture) : 1)
            : 1;

    [GeneratedRegex(@"\b(?<word>proper|repack|rerip)(?<number>[1-9])?\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevisionWord();

    /// <summary>The same check for every title the book is known by.</summary>
    public static bool Matches(string releaseTitle, Book book) =>
        book.AlternateTitleList.Prepend(book.Title).Any(title => Matches(releaseTitle, title, book.AuthorName));

    /// <summary>
    /// Titles that can safely stand for the book, such as the American name of a British book. Shorter, longer and collected
    /// forms ("Harry Potter", "Dune Messiah", "Dune 1-6") are left out: those are, or match, other books. A title must be on
    /// several editions, as single ones are often registered under the wrong book.
    /// </summary>
    public static IReadOnlyList<string> Alternates(string title, IEnumerable<string> editionTitles)
    {
        var own = Significant(Words(title));
        return [.. editionTitles.Select(t => t.Split(':')[0].Trim())
            .Select(t => (Title: t, Words: Significant(Words(t))))
            .Where(t => t.Words.Count >= 2 && t.Words.Except(own).Except(Noise).Any() && own.Except(t.Words).Any() && !t.Title.Contains(" / ", StringComparison.Ordinal) && !Bundle().IsMatch(t.Title))
            .GroupBy(t => string.Join(' ', t.Words)).Where(g => g.Count() >= (own.Intersect(g.First().Words).Any() ? 2 : 3)).OrderByDescending(g => g.Count())
            .Select(g => g.First().Title).Take(5)];
    }

    /// <summary>
    /// True when the release is this one book: the author's last name is there and one part of the name is the title,
    /// apart from the author and noise such as format and year. Collections and other books that contain the title fail.
    /// </summary>
    public static bool Matches(string releaseTitle, string bookTitle, string author)
    {
        var authorWords = Words(author);
        if (authorWords.Count > 0 && !Words(releaseTitle).Contains(authorWords[^1]))
        {
            return false;
        }

        var titles = new[] { bookTitle.Split(':')[0], bookTitle }.Select(t => Significant(Words(t))).Where(t => t.Count > 0).ToList();
        if (Bundle().IsMatch(releaseTitle) && !Bundle().IsMatch(bookTitle))
        {
            return false;
        }

        // Scene names have no spaces and end in a group: Frank.Herbert.Dune.1965.Retail.EPUB-GRP
        string[] names = releaseTitle.Contains(' ') ? [releaseTitle] : [releaseTitle, SceneGroup().Replace(releaseTitle, string.Empty), SceneAudiobook().Replace(releaseTitle, string.Empty)];
        return names.Any(name => titles.Any(title => IsTitle(name, title, authorWords, splitBy: !Words(bookTitle).Contains("by"))));
    }

    /// <summary>Lower-case words without accents, so Snømannen, Snomannen and Snoemannen are the same.</summary>
    internal static List<string> Words(string text) => [.. Word().Matches(Apostrophe().Replace(text, string.Empty)).Select(m => Key(m.Value))];

    /// <summary>Plain letters for search queries: many indexers list Snømannen as Snomannen.</summary>
    public static string WithoutAccents(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            result.Append(c switch
            {
                'ø' => "o",
                'Ø' => "O",
                'æ' => "ae",
                'Æ' => "Ae",
                'œ' => "oe",
                'Œ' => "Oe",
                'ß' => "ss",
                'ł' => "l",
                'Ł' => "L",
                'đ' or 'ð' => "d",
                'Đ' or 'Ð' => "D",
                'þ' => "th",
                'Þ' => "Th",
                _ => c.ToString(),
            });
        }

        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool IsTitle(string name, List<string> title, List<string> authorWords, bool splitBy)
    {
        var spaced = name.Replace('.', ' ').Replace('_', ' ');
        var outside = Brackets().Replace(spaced, " - ");
        if (Words(outside).Count == 0)
        {
            outside = spaced;
        }

        var initials = string.Concat(authorWords.TakeWhile(w => w.Length == 1));
        var parts = (splitBy ? SeparatorOrBy() : Separator()).Split(outside)
            .SelectMany(part =>
            {
                var words = Words(part);
                var withoutAuthor = words.Where(w => !authorWords.Contains(w) && w != initials).ToList();
                return new[] { Clean(words, title), Clean(withoutAuthor, title) };
            })
            .Where(p => p.Count > 0)
            .ToList();

        return parts.Any(p => p.SequenceEqual(title)) && !parts.Any(p => IsOtherBook(p, title, authorWords));
    }

    private static List<string> Clean(List<string> words, List<string> title)
    {
        var kept = Significant([.. words.Where(w => title.Contains(w) || !(Noise.Contains(w) || YearIsbnOrBitrate().IsMatch(w)))]);
        // "03 Dune": a leading number is the place in a series or list.
        return kept.Count > 1 && !title.Contains(kept[0]) && kept[0].Length <= 3 && kept[0].All(char.IsAsciiDigit) ? kept[1..] : kept;
    }

    private static bool IsOtherBook(List<string> part, List<string> title, List<string> authorWords)
    {
        var at = Enumerable.Range(0, Math.Max(0, part.Count - title.Count + 1)).FirstOrDefault(i => part.Skip(i).Take(title.Count).SequenceEqual(title), -1);
        return at >= 0 && part.Where((_, i) => i < at || i >= at + title.Count)
            .Any(w => !SeriesWords.Contains(w) && !authorWords.Contains(w) && !w.All(char.IsAsciiDigit));
    }

    private static List<string> Significant(List<string> words) => words.Where(w => !StopWords.Contains(w)).ToList() is { Count: > 0 } kept ? kept : words;

    // Both spellings of a letter end up the same: å/aa, æ/ae/ä, ø/oe/ö, ü/ue.
    private static string Key(string word) => WithoutAccents(word).ToLowerInvariant()
        .Replace("aa", "a", StringComparison.Ordinal).Replace("ae", "a", StringComparison.Ordinal)
        .Replace("oe", "o", StringComparison.Ordinal).Replace("ue", "u", StringComparison.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{N}\p{M}]+")]
    private static partial Regex Word();

    [GeneratedRegex("['’`´]")]
    private static partial Regex Apostrophe();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\{[^}]*\}")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\s[-–—]+\s|[:;,|/""]")]
    private static partial Regex Separator();

    [GeneratedRegex(@"\s[-–—]+\s|[:;,|/""]|\bby\b", RegexOptions.IgnoreCase)]
    private static partial Regex SeparatorOrBy();

    [GeneratedRegex(@"-[A-Za-z0-9]+$")]
    private static partial Regex SceneGroup();

    // Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-DK-2019-GROUP: everything after the title is about the release.
    [GeneratedRegex(@"-AUDIOBOOK-.*$", RegexOptions.IgnoreCase)]
    private static partial Regex SceneAudiobook();

    [GeneratedRegex(@"^(1\d{3}|20\d{2}|\d{9,13}x?|\d+k(bps)?)$")]
    private static partial Regex YearIsbnOrBitrate();

    // "Books 1-6", "Dune 1-6", "Omnibus"; not "CD 1-10" or "Part 01-12", which are pieces of one book.
    [GeneratedRegex(@"(?<!\b(cds?|dis[ck]s?|parts?|chapters?|tracks?)[\s.#]*)(?<![\d-])\b\d{1,2}\s?[-–]\s?\d{1,2}\b(?!-)|\b(collection|omnibus|bundle|box[\s.-]?set|complete[\s.](series|works))\b", RegexOptions.IgnoreCase)]
    private static partial Regex Bundle();
}
