using System.Net.Http.Headers;
using System.Text.Json;
using DownloadManager.Core.Diagnostics;

namespace DownloadManager.Core.Services;

/// <summary>A newer release than the one running.</summary>
public sealed record UpdateInfo(string Tag, Version Version, string PageUrl);

/// <summary>Asks GitHub for the latest release and says whether it's newer than this one.</summary>
public sealed class UpdateChecker(HttpClient http, string latestReleaseUrl = UpdateChecker.GitHubLatestRelease)
{
    public const string GitHubLatestRelease = "https://api.github.com/repos/lmaule/lhm-download-manager/releases/latest";
    public const string ReleasesPage = "https://github.com/lmaule/lhm-download-manager/releases/latest";

    /// <returns>The newer release, or null if this one is up to date or GitHub couldn't be reached.</returns>
    public async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, latestReleaseUrl);
            request.Headers.UserAgent.ParseAdd("lhm-download-manager");          // GitHub requires one
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var release = json.RootElement;
            if (IsTrue(release, "draft") || IsTrue(release, "prerelease")) return null;

            var tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            if (!TryParseVersion(tag, out var latest) || latest <= Normalise(current)) return null;

            var page = release.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            return new UpdateInfo(tag!, latest, page ?? ReleasesPage);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        {
            Log.Info($"Update check skipped: {ex.Message}");                    // offline etc.: try again next start
            return null;
        }
    }

    /// <summary>"v1.2.0", "1.2", "v1.2.0-beta+abc" → 1.2.0.</summary>
    public static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var text = tag.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        if (!Version.TryParse(text, out var parsed)) return false;
        version = Normalise(parsed);
        return true;
    }

    /// <summary>Compares as major.minor.patch, so 1.2.0.0 and 1.2.0 count as the same.</summary>
    private static Version Normalise(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
