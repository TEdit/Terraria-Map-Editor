using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using Velopack;

namespace TEdit5.Services;

internal sealed record PortableRelease(string Version, Uri Download);

internal static class PortableUpdates
{
    private const string Releases = "https://api.github.com/repos/TEdit/Terraria-Map-Editor/releases?per_page=100";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 8 * 1024 * 1024
    };
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private sealed record Release(string? TagName, bool Draft, bool Prerelease, Asset[]? Assets);
    private sealed record Asset(string Name, string State, long Size, string BrowserDownloadUrl);

    // Normalize both the short release label (5.3-beta10) and full package version
    // (5.3.0-beta.10) before comparing. Numeric prerelease identifiers sort numerically.
    private const string Number = @"(?:0|[1-9][0-9]{0,8})";
    private static readonly Regex Label = new(
        $@"\A({Number}\.{Number})(?:\.({Number}))?(?:-(alpha|beta)\.?({Number})(\.{Number})?)?\z",
        RegexOptions.CultureInvariant);

    private static SemanticVersion? Parse(string? label, out UpdateChannel tier)
    {
        var match = Label.Match(label ?? "");
        tier = match.Groups[3].Value switch
        {
            "beta" => UpdateChannel.Beta,
            "alpha" => UpdateChannel.Alpha,
            _ => UpdateChannel.Stable
        };
        if (!match.Success) return null;
        var version = match.Groups[1].Value + "." + (match.Groups[2].Success ? match.Groups[2].Value : "0");
        if (tier != UpdateChannel.Stable)
            version += $"-{match.Groups[3].Value}.{match.Groups[4].Value}{match.Groups[5].Value}";
        return SemanticVersion.TryParse(version, out var parsed) ? parsed : null;
    }

    internal static UpdateChannel ChannelFor(string version)
    {
        Parse(version, out var tier);
        return tier;
    }

    internal static async Task<PortableRelease?> CheckAsync(string rid, string current, UpdateChannel tier,
        CancellationToken cancellation, HttpClient? client = null)
    {
        if (rid is not ("win-x64" or "osx-x64" or "osx-arm64" or "linux-x64"))
            throw new PlatformNotSupportedException(rid);
        var latest = Parse(current, out _) ?? throw new FormatException(current);
        using var request = new HttpRequestMessage(HttpMethod.Get, Releases);
        request.Headers.UserAgent.ParseAdd("TEdit");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await (client ?? Client).SendAsync(request, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
        var releases = JsonSerializer.Deserialize<Release[]>(bytes, Json) ?? throw new JsonException();
        PortableRelease? best = null;
        foreach (var release in releases)
        {
            cancellation.ThrowIfCancellationRequested();
            if (release.Draft || release.Assets == null || release.TagName is not { } tag) continue;
            var candidate = Parse(tag, out var channel);
            if (candidate == null || candidate <= latest || channel > tier ||
                (release.Prerelease && channel == UpdateChannel.Stable)) continue;

            // Only offer the exact published ZIP. Never launch a URL supplied by the feed.
            var name = $"TEditAvalonia-{tag}-{rid}.zip";
            var download = $"{DesktopStartup.Repository}/releases/download/{tag}/{name}";
            if (!release.Assets.Any(asset => asset.Name == name && asset.State == "uploaded" &&
                asset.Size > 0 && asset.BrowserDownloadUrl == download)) continue;
            latest = candidate;
            best = new(MainWindowViewModel.FormatVersion(candidate.ToString()), new Uri(download));
        }
        return best;
    }
}
