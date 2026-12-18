using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Pagearr.Core.Podcasts;

public sealed record ParsedFeed(
    string Title,
    string? WebsiteUrl,
    string? Author,
    string? Description,
    string? Language,
    string? ImageUrl,
    string? NewFeedUrl,
    IReadOnlyList<ParsedEpisode> Episodes);

public sealed record ParsedEpisode(
    string Guid,
    string Title,
    string? Description,
    DateTime? PublishDate,
    int? DurationSeconds,
    string? EnclosureUrl,
    string? EnclosureType,
    long? EnclosureLength);

public sealed class FeedException(string message) : Exception(message);

/// <summary>Reads podcast RSS 2.0 feeds, including the iTunes and Podcasting 2.0 tags that matter for downloads.</summary>
public static partial class FeedParser
{
    private static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";
    private static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";

    public static ParsedFeed Parse(Stream stream)
    {
        XDocument document;
        try
        {
            // No DTDs and no external entities: feeds are untrusted (XXE, billion laughs).
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = 100_000_000,
                IgnoreComments = true,
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new FeedException($"The address did not return a valid RSS feed ({e.Message}).");
        }

        var channel = document.Root?.Name.LocalName == "rss" ? document.Root.Element("channel") : null;
        if (channel is null)
        {
            throw new FeedException(document.Root?.Name.LocalName == "feed"
                ? "Atom feeds are not supported for podcasts yet. Use the podcast's RSS feed."
                : "The address did not return an RSS feed. Check that it is the podcast's feed URL, not its website.");
        }

        var episodes = new List<ParsedEpisode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in channel.Elements("item"))
        {
            var episode = ParseItem(item);
            if (episode is not null && seen.Add(episode.Guid))
            {
                episodes.Add(episode);
            }
        }

        return new ParsedFeed(
            Title: Text(channel.Element("title")) ?? Text(channel.Element(Itunes + "title")) ?? "Untitled podcast",
            WebsiteUrl: HttpUrl(Text(channel.Element("link"))),
            Author: Text(channel.Element(Itunes + "author")) ?? Text(channel.Element("managingEditor")),
            Description: Plain(Text(channel.Element(Itunes + "summary")) ?? Text(channel.Element("description"))),
            Language: Text(channel.Element("language")),
            ImageUrl: HttpUrl((string?)channel.Element(Itunes + "image")?.Attribute("href") ?? Text(channel.Element("image")?.Element("url"))),
            NewFeedUrl: HttpUrl(Text(channel.Element(Itunes + "new-feed-url"))),
            Episodes: episodes);
    }

    private static ParsedEpisode? ParseItem(XElement item)
    {
        var enclosure = item.Elements("enclosure").FirstOrDefault(e => HttpUrl((string?)e.Attribute("url")) is not null);
        var enclosureUrl = HttpUrl((string?)enclosure?.Attribute("url"));
        var title = Text(item.Element("title")) ?? Text(item.Element(Itunes + "title"));
        var published = Date(Text(item.Element("pubDate")));

        // Episodes are matched on guid across refreshes; fall back to the file URL, then title + date.
        var guid = Text(item.Element("guid")) ?? enclosureUrl ?? (title is null ? null : $"{title}|{published:O}");
        if (guid is null)
        {
            return null;
        }

        long? length = long.TryParse((string?)enclosure?.Attribute("length"), out var l) && l > 0 ? l : null;
        return new ParsedEpisode(
            Guid: guid.Length > 1000 ? guid[..1000] : guid,
            Title: title ?? "Untitled episode",
            Description: Plain(Text(item.Element(Itunes + "summary")) ?? Text(item.Element("description")) ?? Text(item.Element(Content + "encoded"))),
            PublishDate: published,
            DurationSeconds: Duration(Text(item.Element(Itunes + "duration"))),
            EnclosureUrl: enclosureUrl,
            EnclosureType: (string?)enclosure?.Attribute("type"),
            EnclosureLength: length);
    }

    public static DateTime? Date(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        value = value.Trim();
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed.UtcDateTime;
        }

        // RFC 822 with a named zone (EST, PDT ...) that .NET does not know: read the rest and apply the offset.
        var match = NamedZone().Match(value);
        if (match.Success && DateTime.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var local))
        {
            var offset = match.Groups[2].Value.ToUpperInvariant() switch
            {
                "EST" => -5,
                "EDT" => -4,
                "CST" => -6,
                "CDT" => -5,
                "MST" => -7,
                "MDT" => -6,
                "PST" => -8,
                "PDT" => -7,
                "CET" => 1,
                "CEST" => 2,
                "BST" => 1,
                "AEST" => 10,
                "AEDT" => 11,
                _ => 0,
            };
            return local.AddHours(-offset);
        }

        return null;
    }

    public static int? Duration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Trim().Split(':');
        var seconds = 0d;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0)
            {
                return null;
            }

            seconds = (seconds * 60) + n;
        }

        return parts.Length <= 3 && seconds < int.MaxValue ? (int)seconds : null;
    }

    private static string? Text(XElement? element)
    {
        var value = element?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static string? HttpUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;

    /// <summary>Feed descriptions are often HTML; Pagearr stores and shows plain text.</summary>
    public static string? Plain(string? html)
    {
        if (html is null)
        {
            return null;
        }

        var text = BlockTags().Replace(html, "\n");
        text = WebUtility.HtmlDecode(Tags().Replace(text, string.Empty));
        text = BlankLines().Replace(text.Replace("\r", string.Empty), "\n\n").Trim();
        return text.Length == 0 ? null : text;
    }

    [GeneratedRegex(@"^(.*\d{1,2}:\d{2}(?::\d{2})?)\s+([A-Za-z]{3,4})$")]
    private static partial Regex NamedZone();

    [GeneratedRegex(@"<\s*(br|/p|/div|/li)\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTags();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();
}
