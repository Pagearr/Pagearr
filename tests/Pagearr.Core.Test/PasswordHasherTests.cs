using Pagearr.Core.Authentication;

namespace Pagearr.Core.Test;

public class PasswordHasherTests
{
    [Test]
    public void Hash_verifies_only_the_same_password_and_is_salted()
    {
        var hash = PasswordHasher.Hash("correct horse");

        Assert.That(PasswordHasher.Verify("correct horse", hash), Is.True);
        Assert.That(PasswordHasher.Verify("Correct horse", hash), Is.False);
        Assert.That(PasswordHasher.Hash("correct horse"), Is.Not.EqualTo(hash));
        Assert.That(hash, Does.Not.Contain("correct horse"));
    }

    [TestCase("")]
    [TestCase("plain")]
    [TestCase("pbkdf2-sha512$x$a$b")]
    [TestCase("md5$1$a$b")]
    public void Verify_rejects_malformed_hashes(string stored) =>
        Assert.That(PasswordHasher.Verify("anything", stored), Is.False);
}
