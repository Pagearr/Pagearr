using System.Text;
using Pagearr.Core.Podcasts;

namespace Pagearr.Core.Test;

public class FeedParserTests
{
    private const string Feed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rss version="2.0" xmlns:itunes="http://www.itunes.com/dtds/podcast-1.0.dtd">
          <channel>
            <title>Test Cast</title>
            <link>https://example.com</link>
            <language>en</language>
            <itunes:author>Jane</itunes:author>
            <itunes:image href="https://example.com/cover.jpg"/>
            <description><![CDATA[<p>About &amp; more</p>]]></description>
            <item>
              <title>Episode 2</title>
              <guid>ep-2</guid>
              <pubDate>Tue, 10 Jun 2025 04:00:00 PDT</pubDate>
              <itunes:duration>1:02:03</itunes:duration>
              <enclosure url="https://cdn.example.com/2.mp3" type="audio/mpeg" length="1234"/>
            </item>
            <item>
              <title>Episode 1</title>
              <pubDate>Mon, 09 Jun 2025 10:00:00 +0000</pubDate>
              <itunes:duration>125</itunes:duration>
              <enclosure url="https://cdn.example.com/1.m4a" type="audio/x-m4a"/>
            </item>
            <item><title>Episode 2 again</title><guid>ep-2</guid></item>
            <item><description>No title, guid or file</description></item>
          </channel>
        </rss>
        """;

    [Test]
    public void Parses_channel_and_episodes()
    {
        var feed = FeedParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(Feed)));

        Assert.Multiple(() =>
        {
            Assert.That(feed.Title, Is.EqualTo("Test Cast"));
            Assert.That(feed.Author, Is.EqualTo("Jane"));
            Assert.That(feed.ImageUrl, Is.EqualTo("https://example.com/cover.jpg"));
            Assert.That(feed.Description, Is.EqualTo("About & more"));
            Assert.That(feed.Episodes, Has.Count.EqualTo(2), "duplicate guid and empty item are skipped");
            Assert.That(feed.Episodes[0].DurationSeconds, Is.EqualTo(3723));
            Assert.That(feed.Episodes[0].PublishDate, Is.EqualTo(new DateTime(2025, 6, 10, 11, 0, 0, DateTimeKind.Utc)));
            Assert.That(feed.Episodes[0].EnclosureLength, Is.EqualTo(1234));
            Assert.That(feed.Episodes[1].Guid, Is.EqualTo("https://cdn.example.com/1.m4a"), "guid falls back to the file URL");
            Assert.That(feed.Episodes[1].DurationSeconds, Is.EqualTo(125));
        });
    }

    [TestCase("<html><body>Not a feed</body></html>")]
    [TestCase("this is not xml")]
    [TestCase("<feed xmlns=\"http://www.w3.org/2005/Atom\"></feed>")]
    public void Rejects_non_rss(string content) =>
        Assert.Throws<FeedException>(() => FeedParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(content))));

    [Test]
    public void Ignores_external_entities()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE rss [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <rss version="2.0"><channel><title>&xxe;</title></channel></rss>
            """;
        Assert.Throws<FeedException>(() => FeedParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xxe))));
    }
}
