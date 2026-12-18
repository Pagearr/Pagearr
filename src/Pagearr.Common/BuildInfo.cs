using System.Reflection;

namespace Pagearr.Common;

public static class BuildInfo
{
    /// <summary>Informational version with the source revision shortened, e.g. "0.1.0+b48b55d".</summary>
    public static string Version { get; } = Shorten(
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0");

    public static string Shorten(string version)
    {
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 && version.Length > plus + 8 ? version[..(plus + 8)] : version;
    }
}
