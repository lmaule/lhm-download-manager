using System.Net;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Connections.TrackerServer;
using MonoTorrent.TrackerServer;

namespace DownloadManager.Core.Tests.Support;

/// <summary>
/// A tiny BitTorrent network on this machine: a tracker plus a seeder that has every file.
/// Tests add torrents to it, then download them with the app's own torrent engine.
/// </summary>
public sealed class LocalSwarm : IAsyncDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dm-swarm", Guid.NewGuid().ToString("N"));
    private readonly TrackerServer _tracker = new();
    private readonly ITrackerListener _trackerListener;
    private readonly ClientEngine _seeder;

    public LocalSwarm()
    {
        var trackerPort = TestServer.FreePort();
        AnnounceUrl = $"http://127.0.0.1:{trackerPort}/announce/";
        _trackerListener = TrackerListenerFactory.CreateHttp(IPAddress.Loopback, trackerPort);
        _tracker.RegisterListener(_trackerListener);
        _trackerListener.Start();

        _seeder = new ClientEngine(new EngineSettingsBuilder
        {
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            DhtEndPoint = null,
            CacheDirectory = Path.Combine(_folder, "seed-cache"),
            ListenEndPoints = new() { { "ipv4", new IPEndPoint(IPAddress.Loopback, TestServer.FreePort()) } },
        }.ToSettings());
    }

    public string AnnounceUrl { get; }

    /// <summary>
    /// Makes a torrent of the given files (one file → a single-file torrent; several → a folder
    /// called <paramref name="name"/>), starts seeding it, and returns it with its .torrent path.
    /// </summary>
    public async Task<(Torrent Torrent, string TorrentFile, TorrentManager Seeding)> SeedAsync(string name, Dictionary<string, byte[]> files)
    {
        var seedFolder = Path.Combine(_folder, "seed", Guid.NewGuid().ToString("N"));
        var root = files.Count == 1 ? seedFolder : Path.Combine(seedFolder, name);
        foreach (var (path, content) in files)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, content);
        }

        var creator = new TorrentCreator { Announces = { new List<string> { AnnounceUrl } } };
        var source = files.Count == 1 ? Path.Combine(root, files.Keys.Single()) : root;
        var metadata = await creator.CreateAsync(new TorrentFileSource(source));
        var torrent = Torrent.Load(metadata);
        var torrentFile = Path.Combine(_folder, $"{Guid.NewGuid():N}.torrent");
        await File.WriteAllBytesAsync(torrentFile, metadata.Encode());
        _tracker.Add(new InfoHashTrackable(torrent));

        var seeding = await _seeder.AddAsync(torrent, seedFolder);
        await StartSeedingAsync(seeding);
        return (torrent, torrentFile, seeding);
    }

    public static async Task StartSeedingAsync(TorrentManager seeding)
    {
        await seeding.StartAsync();
        await TestApp.WaitUntilAsync(() => seeding.State == TorrentState.Seeding, seconds: 60);
    }

    public async ValueTask DisposeAsync()
    {
        await _seeder.StopAllAsync();
        _seeder.Dispose();
        _trackerListener.Stop();
        _tracker.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
