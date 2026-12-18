using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test;

public class ReleaseFilterTests
{
    private static ReleaseInfo Release(string title, int indexerId = 1) => new()
    {
        Guid = title,
        Title = title,
        DownloadUrl = "http://x",
        Protocol = DownloadProtocol.Torrent,
        IndexerId = indexerId,
    };

    [TestCase("Brandon Sanderson - Mistborn (2006) EPUB", "en")]
    [TestCase("Jo Nesbo - Snømannen NORWEGIAN epub", "no")]
    [TestCase("Sapiens.German.EPUB-GRP", "de")]
    [TestCase("Dune FRENCH retail azw3", "fr")]
    public void Detects_language_from_title(string title, string expected) =>
        Assert.That(ReleaseLanguage.Detect(title), Is.EqualTo(expected));

    [Test]
    public void Release_profile_required_ignored_regex_and_scope()
    {
        ReleaseProfile[] profiles =
        [
            new() { Name = "Retail", Required = "retail,/\\bv\\d+\\b/", Ignored = "sample", MediaType = MediaType.Book },
            new() { Name = "Off", Enabled = false, Ignored = "epub" },
            new() { Name = "Only indexer 2", Ignored = "mobi", IndexerId = 2 },
        ];

        Assert.Multiple(() =>
        {
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune retail epub"), MediaType.Book), Is.Empty);
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune v2 epub"), MediaType.Book), Is.Empty);
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune epub"), MediaType.Book).Single(), Does.Contain("required"));
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune retail SAMPLE"), MediaType.Book).Single(), Does.Contain("'sample'"));

            // Book-only profile does not apply to audiobooks; indexer-scoped one only to its indexer.
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune m4b"), MediaType.Audiobook), Is.Empty);
            Assert.That(ReleaseProfileService.Check(profiles, Release("Dune retail mobi", indexerId: 2), MediaType.Book).Single(), Does.Contain("'mobi'"));
        });
    }

    [TestCase("[NMR] [ The Martian ]-[31/31] \"Andy Weir - The Martian.mp3\" yEnc", true)]
    [TestCase("[01/12] - \"book.epub\"", true)]
    [TestCase("Andy Weir - The Martian [2014] [EPUB]", false)]
    [TestCase("The Martian (2015) [1/1]", false)]
    public void Detects_single_files_of_usenet_posts(string title, bool part) =>
        Assert.That(Pagearr.Core.Books.ReleaseService.IsPartOfPost(title), Is.EqualTo(part));
}
