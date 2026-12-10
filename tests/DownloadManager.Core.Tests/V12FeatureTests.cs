using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DownloadManager.Core.Engines;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using DownloadManager.Core.Tests.Support;

namespace DownloadManager.Core.Tests;

/// <summary>Speed limits, update checks and the clipboard link detector.</summary>
public class V12FeatureTests
{
    // --- Speed limits ----------------------------------------------------------------

    [Fact]
    public async Task The_rate_limiter_holds_data_to_its_limit()
    {
        var limiter = new RateLimiter(() => 1024 * 1024);              // 1 MB/s
        var clock = Stopwatch.StartNew();
        for (var sent = 0; sent < 2 * 1024 * 1024; sent += 16 * 1024)
            await limiter.WaitAsync(16 * 1024, CancellationToken.None);

        Assert.InRange(clock.Elapsed.TotalSeconds, 1.5, 3.0);          // 2 MB at 1 MB/s, minus the small starting allowance
    }

    [Fact]
    public async Task No_limit_means_no_waiting()
    {
        var limiter = new RateLimiter(() => 0);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++) await limiter.WaitAsync(1024 * 1024, CancellationToken.None);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_download_respects_its_own_speed_limit()
    {
        var file = TestServer.RandomBytes(3 * 1024 * 1024);
        using var server = new TestServer { Files = { ["slow.iso"] = file } };
        await using var app = new TestApp();

        var item = app.Service.AddLink(server.Url("slow.iso"));
        app.Service.SetSpeedLimit(item, 1024 * 1024);                  // 1 MB/s → about 3 seconds
        var clock = Stopwatch.StartNew();
        await TestApp.WaitUntilDoneAsync(item);

        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.InRange(clock.Elapsed.TotalSeconds, 2.0, 10.0);
        Assert.Equal(SHA256.HashData(file), SHA256.HashData(await File.ReadAllBytesAsync(item.FilePath)));

        await app.RestartAsync();
        Assert.Equal(1024 * 1024, Assert.Single(app.Service.Items).SpeedLimit);   // remembered
    }

    [Fact]
    public async Task The_overall_speed_limit_covers_all_downloads_together()
    {
        using var server = new TestServer
        {
            Files = { ["a.iso"] = TestServer.RandomBytes(2 * 1024 * 1024), ["b.iso"] = TestServer.RandomBytes(2 * 1024 * 1024) },
        };
        await using var app = new TestApp();
        app.Service.Settings.SpeedLimitEnabled = true;
        app.Service.Settings.SpeedLimitMBps = 1;                       // 4 MB in total at 1 MB/s → about 4 seconds
        app.Service.SaveSettings();

        var clock = Stopwatch.StartNew();
        var a = app.Service.AddLink(server.Url("a.iso"));
        var b = app.Service.AddLink(server.Url("b.iso"));
        await TestApp.WaitUntilDoneAsync(a);
        await TestApp.WaitUntilDoneAsync(b);

        Assert.Equal(DownloadStatus.Completed, b.Status);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(2.5), $"took only {clock.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public void The_speed_limit_is_off_unless_enabled()
    {
        var settings = new AppSettings { SpeedLimitMBps = 2 };
        Assert.Equal(0, settings.SpeedLimitBytesPerSecond);
        settings.SpeedLimitEnabled = true;
        Assert.Equal(2 * 1024 * 1024, settings.SpeedLimitBytesPerSecond);
    }

    // --- Update check ----------------------------------------------------------------

    [Theory]
    [InlineData("v1.3.0", "1.2.0", true)]
    [InlineData("v1.2.1", "1.2.0.0", true)]
    [InlineData("v1.2.0", "1.2.0.0", false)]                          // same version, written differently
    [InlineData("v1.1.0", "1.2.0", false)]                            // older
    [InlineData("not-a-version", "1.2.0", false)]
    public async Task The_update_check_reports_only_newer_releases(string tag, string current, bool expectUpdate)
    {
        using var server = new TestServer();
        server.Files["latest"] = Json($$"""{"tag_name":"{{tag}}","html_url":"https://example.com/r","draft":false,"prerelease":false}""");
        var checker = new UpdateChecker(new HttpClient(), server.Url("latest"));

        var update = await checker.CheckAsync(Version.Parse(current));

        Assert.Equal(expectUpdate, update is not null);
        if (update is not null)
        {
            Assert.Equal(tag, update.Tag);
            Assert.Equal("https://example.com/r", update.PageUrl);
        }
    }

    [Fact]
    public async Task Pre_releases_and_unreachable_servers_are_not_offered()
    {
        using var server = new TestServer();
        server.Files["latest"] = Json("""{"tag_name":"v9.0.0","prerelease":true}""");
        Assert.Null(await new UpdateChecker(new HttpClient(), server.Url("latest")).CheckAsync(new Version(1, 0, 0)));
        Assert.Null(await new UpdateChecker(new HttpClient(), server.Url("missing")).CheckAsync(new Version(1, 0, 0)));
        Assert.Null(await new UpdateChecker(new HttpClient(), $"http://127.0.0.1:{TestServer.FreePort()}/x").CheckAsync(new Version(1, 0, 0)));
    }

    // --- Clipboard links -------------------------------------------------------------

    [Theory]
    [InlineData("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=thing", true)]
    [InlineData("https://releases.ubuntu.com/24.04/ubuntu-24.04.3-desktop-amd64.iso", true)]
    [InlineData("  https://example.com/files/report.PDF  ", true)]
    [InlineData("https://example.com/show.torrent", true)]
    [InlineData("https://example.com/", false)]                       // a web page, not a file
    [InlineData("https://example.com/article.html", false)]
    [InlineData("https://example.com/search?q=file.zip", false)]      // the extension is in the query, not the file
    [InlineData("magnet:?dn=no-hash", false)]
    [InlineData("see https://example.com/a.zip for details", false)]  // a sentence, not a link
    [InlineData("ftp://example.com/a.zip", false)]
    [InlineData("", false)]
    public void Only_download_links_are_picked_up_from_the_clipboard(string text, bool expected) =>
        Assert.Equal(expected, LinkDetector.FindDownloadLink(text, new AppSettings()) is not null);

    private static byte[] Json(string json) => Encoding.UTF8.GetBytes(json);
}
