using DownloadManager.Core.Models;

namespace DownloadManager.Core.Services;

/// <summary>
/// Decides whether copied text is something worth offering to download: a magnet link,
/// or a web link to a file (by extension). Plain web pages are ignored, so copying
/// an ordinary link doesn't pop up an offer.
/// </summary>
public static class LinkDetector
{
    private static readonly string[] AlwaysDownloadable = ["torrent", "bin", "dmg", "apk", "pkg"];

    /// <returns>The link, tidied up, or null if it isn't a download link.</returns>
    public static string? FindDownloadLink(string? text, AppSettings settings)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 8192 || text.Any(char.IsWhiteSpace)) return null;

        if (text.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
            return text.Contains("xt=urn:bt", StringComparison.OrdinalIgnoreCase) ? text : null;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;

        var extension = Path.GetExtension(uri.AbsolutePath).TrimStart('.').ToLowerInvariant();
        if (extension.Length == 0) return null;
        var downloadable = settings.Categories.Any(c => c.Extensions.Contains(extension)) || AlwaysDownloadable.Contains(extension);
        return downloadable ? text : null;
    }
}
