using System.Text.RegularExpressions;
using DownloadManager.Core.Diagnostics;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Windows.ApplicationModel.Activation;

namespace DownloadManager.App.Services;

/// <summary>
/// Turns the ways the app can be started into downloads: a magnet link clicked in a
/// browser, a .torrent file opened in Explorer, links on the command line, or a click
/// on one of our notifications.
/// </summary>
public static partial class ActivationHandler
{
    public static void Handle(AppActivationArguments activation, bool bringToFront)
    {
        switch (activation.Data)
        {
            case IProtocolActivatedEventArgs protocol:
                AddAll([protocol.Uri.OriginalString]);
                break;
            case IFileActivatedEventArgs file:
                AddAll(file.Files.Select(f => f.Path));
                break;
            case ILaunchActivatedEventArgs launch:
                AddAll(SplitCommandLine(launch.Arguments));
                break;
            case AppNotificationActivatedEventArgs notification:
                Notifier.HandleClick(notification.Arguments);
                return;                                  // the click decides what to show
        }

        if (bringToFront) App.MainWindow.ShowAndActivate();
    }

    /// <summary>
    /// Adds every magnet/web link and .torrent file in the list and ignores anything else.
    /// Used for launch arguments and for things dropped on the window. Returns how many were added.
    /// </summary>
    public static int AddAll(IEnumerable<string> values)
    {
        var added = 0;
        foreach (var value in values.Select(v => v.Trim()).Where(v => v.Length > 0))
        {
            try
            {
                if (value.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(value))
                    App.Downloads.AddTorrentFile(value);
                else if (value.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                         || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                         || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    App.Downloads.AddLink(value);
                else
                    continue;
                added++;
            }
            catch (Exception ex)
            {
                Log.Warn($"Couldn't add \"{value}\"", ex);
            }
        }
        return added;
    }

    private static IEnumerable<string> SplitCommandLine(string? commandLine) =>
        string.IsNullOrEmpty(commandLine)
            ? []
            : CommandLineToken().Matches(commandLine).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);

    [GeneratedRegex("\"([^\"]*)\"|(\\S+)")]
    private static partial Regex CommandLineToken();
}
