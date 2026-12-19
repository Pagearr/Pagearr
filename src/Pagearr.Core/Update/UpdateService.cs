using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Pagearr.Common;
using Pagearr.Core.Http;

namespace Pagearr.Core.Update;

public sealed record ReleaseVersion(string Version, DateTime? Published, bool PreRelease);

public sealed record UpdateStatus(string CurrentVersion, string? LatestVersion, bool UpdateAvailable, IReadOnlyList<ReleaseVersion> Releases, string? Error, DateTime Checked);

/// <summary>
/// Looks up published image versions on Docker Hub. Pagearr runs in Docker, so it never updates itself:
/// like Sonarr in a container, the page tells the user that a newer image exists.
/// </summary>
public sealed partial class UpdateService(ExternalHttp http, ILogger<UpdateService> logger)
{
    private static readonly Uri Tags = new("https://hub.docker.com/v2/repositories/aceboyden/pagearr/tags?page_size=50&ordering=last_updated");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private UpdateStatus? _cached;

    public async Task<UpdateStatus> CheckAsync(bool force, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!force && _cached is not null && _cached.Checked > DateTime.UtcNow.AddHours(-1))
            {
                return _cached;
            }

            var current = BuildInfo.Version.Split('+')[0];
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(15));
                using var response = await http.GetAsync(Tags, cts.Token);
                response.Response.EnsureSuccessStatusCode();
                using var doc = await JsonDocument.ParseAsync(await response.Response.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
                var releases = doc.RootElement.GetProperty("results").EnumerateArray()
                    .Select(t => (Name: t.GetProperty("name").GetString() ?? string.Empty, Date: t.TryGetProperty("last_updated", out var d) && d.TryGetDateTime(out var date) ? date.ToUniversalTime() : (DateTime?)null))
                    .Where(t => SemVer().IsMatch(t.Name))
                    .Select(t => new ReleaseVersion(t.Name, t.Date, t.Name.Contains('-', StringComparison.Ordinal)))
                    .OrderByDescending(r => r.Version, Comparer<string>.Create(Compare))
                    .Take(20)
                    .ToList();
                var latest = releases.FirstOrDefault(r => !r.PreRelease || IsPreRelease(current))?.Version;
                _cached = new UpdateStatus(current, latest, latest is not null && Compare(latest, current) > 0, releases, null, DateTime.UtcNow);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogWarning("Could not check for updates: {Error}", e.Message);
                _cached = new UpdateStatus(current, null, false, [], $"Could not reach Docker Hub: {e.Message}", DateTime.UtcNow);
            }

            return _cached;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Semantic version order: 0.1.0-beta.9 &lt; 0.1.0-beta.10 &lt; 0.1.0. Unparseable versions sort first.</summary>
    public static int Compare(string? a, string? b)
    {
        var (coreA, preA) = Parse(a);
        var (coreB, preB) = Parse(b);
        var core = coreA.CompareTo(coreB);
        if (core != 0)
        {
            return core;
        }

        if (preA is null || preB is null)
        {
            return preA is null ? (preB is null ? 0 : 1) : -1;
        }

        return PreNumber(preA).CompareTo(PreNumber(preB)) is var n && n != 0 ? n : string.CompareOrdinal(preA, preB);
    }

    private static bool IsPreRelease(string version) => version.Contains('-', StringComparison.Ordinal);

    private static (Version Core, string? Pre) Parse(string? version)
    {
        var parts = (version ?? string.Empty).Split('+')[0].Split('-', 2);
        return (System.Version.TryParse(parts[0], out var v) ? v : new Version(0, 0), parts.Length > 1 ? parts[1] : null);
    }

    private static int PreNumber(string pre) =>
        int.TryParse(pre[(pre.LastIndexOf('.') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[a-z]+\.\d+)?$")]
    private static partial Regex SemVer();
}
