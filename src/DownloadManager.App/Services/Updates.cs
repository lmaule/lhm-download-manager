using System.Reflection;
using DownloadManager.Core.Services;

namespace DownloadManager.App.Services;

/// <summary>Checks GitHub for a newer release (on start-up if enabled, or from Settings).</summary>
public static class Updates
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>This app's version, e.g. 1.2.0 (set from the release tag when built by GitHub Actions).</summary>
    public static Version CurrentVersion { get; } =
        UpdateChecker.TryParseVersion(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out var v)
            ? v : new Version(0, 0, 0);

    public static Task<UpdateInfo?> CheckAsync() => new UpdateChecker(Http).CheckAsync(CurrentVersion);

    /// <summary>A little after start-up (so it doesn't slow the launch), look for a release the user hasn't skipped.</summary>
    public static async void CheckOnStartup()
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        if (!App.Downloads.Settings.CheckForUpdates) return;
        if (await CheckAsync() is { } update && update.Tag != App.Downloads.Settings.SkippedVersion)
            App.DownloadsView.AvailableUpdate = update;
    }
}
