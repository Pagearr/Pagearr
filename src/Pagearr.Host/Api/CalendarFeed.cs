using System.Globalization;
using System.Text;
using Pagearr.Core.Podcasts;

namespace Pagearr.Host.Api;

/// <summary>Podcast episodes as an iCalendar feed (RFC 5545), like Sonarr's /feed/v3/calendar.</summary>
internal static class CalendarFeed
{
    public static void MapCalendarFeed(this RouteGroupBuilder feed) =>
        feed.MapGet("/calendar/pagearr.ics", (PodcastService podcasts, int pastDays = 30, int futureDays = 30) =>
        {
            var today = DateTime.UtcNow.Date;
            return Results.Text(
                Build(podcasts.EpisodesBetween(today.AddDays(-Math.Clamp(pastDays, 0, 366)), today.AddDays(Math.Clamp(futureDays, 1, 366))),
                    podcasts.All().ToDictionary(p => p.Id, p => p.Title)),
                "text/calendar", Encoding.UTF8);
        });

    internal static string Build(IEnumerable<Episode> episodes, IReadOnlyDictionary<int, string> podcasts)
    {
        var text = new StringBuilder();
        Line(text, "BEGIN:VCALENDAR");
        Line(text, "VERSION:2.0");
        Line(text, "PRODID:-//Pagearr//Calendar//EN");
        Line(text, "X-WR-CALNAME:Pagearr");
        foreach (var e in episodes.Where(e => e.PublishDate is not null))
        {
            var start = e.PublishDate!.Value;
            Line(text, "BEGIN:VEVENT");
            Line(text, $"UID:pagearr-episode-{e.Id}");
            Line(text, $"DTSTAMP:{Stamp(start)}");
            Line(text, $"DTSTART:{Stamp(start)}");
            Line(text, $"DTEND:{Stamp(start.AddSeconds(e.DurationSeconds is > 0 and var s ? s : 1800))}");
            Line(text, $"SUMMARY:{Escape($"{podcasts.GetValueOrDefault(e.PodcastId, "Podcast")} - {e.Title}")}");
            Line(text, "END:VEVENT");
        }

        Line(text, "END:VCALENDAR");
        return text.ToString();
    }

    private static string Stamp(DateTime time) => time.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal).ReplaceLineEndings("\\n");

    /// <summary>Lines are at most 75 bytes; the rest continues on lines that start with a space.</summary>
    private static void Line(StringBuilder text, string value)
    {
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 75)
            {
                text.Append("\r\n ");
                bytes = 1;
            }

            text.Append(rune);
            bytes += rune.Utf8SequenceLength;
        }

        text.Append("\r\n");
    }
}
