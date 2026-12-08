using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using DownloadManager.Core.Tests.Support;

namespace DownloadManager.Core.Tests;

public class SettingsAndHistoryTests
{
    [Fact]
    public void Extensions_are_parsed_and_normalised()
    {
        var category = new Category { ExtensionsText = ".MP4, mkv;avi  mkv" };
        Assert.Equal(new[] { "mp4", "mkv", "avi" }, category.Extensions);
        Assert.Equal("mp4, mkv, avi", category.ExtensionsText);
    }

    [Theory]
    [InlineData("film.MKV", "Video")]
    [InlineData("setup.exe", "Software")]
    [InlineData("archive.tar.gz", "Compressed")]
    [InlineData("README", "Other")]
    public void Files_go_into_the_matching_category(string fileName, string expected) =>
        Assert.Equal(expected, new AppSettings().CategoryFor(fileName));

    [Fact]
    public void Category_folders_can_be_turned_off()
    {
        var settings = new AppSettings { DownloadFolder = "D:\\dl", UseCategoryFolders = false };
        var item = new DownloadItem { FileName = "song.mp3" };
        settings.PlaceInCategory(item);

        Assert.Equal("Music", item.Category);
        Assert.Equal("D:\\dl", item.Folder);
    }

    [Fact]
    public void A_category_chosen_by_the_user_is_kept()
    {
        var item = new DownloadItem { FileName = "song.mp3", AutoCategory = false, Category = "Documents" };
        new AppSettings().PlaceInCategory(item);
        Assert.Equal("Documents", item.Category);
    }

    [Fact]
    public async Task Settings_and_history_survive_a_restart_and_history_can_be_cleared()
    {
        using var server = new TestServer { Files = { ["a.pdf"] = TestServer.RandomBytes(5000) } };
        await using var app = new TestApp();
        app.Service.Settings.ConnectionsPerDownload = 4;
        app.Service.Settings.Theme = AppTheme.Dark;
        app.Service.SaveSettings();

        var done = app.Service.AddLink(server.Url("a.pdf"));
        var failed = app.Service.AddLink(server.Url("missing.pdf"));
        await TestApp.WaitUntilDoneAsync(done);
        await TestApp.WaitUntilDoneAsync(failed);

        await app.RestartAsync();
        Assert.Equal(4, app.Service.Settings.ConnectionsPerDownload);
        Assert.Equal(AppTheme.Dark, app.Service.Settings.Theme);
        Assert.Equal(2, app.Service.Items.Count);
        Assert.Contains(app.Service.Items, i => i.Status == DownloadStatus.Completed && i.CompletedAt is not null);

        app.Service.ClearHistory();
        Assert.Empty(app.Service.Items);
        Assert.True(File.Exists(done.FilePath), "clearing history must not delete downloaded files");
    }

    [Fact]
    public async Task Removing_with_delete_removes_the_file()
    {
        using var server = new TestServer { Files = { ["b.zip"] = TestServer.RandomBytes(5000) } };
        await using var app = new TestApp();
        var item = app.Service.AddLink(server.Url("b.zip"));
        await TestApp.WaitUntilDoneAsync(item);

        await app.Service.RemoveAsync(item, deleteFiles: true);

        Assert.Empty(app.Service.Items);
        Assert.False(File.Exists(item.FilePath));
    }

    [Fact]
    public async Task Only_the_allowed_number_of_downloads_run_at_once()
    {
        using var server = new TestServer { ChunkDelayMs = 50 };
        for (var i = 0; i < 5; i++) server.Files[$"f{i}.bin"] = TestServer.RandomBytes(2 * 1024 * 1024);
        await using var app = new TestApp();
        app.Service.Settings.MaxConcurrentDownloads = 2;

        var items = Enumerable.Range(0, 5).Select(i => app.Service.AddLink(server.Url($"f{i}.bin"))).ToList();
        await Task.Delay(500);

        Assert.Equal(2, items.Count(i => i.Status == DownloadStatus.Downloading));
        Assert.Equal(3, items.Count(i => i.Status == DownloadStatus.Queued));
        app.Service.PauseAll();
    }

    [Fact]
    public async Task Renaming_or_deleting_a_category_keeps_its_downloads_visible()
    {
        using var server = new TestServer
        {
            Files = { ["film.mp4"] = TestServer.RandomBytes(2000), ["song.mp3"] = TestServer.RandomBytes(2000) },
        };
        await using var app = new TestApp();
        var film = app.Service.AddLink(server.Url("film.mp4"));
        var song = app.Service.AddLink(server.Url("song.mp3"));
        await TestApp.WaitUntilDoneAsync(film);
        await TestApp.WaitUntilDoneAsync(song);
        var filmPath = film.FilePath;

        // Rename "Video" to "Films" and delete "Music".
        var categories = app.Service.Settings.Categories.Where(c => c.Name != "Music").ToList();
        categories.Single(c => c.Name == "Video").Name = "Films";
        app.Service.UpdateCategories(categories, new Dictionary<string, string> { ["Video"] = "Films" });

        Assert.Equal("Films", film.Category);
        Assert.Equal("Other", song.Category);
        Assert.Equal(filmPath, film.FilePath);                       // files aren't moved

        await app.RestartAsync();
        Assert.Contains(app.Service.Items, i => i.Category == "Films");
        Assert.Contains(app.Service.Settings.Categories, c => c.Name == "Films");
    }

    [Fact]
    public void A_writable_folder_passes_the_folder_check()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dm-folder-check", Guid.NewGuid().ToString("N"));
        Assert.Null(FolderCheck.Problem(folder));                      // created if missing
        Assert.True(Directory.Exists(folder));
        Assert.Empty(Directory.GetFiles(folder));                     // the test file is cleaned up
        Directory.Delete(folder);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Downloads")]
    [InlineData("relative\\folder")]
    public void Empty_or_relative_folders_are_rejected(string folder) =>
        Assert.NotNull(FolderCheck.Problem(folder));

    [Fact]
    public void A_folder_that_is_really_a_file_is_rejected()
    {
        var file = Path.GetTempFileName();
        try { Assert.NotNull(FolderCheck.Problem(file)); }
        finally { File.Delete(file); }
    }
}
