using System.Net;
using DownloadManager.Core.Models;
using DownloadManager.Core.Tests.Support;
using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Connections.TrackerServer;
using MonoTorrent.TrackerServer;

namespace DownloadManager.Core.Tests;

/// <summary>
/// Real torrent transfers on this machine: a local tracker and a local seeder,
/// with the app's torrent engine downloading from them. No internet needed.
/// </summary>
public sealed class TorrentDownloadTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dm-torrent-tests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _content = TestServer.RandomBytes(6 * 1024 * 1024 + 123);
    private TrackerServer _tracker = null!;
    private ITrackerListener _trackerListener = null!;
    private ClientEngine _seeder = null!;
    private TorrentManager _seeding = null!;
    private Torrent _torrent = null!;
    private string _torrentFile = null!;
    private string _announceUrl = null!;

    public async Task InitializeAsync()
    {
        var seedFolder = Path.Combine(_folder, "seed");
        Directory.CreateDirectory(seedFolder);
        var source = Path.Combine(seedFolder, "big-buck-bunny.mkv");
        await File.WriteAllBytesAsync(source, _content);

        // 1. A tracker on localhost, so the two clients can find each other.
        var trackerPort = TestServer.FreePort();
        _announceUrl = $"http://127.0.0.1:{trackerPort}/announce/";
        _tracker = new TrackerServer();
        _trackerListener = TrackerListenerFactory.CreateHttp(IPAddress.Loopback, trackerPort);
        _tracker.RegisterListener(_trackerListener);
        _trackerListener.Start();

        // 2. Make a .torrent for the file.
        var creator = new TorrentCreator { Announces = { new List<string> { _announceUrl } } };
        var metadata = await creator.CreateAsync(new TorrentFileSource(source));
        _torrent = Torrent.Load(metadata);
        _torrentFile = Path.Combine(_folder, "big-buck-bunny.torrent");
        await File.WriteAllBytesAsync(_torrentFile, metadata.Encode());
        _tracker.Add(new InfoHashTrackable(_torrent));

        // 3. A seeder that already has the whole file.
        _seeder = new ClientEngine(new EngineSettingsBuilder
        {
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            DhtEndPoint = null,
            CacheDirectory = Path.Combine(_folder, "seed-cache"),
            ListenEndPoints = new() { { "ipv4", new IPEndPoint(IPAddress.Loopback, TestServer.FreePort()) } },
        }.ToSettings());
        _seeding = await _seeder.AddAsync(_torrent, seedFolder);
        await StartSeedingAsync();
    }

    private async Task StartSeedingAsync()
    {
        await _seeding.StartAsync();
        await TestApp.WaitUntilAsync(() => _seeding.State == TorrentState.Seeding, seconds: 60);
    }

    public async Task DisposeAsync()
    {
        await _seeder.StopAllAsync();
        _seeder.Dispose();
        _trackerListener.Stop();
        _tracker.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task A_torrent_file_downloads_completely_into_its_category_folder()
    {
        await using var app = new TestApp();

        var item = app.Service.AddTorrentFile(_torrentFile);
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal("Video", item.Category);
        Assert.Equal(_content.Length, item.TotalBytes);
        Assert.Equal(_content, await File.ReadAllBytesAsync(item.FilePath));
    }

    [Fact]
    public async Task A_torrent_can_be_saved_to_a_folder_the_user_chose()
    {
        await using var app = new TestApp();
        var chosen = Path.Combine(app.DataFolder, "Torrents I picked");

        var item = app.Service.AddTorrentFile(_torrentFile, saveFolder: chosen);
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(Path.Combine(chosen, "big-buck-bunny.mkv"), item.FilePath);
        Assert.Equal(_content, await File.ReadAllBytesAsync(item.FilePath));
    }

    [Fact]
    public async Task A_magnet_link_fetches_the_torrent_info_then_downloads_the_file()
    {
        await using var app = new TestApp();
        var magnet = new MagnetLink(_torrent.InfoHashes.V1OrV2, "big-buck-bunny.mkv", [_announceUrl]).ToV1String();

        var item = app.Service.AddLink(magnet);
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.NotNull(item.TorrentFile);
        Assert.Equal(_content, await File.ReadAllBytesAsync(item.FilePath));
    }

    [Fact]
    public async Task A_torrent_can_be_paused_and_resumed_after_a_restart()
    {
        await _seeding.StopAsync();                                   // nobody to download from yet
        await using var app = new TestApp();
        var item = app.Service.AddTorrentFile(_torrentFile);
        await TestApp.WaitUntilAsync(() => item.Status == DownloadStatus.Downloading && item.TotalBytes > 0);
        app.Service.Pause(item);
        await TestApp.WaitUntilAsync(() => item.Status == DownloadStatus.Paused);

        await app.RestartAsync();                                     // like quitting the app
        var reloaded = Assert.Single(app.Service.Items);
        Assert.Equal(DownloadStatus.Paused, reloaded.Status);
        Assert.Equal(_content.Length, reloaded.TotalBytes);

        await StartSeedingAsync();                                    // the seeder comes back
        app.Service.Resume(reloaded);
        await TestApp.WaitUntilDoneAsync(reloaded, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, reloaded.Status);
        Assert.Equal(_content, await File.ReadAllBytesAsync(reloaded.FilePath));
    }
}
