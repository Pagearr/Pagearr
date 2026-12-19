using Pagearr.Core.Update;

namespace Pagearr.Core.Test;

public class UpdateServiceTests
{
    [TestCase("0.1.0-beta.10", "0.1.0-beta.9", 1)]
    [TestCase("0.1.0", "0.1.0-beta.9", 1)]
    [TestCase("0.1.0-beta.2", "0.1.0", -1)]
    [TestCase("0.2.0-beta.1", "0.1.9", 1)]
    [TestCase("0.1.0+abc1234", "0.1.0", 0)]
    public void Compares_semantic_versions(string a, string b, int expected) =>
        Assert.That(Math.Sign(UpdateService.Compare(a, b)), Is.EqualTo(expected));
}
