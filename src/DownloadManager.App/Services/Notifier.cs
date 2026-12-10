using DownloadManager.App.Helpers;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace DownloadManager.App.Services;

/// <summary>Windows notifications: "download complete" (with Open / Show in folder) and "download failed".</summary>
public static class Notifier
{
    private const string ActionKey = "action";
    private const string IdKey = "id";
    private const string OfferKey = "offer";
    private static bool _registered;

    /// <summary>Links offered by the clipboard watcher, by offer id (links can be too long for a notification's arguments).</summary>
    private static readonly Dictionary<string, string> Offers = [];

    public static void Initialize()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, args) =>
                App.MainWindow.DispatcherQueue.TryEnqueue(() => HandleClick(args.Arguments));
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            Log.Warn("Notifications are unavailable on this system", ex);   // the app works fine without them
        }
    }

    public static void Shutdown()
    {
        if (_registered) AppNotificationManager.Default.Unregister();
    }

    public static void DownloadFinished(DownloadItem item)
    {
        if (!_registered || !App.Downloads.Settings.NotifyWhenFinished) return;

        var builder = new AppNotificationBuilder().AddArgument(ActionKey, "show").AddArgument(IdKey, item.Id.ToString());
        if (item.Status == DownloadStatus.Completed)
        {
            builder.AddText("Download complete")
                .AddText(item.FileName)
                .AddButton(new AppNotificationButton("Open").AddArgument(ActionKey, "open").AddArgument(IdKey, item.Id.ToString()))
                .AddButton(new AppNotificationButton("Show in folder").AddArgument(ActionKey, "folder").AddArgument(IdKey, item.Id.ToString()));
        }
        else
        {
            builder.AddText("Download failed").AddText(item.FileName).AddText(item.Error ?? "");
        }
        Show(builder);
    }

    /// <summary>"Download this?" for a link the user just copied.</summary>
    public static void OfferDownload(string link)
    {
        if (!_registered) return;
        var offer = Guid.NewGuid().ToString("N");
        Offers[offer] = link;

        var label = link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
            ? "Magnet link" + (System.Web.HttpUtility.ParseQueryString(link[(link.IndexOf('?') + 1)..])["dn"] is { } name ? $": {name}" : "")
            : Uri.UnescapeDataString(Path.GetFileName(new Uri(link).AbsolutePath));

        Show(new AppNotificationBuilder()
            .AddArgument(ActionKey, "show")
            .AddText("Download this?")
            .AddText(label)
            .AddButton(new AppNotificationButton("Download").AddArgument(ActionKey, "add").AddArgument(OfferKey, offer))
            .AddButton(new AppNotificationButton("Not now").AddArgument(ActionKey, "dismiss")));
    }

    /// <summary>A plain information notification, e.g. "still running in the tray".</summary>
    public static void ShowMessage(string title, string text)
    {
        if (_registered) Show(new AppNotificationBuilder().AddArgument(ActionKey, "show").AddText(title).AddText(text));
    }

    public static void HandleClick(IDictionary<string, string> arguments)
    {
        arguments.TryGetValue(ActionKey, out var action);
        var item = arguments.TryGetValue(IdKey, out var id)
            ? App.Downloads.Items.FirstOrDefault(i => i.Id.ToString() == id)
            : null;

        switch (action)
        {
            case "add" when arguments.TryGetValue(OfferKey, out var offer) && Offers.Remove(offer, out var link):
                try { App.Downloads.AddLink(link); }
                catch (Exception ex) { Log.Warn($"Couldn't add copied link {link}", ex); }
                break;
            case "dismiss":
                break;
            case "open" when item is not null:
                ShellHelpers.Open(item.FilePath);
                break;
            case "folder" when item is not null:
                ShellHelpers.ShowInFolder(item);
                break;
            default:
                App.MainWindow.ShowAndActivate();
                break;
        }
    }

    private static void Show(AppNotificationBuilder builder)
    {
        try { AppNotificationManager.Default.Show(builder.BuildNotification()); }
        catch (Exception ex) { Log.Warn("Couldn't show a notification", ex); }
    }
}
