using DownloadManager.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;

namespace DownloadManager.App.Helpers;

/// <summary>
/// Display text for the UI. Called from XAML with x:Bind functions, e.g.
/// {x:Bind helpers:Format.Bytes(TotalBytes), Mode=OneWay}, so no value converters are needed.
/// </summary>
public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];
    private static readonly Dictionary<string, SolidColorBrush> CategoryBrushes = [];

    public static string Bytes(long bytes)
    {
        if (bytes < 0) return "Unknown size";
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {Units[unit]}";
    }

    public static string Badge(string extension, DownloadKind kind) =>
        kind == DownloadKind.Torrent ? "TOR" : extension.Length is > 0 and <= 4 ? extension : "FILE";

    public static string Meta(long totalBytes, string category, DownloadKind kind) =>
        string.Join(" · ", new[] { Bytes(totalBytes), category, kind == DownloadKind.Torrent ? "Torrent" : null }.Where(s => s is not null));

    public static string Status(DownloadStatus status, double percent, long speed) => status switch
    {
        DownloadStatus.Downloading => speed > 0 ? $"{percent:0}% · {Bytes(speed)}/s" : $"{percent:0}% · connecting",
        DownloadStatus.Paused => $"Paused · {percent:0}%",
        _ => status.ToString(),
    };

    public static string Detail(DownloadStatus status, long speed, long downloaded, long total, int parts,
        DownloadKind kind, int peers, int seeds, DateTime? completedAt, string? error) => status switch
    {
        DownloadStatus.Downloading when kind == DownloadKind.Torrent => $"{peers} peers · {seeds} seeds · {TimeLeft(speed, downloaded, total)}",
        DownloadStatus.Downloading => $"{TimeLeft(speed, downloaded, total)} · {parts} {(parts == 1 ? "part" : "parts")}",
        DownloadStatus.Failed => error ?? "Failed",
        DownloadStatus.Completed => completedAt is { } at ? When(at) : "",
        DownloadStatus.Paused => "Resumable",
        _ => "Waiting for a free slot",
    };

    /// <summary>Segoe Fluent Icons glyph for the row's main button.</summary>
    public static string ActionGlyph(DownloadStatus status) => status switch
    {
        DownloadStatus.Downloading or DownloadStatus.Queued => "",   // pause
        DownloadStatus.Failed => "",                                 // retry
        DownloadStatus.Completed => "",                              // open folder
        _ => "",                                                     // play
    };

    public static string ActionName(DownloadStatus status) => status switch
    {
        DownloadStatus.Downloading or DownloadStatus.Queued => "Pause",
        DownloadStatus.Failed => "Retry",
        DownloadStatus.Completed => "Show in folder",
        _ => "Resume",
    };

    public static SolidColorBrush CategoryBrush(string category)
    {
        if (CategoryBrushes.TryGetValue(category, out var cached)) return cached;
        var hex = App.Downloads.Settings.Categories.FirstOrDefault(c => c.Name == category)?.Color ?? "#6E6E6E";
        return CategoryBrushes[category] = new SolidColorBrush(ParseColor(hex));
    }

    /// <summary>Forget cached colours after the categories are edited.</summary>
    public static void ResetCategoryBrushes() => CategoryBrushes.Clear();

    private static Windows.UI.Color ParseColor(string hex)
    {
        hex = hex.TrimStart('#');
        return hex.Length == 6 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var rgb)
            ? ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Colors.Gray;
    }

    private static string TimeLeft(long speed, long downloaded, long total)
    {
        if (speed <= 0 || total <= 0) return "calculating…";
        var left = TimeSpan.FromSeconds((total - downloaded) / (double)speed);
        return left.TotalHours >= 1 ? $"{(int)left.TotalHours} h {left.Minutes} min left"
            : left.TotalMinutes >= 1 ? $"{(int)left.TotalMinutes} min left"
            : $"{Math.Max(1, (int)left.TotalSeconds)} s left";
    }

    private static string When(DateTime at) =>
        at.Date == DateTime.Today ? $"Today, {at:HH:mm}"
        : at.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {at:HH:mm}"
        : at.ToString("d MMM yyyy, HH:mm");
}
