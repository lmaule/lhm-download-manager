using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Services;
using Windows.ApplicationModel.DataTransfer;

namespace DownloadManager.App.Services;

/// <summary>
/// When "Offer to download links I copy" is on, copying a magnet link or a link to a file
/// shows a notification asking whether to download it. Plain web pages are ignored, and each
/// link is only offered once.
/// </summary>
public static class ClipboardWatcher
{
    private static string? _lastOffered;

    /// <summary>Called by the tray icon's window whenever the clipboard changes.</summary>
    public static async void OnClipboardChanged()
    {
        if (!App.Downloads.Settings.WatchClipboard) return;
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text)) return;
            var link = LinkDetector.FindDownloadLink(await content.GetTextAsync(), App.Downloads.Settings);

            if (link is null || link == _lastOffered) return;
            if (App.Downloads.Items.Any(i => i.Source == link)) return;   // already downloading it (or we copied it)
            _lastOffered = link;
            Notifier.OfferDownload(link);
        }
        catch (Exception ex)
        {
            // Another app may hold the clipboard open; just miss this one.
            Log.Info($"Couldn't read the clipboard: {ex.Message}");
        }
    }
}
