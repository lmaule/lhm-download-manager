using System.Diagnostics;
using DownloadManager.Core.Models;

namespace DownloadManager.App.Helpers;

/// <summary>Opening files and folders with Windows Explorer.</summary>
public static class ShellHelpers
{
    /// <summary>Opens a file, a folder, or a web page (https://…) in the default browser.</summary>
    public static void Open(string path)
    {
        if (File.Exists(path) || Directory.Exists(path) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>Opens Explorer with the file selected (or just its folder if the file is gone).</summary>
    public static void ShowInFolder(DownloadItem item)
    {
        if (File.Exists(item.FilePath) || Directory.Exists(item.FilePath))
            Process.Start("explorer.exe", $"/select,\"{item.FilePath}\"");
        else
            OpenFolder(item.Folder);
    }

    public static void OpenFolder(string folder)
    {
        if (Directory.Exists(folder)) Process.Start("explorer.exe", $"\"{folder}\"");
    }
}
