using System.Text;

namespace Pagearr.Common;

/// <summary>Turns titles from metadata and feeds into safe file and folder names on every platform.</summary>
public static class FileNames
{
    private const int MaxLength = 150;
    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Clean(string? name, string fallback = "Untitled")
    {
        var builder = new StringBuilder();
        foreach (var c in name ?? string.Empty)
        {
            if (char.IsControl(c))
            {
                continue;
            }

            builder.Append(c == ':' ? '-' : Array.IndexOf(Invalid, c) >= 0 ? ' ' : c);
        }

        var cleaned = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length > MaxLength)
        {
            cleaned = cleaned[..MaxLength];
        }

        // Windows and SMB shares drop trailing dots and spaces; "." and ".." would escape the folder.
        cleaned = cleaned.Trim().TrimEnd('.').Trim();
        return cleaned.Length == 0 || Reserved.Contains(cleaned) ? fallback : cleaned;
    }

    /// <summary>Combines a folder and a relative name and refuses results outside the folder.</summary>
    public static string Inside(string folder, params string[] parts)
    {
        var root = Path.GetFullPath(folder);
        var full = Path.GetFullPath(Path.Combine([root, .. parts]));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Path '{full}' is outside '{root}'.");
        }

        return full;
    }
}
