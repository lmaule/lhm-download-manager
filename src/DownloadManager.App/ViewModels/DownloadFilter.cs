using DownloadManager.Core.Models;

namespace DownloadManager.App.ViewModels;

/// <summary>Which downloads a navigation item shows.</summary>
public sealed record DownloadFilter(string Title, Func<DownloadItem, bool> Matches, bool IsHistory = false)
{
    public static readonly DownloadFilter All = new("All downloads", _ => true);

    public static DownloadFilter FromTag(string tag) => tag switch
    {
        "active" => new("Downloading", i => i.IsActive),
        "paused" => new("Paused", i => i.Status == DownloadStatus.Paused),
        "completed" => new("Completed", i => i.Status == DownloadStatus.Completed),
        "torrents" => new("Torrents", i => i.Kind == DownloadKind.Torrent),
        "history" => new("History", i => i.Status is DownloadStatus.Completed or DownloadStatus.Failed, IsHistory: true),
        _ => All,
    };

    public static DownloadFilter ForCategory(string name) => new(name, i => i.Category == name);
}
