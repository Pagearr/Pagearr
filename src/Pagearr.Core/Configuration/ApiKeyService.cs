using System.Security.Cryptography;

namespace Pagearr.Core.Configuration;

/// <summary>The API key used by scripts and other apps (Prowlarr, dashboards). Created on first start.</summary>
public sealed class ApiKeyService(ConfigRepository config)
{
    private const string Key = "ApiKey";
    private readonly Lock _lock = new();
    private string? _cached;

    public string Get()
    {
        lock (_lock)
        {
            if (_cached is not null)
            {
                return _cached;
            }

            _cached = config.Get(Key);
            if (string.IsNullOrEmpty(_cached))
            {
                _cached = NewKey();
                config.Set(Key, _cached);
            }

            return _cached;
        }
    }

    public string Reset()
    {
        lock (_lock)
        {
            _cached = NewKey();
            config.Set(Key, _cached);
            return _cached;
        }
    }

    public bool IsValid(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var expected = System.Text.Encoding.UTF8.GetBytes(Get());
        var actual = System.Text.Encoding.UTF8.GetBytes(candidate);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
