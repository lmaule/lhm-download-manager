using System.Security.Cryptography;
using DownloadManager.Core.Engines;
using DownloadManager.Core.Models;
using DownloadManager.Core.Tests.Support;

namespace DownloadManager.Core.Tests;

public class HttpDownloadTests
{
    private static readonly byte[] File20Mb = TestServer.RandomBytes(20 * 1024 * 1024);

    [Fact]
    public async Task Multipart_download_produces_an_identical_file()
    {
        using var server = new TestServer { Files = { ["big.iso"] = File20Mb } };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("big.iso"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(8, item.Segments.Count);
        Assert.True(item.SupportsRanges);
        AssertSameContent(File20Mb, item.FilePath);
        Assert.False(File.Exists(item.FilePath + ".part"));
    }

    [Fact]
    public async Task Pause_restart_and_resume_produces_an_identical_file()
    {
        using var server = new TestServer { Files = { ["big.iso"] = File20Mb }, ChunkDelayMs = 50 };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("big.iso"));
        await TestApp.WaitUntilAsync(() => item.DownloadedBytes > 2 * 1024 * 1024);
        app.Service.Pause(item);
        await TestApp.WaitUntilAsync(() => item.Status == DownloadStatus.Paused);

        await app.RestartAsync();                                   // like quitting the app
        var reloaded = Assert.Single(app.Service.Items);
        var saved = reloaded.Segments.Sum(s => s.Downloaded);
        Assert.True(saved > 0, "progress should survive a restart");
        Assert.Equal(DownloadStatus.Paused, reloaded.Status);

        server.ChunkDelayMs = 0;
        var requestsBefore = server.RequestCount;
        app.Service.Resume(reloaded);
        await TestApp.WaitUntilDoneAsync(reloaded);

        Assert.Equal(DownloadStatus.Completed, reloaded.Status);
        Assert.True(server.RequestCount - requestsBefore <= 8, "resume should continue each part, not probe again");
        AssertSameContent(File20Mb, reloaded.FilePath);
    }

    [Fact]
    public async Task A_server_without_range_support_downloads_over_one_connection()
    {
        using var server = new TestServer { Files = { ["plain.zip"] = File20Mb }, SupportsRanges = false };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("plain.zip"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.False(item.SupportsRanges);
        Assert.Single(item.Segments);
        AssertSameContent(File20Mb, item.FilePath);
    }

    [Fact]
    public async Task A_flaky_server_that_drops_connections_still_gives_an_identical_file()
    {
        using var server = new TestServer { Files = { ["flaky.bin"] = File20Mb }, DropChance = 0.01 };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("flaky.bin"));
        await TestApp.WaitUntilDoneAsync(item, seconds: 120);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        AssertSameContent(File20Mb, item.FilePath);
    }

    [Fact]
    public async Task The_server_file_name_picks_the_name_and_category()
    {
        using var server = new TestServer { Files = { ["download"] = TestServer.RandomBytes(4096) }, DispositionFileName = "holiday.mp4" };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("download?id=42"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal("holiday.mp4", item.FileName);
        Assert.Equal("Video", item.Category);
        Assert.Equal(Path.Combine(app.DownloadFolder, "Video", "holiday.mp4"), item.FilePath);
        Assert.True(File.Exists(item.FilePath));
    }

    [Fact]
    public async Task A_download_can_be_saved_to_a_folder_the_user_chose()
    {
        using var server = new TestServer { Files = { ["download"] = TestServer.RandomBytes(4096) }, DispositionFileName = "holiday.mp4" };
        await using var app = new TestApp();
        var chosen = Path.Combine(app.DataFolder, "My Films");

        var item = app.Service.AddLink(server.Url("download"), saveFolder: chosen);
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal("Video", item.Category);                                 // still categorised…
        Assert.Equal(Path.Combine(chosen, "holiday.mp4"), item.FilePath);     // …but saved where asked
        Assert.True(File.Exists(item.FilePath));

        await app.RestartAsync();                                            // the choice is remembered
        Assert.Equal(chosen, Assert.Single(app.Service.Items).Folder);
    }

    [Fact]
    public async Task A_name_clash_gets_a_numbered_file_name()
    {
        using var server = new TestServer { Files = { ["notes.txt"] = TestServer.RandomBytes(1000) } };
        await using var app = new TestApp();

        var first = app.Service.AddLink(server.Url("notes.txt"));
        await TestApp.WaitUntilDoneAsync(first);
        var second = app.Service.AddLink(server.Url("notes.txt"));
        await TestApp.WaitUntilDoneAsync(second);

        Assert.Equal("notes.txt", first.FileName);
        Assert.Equal("notes (2).txt", second.FileName);
    }

    [Fact]
    public async Task A_missing_file_fails_with_the_server_error()
    {
        using var server = new TestServer();
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("gone.zip"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.Contains("404", item.Error);
    }

    [Fact]
    public async Task An_unreachable_server_is_retried_then_fails()
    {
        await using var app = new TestApp();

        var item = app.Service.AddLink($"http://127.0.0.1:{TestServer.FreePort()}/file.zip");
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.NotNull(item.Error);
    }

    [Fact]
    public async Task Not_enough_disk_space_fails_before_downloading_with_a_clear_message()
    {
        using var server = new TestServer { Files = { ["big.iso"] = File20Mb } };
        await using var app = new TestApp();
        DiskSpace.FreeBytes = _ => 5 * 1024 * 1024;                   // pretend only 5 MB is free

        var item = app.Service.AddLink(server.Url("big.iso"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.StartsWith("Not enough disk space", item.Error);
        Assert.False(File.Exists(item.FilePath + ".part"));
    }

    [Fact]
    public async Task Changing_to_a_fresh_link_for_the_same_file_resumes_it()
    {
        using var server = new TestServer { Files = { ["old-link"] = File20Mb }, ChunkDelayMs = 50 };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("old-link"));
        await TestApp.WaitUntilAsync(() => item.DownloadedBytes > 2 * 1024 * 1024);
        server.Files.TryRemove("old-link", out _);                           // the link expires…
        server.Files["new-link"] = File20Mb;                         // …and the site gives a new one
        server.ChunkDelayMs = 0;

        await app.Service.ChangeLinkAsync(item, server.Url("new-link"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(server.Url("new-link"), item.Source);
        AssertSameContent(File20Mb, item.FilePath);
    }

    [Fact]
    public async Task Changing_to_a_link_for_a_different_file_fails_instead_of_mixing_them()
    {
        using var server = new TestServer { Files = { ["a.iso"] = File20Mb }, ChunkDelayMs = 50 };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("a.iso"));
        await TestApp.WaitUntilAsync(() => item.DownloadedBytes > 1024 * 1024);
        server.Files["b.iso"] = TestServer.RandomBytes(3 * 1024 * 1024);

        await app.Service.ChangeLinkAsync(item, server.Url("b.iso"));
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.Contains("isn't the same file", item.Error);
    }

    [Theory]
    [InlineData("ftp://example.com/file.zip")]
    [InlineData("not a link")]
    [InlineData("magnet:?xt=nonsense")]
    public async Task Invalid_links_are_rejected(string link)
    {
        await using var app = new TestApp();
        Assert.ThrowsAny<Exception>(() => app.Service.AddLink(link));
        Assert.Empty(app.Service.Items);
    }

    [Theory]
    [InlineData(100L, 8, 1)]                        // tiny file: one part
    [InlineData(3L * 1024 * 1024, 8, 3)]            // never smaller than 1 MB per part
    [InlineData(100L * 1024 * 1024, 8, 8)]
    [InlineData(-1L, 8, 1)]                         // unknown size: one stream
    public void Files_are_split_into_sensible_parts(long size, int connections, int expectedParts)
    {
        var parts = HttpDownloadEngine.PlanSegments(size, connections);

        Assert.Equal(expectedParts, parts.Count);
        if (size > 0)
        {
            Assert.Equal(0, parts[0].Start);
            Assert.Equal(size - 1, parts[^1].End);
            for (var i = 1; i < parts.Count; i++) Assert.Equal(parts[i - 1].End + 1, parts[i].Start);   // no gaps or overlaps
        }
    }

    private static void AssertSameContent(byte[] expected, string path) =>
        Assert.Equal(Convert.ToHexString(SHA256.HashData(expected)), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
}
