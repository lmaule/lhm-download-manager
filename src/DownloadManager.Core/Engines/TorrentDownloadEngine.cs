using System.Collections.Concurrent;
using DownloadManager.Core.Models;
using MonoTorrent;
using MonoTorrent.Client;

namespace DownloadManager.Core.Engines;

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

    /// <summary>Copies a .torrent file into app storage, so the download survives the original being deleted.</summary>
    public string ImportTorrentFile(string path, Guid id)
    {
        var copy = Path.Combine(_torrentFolder, $"{id}.torrent");
        File.Copy(path, copy, overwrite: true);
        return copy;
    }

    public async Task DownloadAsync(DownloadItem item, AppSettings settings, CancellationToken ct)
    {
        var manager = await GetManagerAsync(item, settings, ct);
        DiskSpace.EnsureAvailable(item.Folder, item.TotalBytes - (long)(manager.Progress / 100 * item.TotalBytes));
        await manager.StartAsync();
        try
        {
            using var timer = new PeriodicTimer(ReportInterval);
            while (!manager.Complete)
            {
                if (manager.State == TorrentState.Error)
                    throw new IOException(manager.Error?.Exception.Message ?? "The torrent stopped with an error.");
                Report(item, manager);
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
        var biggestFile = torrent.Files.MaxBy(f => f.Length)?.Path;

        item.FileName = torrent.Name;              // a single file, or the folder for multi-file torrents
        item.TotalBytes = torrent.Size;
        settings.PlaceInCategory(item, biggestFile);
        Directory.CreateDirectory(item.Folder);

        var manager = await _engine.AddAsync(torrent, item.Folder);
        _managers[item.Id] = manager;
        return manager;
    }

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
        item.DownloadedBytes = (long)(manager.Progress / 100 * item.TotalBytes);
        item.Speed = manager.Monitor.DownloadRate;
        item.Seeds = manager.Peers.Seeds;
        item.Peers = manager.OpenConnections;
    }
}
