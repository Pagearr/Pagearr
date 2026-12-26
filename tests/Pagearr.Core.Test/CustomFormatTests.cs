using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Providers;

namespace Pagearr.Core.Test;

public class CustomFormatTests
{
    private static bool Matches(ReleaseInfo release, params FormatCondition[] conditions) => CustomFormatService.Matches(new CustomFormat(1, "x", conditions), release, "en");

    [Test]
    public void Conditions_combine_like_Sonarr()
    {
        var release = new ReleaseInfo { Guid = "1", Title = "Andy Weir - The Martian [Retail] EPUB", DownloadUrl = "x", Protocol = DownloadProtocol.Usenet, Size = 100 * 1024 * 1024, Indexer = "Books" };
        FormatCondition Title(string regex, bool negate = false, bool required = false) => new(FormatConditionType.ReleaseTitle, regex, negate, required);

        Assert.That(Matches(release, Title("retail"), Title("scan")), Is.True, "one of a type is enough");
        Assert.That(Matches(release, Title("retail"), Title("scan", required: true)), Is.False, "required must match");
        Assert.That(Matches(release, Title("retail"), new(FormatConditionType.Language, "de")), Is.False, "every type must match");
        Assert.That(Matches(release, Title("retail", negate: true)), Is.False);
        Assert.That(Matches(release, new(FormatConditionType.Size, "50-100"), new(FormatConditionType.Protocol, "usenet"), new FormatCondition(FormatConditionType.Indexer, "books")), Is.True);
        Assert.That(Matches(release, new FormatCondition(FormatConditionType.Size, "0-50")), Is.False);
        Assert.That(Matches(release), Is.False);
        Assert.That(CustomFormatService.RegexMatches(new string('a', 60) + "!", "^(a+)+$"), Is.False, "a slow pattern does not stop the search");
    }

    [Test]
    public void Tags_limit_only_what_has_them()
    {
        Assert.That(Tags.Normalize(" Kids, norsk,kids ,"), Is.EqualTo("kids,norsk"));
        Assert.That(Tags.Apply("", "kids"), Is.True);
        Assert.That(Tags.Apply("Kids", "kids,norsk"), Is.True);
        Assert.That(Tags.Apply("kids", ""), Is.False);
    }
}
