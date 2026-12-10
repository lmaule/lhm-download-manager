using System.Collections.Concurrent;
using DownloadManager.Core.Models;
using MonoTorrent;
using MonoTorrent.Client;

namespace DownloadManager.Core.Engines;

/// <summary>A file inside a torrent: its path within the torrent and its size.</summary>
public sealed record TorrentFileInfo(string Path, long Length);

/// <summary>
/// Torrent and magnet downloads, built on MonoTorrent (DHT, peer exchange, encryption).
/// MonoTorrent saves "fast resume" data itself, so pausing and restarting the app
/// doesn't re-check everything. Downloads stop when complete (no seeding).
/// </summary>
public sealed class TorrentDownloadEngine : IDownloadEngine
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(500);

    private readonly ClientEngine _engine;
    private readonly string _torrentFolder;
    private readonly ConcurrentDictionary<Guid, TorrentManager> _managers = new();
    private readonly SemaphoreSlim _settingsLock = new(1, 1);
    private long _overallLimit;

    public TorrentDownloadEngine(string dataFolder)
    {
        _torrentFolder = Path.Combine(dataFolder, "torrents");
        Directory.CreateDirectory(_torrentFolder);

        _engine = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(dataFolder, "torrent-cache"),
            AutoSaveLoadFastResume = true,
            AutoSaveLoadDhtCache = true,
            AutoSaveLoadMagnetLinkMetadata = true,
        }.ToSettings());
    }

    public DownloadKind Kind => DownloadKind.Torrent;

    /// <summary>Speed cap in bytes per second shared by all torrents (0 = none). Applied within half a second.</summary>
    public long OverallLimit
    {
        get => Interlocked.Read(ref _overallLimit);
        set => Interlocked.Exchange(ref _overallLimit, value);
    }

    /// <summary>Copies a .torrent file into app storage, so the download survives the original being deleted.</summary>
    public string ImportTorrentFile(string path, Guid id)
    {
        var copy = Path.Combine(_torrentFolder, $"{id}.torrent");
        File.Copy(path, copy, overwrite: true);
        return copy;
    }

    /// <summary>The files inside a .torrent file.</summary>
    public static IReadOnlyList<TorrentFileInfo> ReadFiles(string torrentPath) =>
        Torrent.Load(torrentPath).Files.Select(f => new TorrentFileInfo(f.Path, f.Length)).ToList();

    /// <summary>The files inside a torrent download, or null while a magnet link's file list is still being fetched.</summary>
    public static IReadOnlyList<TorrentFileInfo>? FilesOf(DownloadItem item) =>
        item.TorrentFile is { } path && File.Exists(path) ? ReadFiles(path) : null;

    public async Task DownloadAsync(DownloadItem item, AppSettings settings, CancellationToken ct)
    {
        var manager = await GetManagerAsync(item, settings, ct);
        DiskSpace.EnsureAvailable(item.Folder, item.TotalBytes - (long)(manager.PartialProgress / 100 * item.TotalBytes));
        await ApplySpeedLimitsAsync(item, manager);              // before starting, so limits hold from the first byte
        await manager.StartAsync();
        try
        {
            using var timer = new PeriodicTimer(ReportInterval);
            while (!WantedFilesComplete(manager))
            {
                if (manager.State == TorrentState.Error)
                    throw new IOException(manager.Error?.Exception.Message ?? "The torrent stopped with an error.");
                Report(item, manager);
                await ApplySpeedLimitsAsync(item, manager);
                await timer.WaitForNextTickAsync(ct);
            }
            Report(item, manager);
        }
        finally
        {
            await manager.StopAsync();
        }

        await ForgetAsync(item);   // finished: free the engine's resources for it
    }

    /// <summary>
    /// Applies <see cref="DownloadItem.SkippedFiles"/> to a torrent that's already loaded, so a
    /// new choice of files takes effect straight away. If it isn't loaded, it's applied on start.
    /// </summary>
    public async Task ApplyFileChoiceAsync(DownloadItem item)
    {
        if (_managers.TryGetValue(item.Id, out var manager)) await ApplyFileChoiceAsync(item, manager);
        else if (FilesOf(item) is { } files) item.TotalBytes = WantedSize(item, files);
    }

    public async Task ForgetAsync(DownloadItem item)
    {
        if (!_managers.TryRemove(item.Id, out var manager)) return;
        if (manager.State != TorrentState.Stopped) await manager.StopAsync();
        await _engine.RemoveAsync(manager, RemoveMode.CacheDataOnly);
    }

    public async ValueTask DisposeAsync()
    {
        await _engine.StopAllAsync();
        _engine.Dispose();
    }

    private async Task<TorrentManager> GetManagerAsync(DownloadItem item, AppSettings settings, CancellationToken ct)
    {
        if (_managers.TryGetValue(item.Id, out var existing)) return existing;

        var torrent = await LoadTorrentAsync(item, ct);
        var wanted = torrent.Files.Where(f => !item.SkippedFiles.Contains(f.Path)).ToList();
        var biggestFile = (wanted.Count > 0 ? wanted : torrent.Files).MaxBy(f => f.Length)?.Path;

        item.FileName = torrent.Name;              // a single file, or the folder for multi-file torrents
        settings.PlaceInCategory(item, biggestFile);
        Directory.CreateDirectory(item.Folder);

        var manager = await _engine.AddAsync(torrent, item.Folder);
        _managers[item.Id] = manager;
        await ApplyFileChoiceAsync(item, manager);
        return manager;
    }

    private static async Task ApplyFileChoiceAsync(DownloadItem item, TorrentManager manager)
    {
        foreach (var file in manager.Files)
        {
            var priority = item.SkippedFiles.Contains(file.Path) ? Priority.DoNotDownload : Priority.Normal;
            if (file.Priority != priority) await manager.SetFilePriorityAsync(file, priority);
        }
        item.TotalBytes = WantedSize(item, manager.Files.Select(f => new TorrentFileInfo(f.Path, f.Length)));
    }

    private static long WantedSize(DownloadItem item, IEnumerable<TorrentFileInfo> files) =>
        files.Where(f => !item.SkippedFiles.Contains(f.Path)).Sum(f => f.Length);

    /// <summary>Done when every file the user wants is complete; skipped files don't count.</summary>
    private static bool WantedFilesComplete(TorrentManager manager) =>
        manager.HasMetadata && manager.Files.Where(f => f.Priority != Priority.DoNotDownload).All(f => f.BitField.AllTrue);

    /// <summary>Keeps MonoTorrent's limits in line with ours (they can change while it runs).</summary>
    private async Task ApplySpeedLimitsAsync(DownloadItem item, TorrentManager manager)
    {
        var itemLimit = ToRate(item.SpeedLimit);
        if (manager.Settings.MaximumDownloadRate != itemLimit)
            await manager.UpdateSettingsAsync(new TorrentSettingsBuilder(manager.Settings) { MaximumDownloadRate = itemLimit }.ToSettings());

        var overall = ToRate(OverallLimit);
        if (_engine.Settings.MaximumDownloadRate == overall || !await _settingsLock.WaitAsync(0)) return;
        try
        {
            if (_engine.Settings.MaximumDownloadRate != overall)
                await _engine.UpdateSettingsAsync(new EngineSettingsBuilder(_engine.Settings) { MaximumDownloadRate = overall }.ToSettings());
        }
        finally
        {
            _settingsLock.Release();
        }
    }

    private static int ToRate(long bytesPerSecond) => (int)Math.Clamp(bytesPerSecond, 0, int.MaxValue);   // MonoTorrent: 0 = unlimited

    /// <summary>Uses the saved .torrent if we have one, otherwise fetches it from the swarm (magnet links).</summary>
    private async Task<Torrent> LoadTorrentAsync(DownloadItem item, CancellationToken ct)
    {
        if (item.TorrentFile is { } saved && File.Exists(saved))
            return await Torrent.LoadAsync(saved);

        var magnet = MagnetLink.Parse(item.Source);
        if (!string.IsNullOrEmpty(magnet.Name)) item.FileName = magnet.Name;

        var metadata = await _engine.DownloadMetadataAsync(magnet, ct);
        item.TorrentFile = Path.Combine(_torrentFolder, $"{item.Id}.torrent");
        await File.WriteAllBytesAsync(item.TorrentFile, metadata.ToArray(), ct);
        return Torrent.Load(metadata.Span);
    }

    private static void Report(DownloadItem item, TorrentManager manager)
    {
        item.DownloadedBytes = (long)(manager.PartialProgress / 100 * item.TotalBytes);
        item.Speed = manager.Monitor.DownloadRate;
        item.Seeds = manager.Peers.Seeds;
        item.Peers = manager.OpenConnections;
    }
}
