namespace DownloadManager.Core.Models;

public sealed class AppSettings
{
    public string DownloadFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public int MaxConcurrentDownloads { get; set; } = 3;

    /// <summary>How many parallel connections (parts) one HTTP download may use.</summary>
    public int ConnectionsPerDownload { get; set; } = 8;

    /// <summary>Save into Downloads\Video, Downloads\Music… instead of straight into Downloads.</summary>
    public bool UseCategoryFolders { get; set; } = true;

    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Closing the window keeps the app (and downloads) running in the notification area.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Show a Windows notification when a download finishes or fails.</summary>
    public bool NotifyWhenFinished { get; set; } = true;

    /// <summary>Whether the user asked Windows to open magnet links and .torrent files with this app.</summary>
    public bool OpenTorrentLinks { get; set; }

    /// <summary>Whether the overall speed limit is on (it can be switched from the tray menu).</summary>
    public bool SpeedLimitEnabled { get; set; }

    /// <summary>The overall speed limit in MB/s, shared by every download, when enabled.</summary>
    public double SpeedLimitMBps { get; set; } = 5;

    /// <summary>Offer to download magnet links and links to files that the user copies.</summary>
    public bool WatchClipboard { get; set; }

    /// <summary>Look for a newer release on GitHub when the app starts.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>A release the user chose to skip, e.g. "v1.3.0". Its update notice isn't shown again.</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>The overall limit in bytes per second, or 0 when there's no limit.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long SpeedLimitBytesPerSecond =>
        SpeedLimitEnabled && SpeedLimitMBps > 0 ? (long)(SpeedLimitMBps * 1024 * 1024) : 0;

    public List<Category> Categories { get; set; } = Category.Defaults();

    public string CategoryFor(string fileName) =>
        Categories.FirstOrDefault(c => c.Matches(fileName))?.Name ?? Category.Other;

    /// <summary>
    /// Sets the item's category (unless the user chose one) and the folder it saves to.
    /// Engines call this again when they learn the real file name, before writing any data.
    /// </summary>
    /// <param name="nameForCategory">File name to judge the category by, if not the item's own
    /// (a torrent folder is judged by its biggest file).</param>
    public void PlaceInCategory(DownloadItem item, string? nameForCategory = null)
    {
        if (item.AutoCategory || string.IsNullOrEmpty(item.Category))
            item.Category = CategoryFor(nameForCategory ?? item.FileName);

        if (item.CustomFolder) return;                 // the user chose where this one goes
        item.Folder = UseCategoryFolders ? Path.Combine(DownloadFolder, item.Category) : DownloadFolder;
    }
}
