using System.Globalization;
using System.Security.Cryptography;

namespace Pagearr.Core.Authentication;

/// <summary>PBKDF2-HMAC-SHA512 hashes stored as "pbkdf2-sha512$iterations$salt$hash" (base64).</summary>
public static class PasswordHasher
{
    private const string Prefix = "pbkdf2-sha512";
    private const int Iterations = 210_000; // OWASP 2023 recommendation for PBKDF2-HMAC-SHA512
    private const int SaltSize = 16;
    private const int HashSize = 64;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, HashSize);
        return string.Join('$', Prefix, Iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
