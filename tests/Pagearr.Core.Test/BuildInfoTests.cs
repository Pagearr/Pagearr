using Pagearr.Common;

namespace Pagearr.Core.Test;

public class BuildInfoTests
{
    [TestCase("0.1.0+b48b55d79b2759b4d1a9e662a0d8be90f362cac9", ExpectedResult = "0.1.0+b48b55d")]
    [TestCase("1.2.3", ExpectedResult = "1.2.3")]
    [TestCase("0.1.0-dev.4+abc", ExpectedResult = "0.1.0-dev.4+abc")]
    public string Shorten_keeps_seven_characters_of_the_revision(string version) => BuildInfo.Shorten(version);
}
