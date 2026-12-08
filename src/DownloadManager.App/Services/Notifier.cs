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
    private static bool _registered;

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
