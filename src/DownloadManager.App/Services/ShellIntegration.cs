using DownloadManager.Core.Diagnostics;
using Microsoft.Windows.AppLifecycle;

namespace DownloadManager.App.Services;

/// <summary>
/// Registers the app with Windows as a handler for magnet: links and .torrent files
/// (per user, no admin rights needed). Windows may still ask the user to confirm the
/// default app the first time, which is a Windows rule apps can't skip.
/// </summary>
public static class ShellIntegration
{
    private const string DisplayName = "Download Manager";
    private static readonly string[] FileTypes = [".torrent"];

    private static string ExePath => Environment.ProcessPath ?? "";

    public static void Register()
    {
        var logo = $"{ExePath},0";                         // the icon embedded in the .exe
        ActivationRegistrationManager.RegisterForProtocolActivation("magnet", logo, DisplayName, ExePath);
        ActivationRegistrationManager.RegisterForFileTypeActivation(FileTypes, logo, DisplayName, ["open"], ExePath);
        Log.Info("Registered for magnet links and .torrent files");
    }

    public static void Unregister()
    {
        ActivationRegistrationManager.UnregisterForProtocolActivation("magnet", ExePath);
        ActivationRegistrationManager.UnregisterForFileTypeActivation(FileTypes, ExePath);
        Log.Info("Unregistered magnet links and .torrent files");
    }

    /// <summary>Re-registers on start-up if the user turned it on, so moving the .exe doesn't break it.</summary>
    public static void RefreshIfEnabled()
    {
        try { if (App.Downloads.Settings.OpenTorrentLinks) Register(); }
        catch (Exception ex) { Log.Warn("Couldn't refresh magnet/.torrent registration", ex); }
    }
}
