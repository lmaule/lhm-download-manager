using DownloadManager.Core.Engines;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;

[assembly: CollectionBehavior(DisableTestParallelization = true)]   // tests change a few static test hooks

namespace DownloadManager.Core.Tests.Support;

/// <summary>A DownloadService in its own temporary folder, cleaned up afterwards.</summary>
public sealed class TestApp : IAsyncDisposable
{
    public TestApp(string? dataFolder = null)
    {
        DiskSpace.FreeBytes = DiskSpace.RealFreeBytes;       // undo any fake from an earlier test
        DataFolder = dataFolder ?? Path.Combine(Path.GetTempPath(), "dm-tests", Guid.NewGuid().ToString("N"));
        Service = Open();
        HttpDownloadEngine.RetryDelay = TimeSpan.FromMilliseconds(50);
    }

    public string DataFolder { get; }
    public string DownloadFolder => Path.Combine(DataFolder, "Downloads");
    public DownloadService Service { get; private set; }

    /// <summary>Closes and reopens the service, like quitting and restarting the app.</summary>
    public async Task RestartAsync()
    {
        await Service.DisposeAsync();
        Service = Open();
    }

    public static async Task WaitUntilDoneAsync(DownloadItem item, int seconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (item.IsActive)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"{item.FileName} still {item.Status} after {seconds}s");
            await Task.Delay(50);
        }
    }

    public static async Task WaitUntilAsync(Func<bool> condition, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Service.DisposeAsync();
        DiskSpace.FreeBytes = DiskSpace.RealFreeBytes;
        try { Directory.Delete(DataFolder, recursive: true); } catch (IOException) { }
    }

    private DownloadService Open()
    {
        var service = new DownloadService(DataFolder);
        service.Settings.DownloadFolder = DownloadFolder;
        service.Start();
        return service;
    }
}
