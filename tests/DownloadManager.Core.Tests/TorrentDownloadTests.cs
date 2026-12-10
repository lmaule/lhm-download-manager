using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using DownloadManager.Core.Tests.Support;
using MonoTorrent;
using MonoTorrent.Client;

namespace DownloadManager.Core.Tests;

/// <summary>
/// Real torrent transfers on this machine: a local tracker and seeder, with the app's
/// torrent engine downloading from them. No internet needed.
/// </summary>
public sealed class TorrentDownloadTests : IAsyncLifetime
{
    private readonly byte[] _content = TestServer.RandomBytes(6 * 1024 * 1024 + 123);
    private LocalSwarm _swarm = null!;
    private Torrent _torrent = null!;
    private string _torrentFile = null!;
    private TorrentManager _seeding = null!;

    public async Task InitializeAsync()
    {
        _swarm = new LocalSwarm();
        (_torrent, _torrentFile, _seeding) = await _swarm.SeedAsync("big-buck-bunny.mkv", new() { ["big-buck-bunny.mkv"] = _content });
    }

    public async Task DisposeAsync() => await _swarm.DisposeAsync();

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
        var magnet = new MagnetLink(_torrent.InfoHashes.V1OrV2, "big-buck-bunny.mkv", [_swarm.AnnounceUrl]).ToV1String();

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

        await LocalSwarm.StartSeedingAsync(_seeding);                 // the seeder comes back
        app.Service.Resume(reloaded);
        await TestApp.WaitUntilDoneAsync(reloaded, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, reloaded.Status);
        Assert.Equal(_content, await File.ReadAllBytesAsync(reloaded.FilePath));
    }

    [Fact]
    public async Task Only_the_chosen_files_of_a_torrent_are_downloaded()
    {
        var episodes = new Dictionary<string, byte[]>
        {
            ["Episode 1.mkv"] = TestServer.RandomBytes(3 * 1024 * 1024 + 1),
            ["Episode 2.mkv"] = TestServer.RandomBytes(3 * 1024 * 1024 + 2),
            ["Extras/poster.jpg"] = TestServer.RandomBytes(200_000),
        };
        var (_, torrentFile, _) = await _swarm.SeedAsync("Season 1", episodes);
        await using var app = new TestApp();

        var files = DownloadManager.Core.Services.DownloadService.ReadTorrentFiles(torrentFile);
        Assert.Equal(3, files.Count);
        var skip = files.Where(f => f.Path != "Episode 2.mkv").Select(f => f.Path).ToList();

        var item = app.Service.AddTorrentFile(torrentFile, skippedFiles: skip);
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(episodes["Episode 2.mkv"].Length, item.TotalBytes);      // size counts the chosen file only
        Assert.Equal(episodes["Episode 2.mkv"], await File.ReadAllBytesAsync(Path.Combine(item.FilePath, "Episode 2.mkv")));
        Assert.False(File.Exists(Path.Combine(item.FilePath, "Extras", "poster.jpg")));
    }

    [Fact]
    public async Task The_file_choice_can_be_changed_after_adding()
    {
        var parts = new Dictionary<string, byte[]>
        {
            ["a.bin"] = TestServer.RandomBytes(2 * 1024 * 1024 + 3),
            ["b.bin"] = TestServer.RandomBytes(2 * 1024 * 1024 + 4),
        };
        var (_, torrentFile, seeding) = await _swarm.SeedAsync("Pack", parts);
        await seeding.StopAsync();                                    // hold the download so we can change our mind
        await using var app = new TestApp();

        var item = app.Service.AddTorrentFile(torrentFile);
        await TestApp.WaitUntilAsync(() => item.Status == DownloadStatus.Downloading && item.TotalBytes > 0);
        Assert.Equal(parts.Values.Sum(p => p.Length), item.TotalBytes);

        await app.Service.ChooseTorrentFilesAsync(item, ["b.bin"]);
        Assert.Equal(parts["a.bin"].Length, item.TotalBytes);
        await Assert.ThrowsAsync<ArgumentException>(() => app.Service.ChooseTorrentFilesAsync(item, ["a.bin", "b.bin"]));

        await LocalSwarm.StartSeedingAsync(seeding);
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(parts["a.bin"], await File.ReadAllBytesAsync(Path.Combine(item.FilePath, "a.bin")));
    }

    [Fact]
    public async Task A_torrent_respects_its_speed_limit()
    {
        var (_, torrentFile, _) = await _swarm.SeedAsync("limited.bin", new() { ["limited.bin"] = TestServer.RandomBytes(6 * 1024 * 1024) });
        await using var app = new TestApp();

        var item = app.Service.AddTorrentFile(torrentFile);
        app.Service.SetSpeedLimit(item, 1024 * 1024);                 // 6 MB at 1 MB/s → about 6 seconds
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(3), $"took only {clock.Elapsed.TotalSeconds:0.0}s");
    }
}
