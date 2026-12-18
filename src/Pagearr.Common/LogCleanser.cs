using System.Text.RegularExpressions;

namespace Pagearr.Common;

/// <summary>Removes API keys, passwords and tokens from log text (like Sonarr's CleanseLogMessage).</summary>
public static partial class LogCleanser
{
    public static string Cleanse(string message) => Secrets().Replace(message, m => m.Groups["prefix"].Value + "(removed)");

    [GeneratedRegex(
        @"(?<prefix>(?:[?&](?:apikey|api_key|token|password|passwd|pass|auth|key)=)|(?:X-Api-Key[""']?\s*[:=]\s*[""']?)|(?:""(?:apiKey|password|token|secret)""\s*:\s*"")|(?:Bearer\s+)|(?:Basic\s+)|(?:/bot)|(?:/webhooks/\d+/)|(?:""(?:clientSecret|apikey|api_key|accessToken)""\s*:\s*"")|(?://[^/\s:@]+:(?=[^/\s@]+@)))[^&\s""',@]+",
        RegexOptions.IgnoreCase)]
    private static partial Regex Secrets();
}
