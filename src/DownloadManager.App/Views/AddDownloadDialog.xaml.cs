using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;

namespace DownloadManager.App.Views;

/// <summary>Add one or more links, magnet links or .torrent files.</summary>
public sealed partial class AddDownloadDialog : ContentDialog
{
    private const string AutoCategory = "Automatic (by file type)";
    private readonly List<string> _torrentFiles = [];

    /// <summary>A .torrent with several files, added once the user has chosen which files they want.</summary>
    internal sealed record PendingTorrent(string Path, string? Category, string? SaveFolder);

    /// <summary>Multi-file torrents to show the file picker for after this dialog closes (only one dialog can be open at a time).</summary>
    internal List<PendingTorrent> TorrentsToChoose { get; } = [];

    public AddDownloadDialog()
    {
        InitializeComponent();

        CategoryBox.Items.Add(AutoCategory);
        foreach (var category in App.Downloads.Settings.Categories) CategoryBox.Items.Add(category.Name);
        CategoryBox.Items.Add(Category.Other);
        CategoryBox.SelectedIndex = 0;

        var settings = App.Downloads.Settings;
        SaveFolderBox.PlaceholderText = settings.UseCategoryFolders
            ? $"Automatic: {Path.Combine(settings.DownloadFolder, "<category>")}"
            : $"Automatic: {settings.DownloadFolder}";

        Opened += async (_, _) => await PasteLinkFromClipboardAsync();
    }

    private async void OnChooseTorrentClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(App.MainWindow.AppWindow.Id);
        picker.FileTypeFilter.Add(".torrent");
        var files = await picker.PickMultipleFilesAsync();

        _torrentFiles.AddRange(files.Select(f => f.Path));
        TorrentsText.Text = string.Join(", ", _torrentFiles.Select(Path.GetFileName));
    }

    private async void OnChooseFolderClick(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var picked = await new FolderPicker(App.MainWindow.AppWindow.Id).PickSingleFolderAsync();
        if (picked is not null) SaveFolderBox.Text = picked.Path;
    }

    private void OnDownloadClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var category = CategoryBox.SelectedItem as string is { } chosen && chosen != AutoCategory ? chosen : null;

        // Check a chosen folder before adding anything, so nothing is added to the wrong place.
        var saveFolder = SaveFolderBox.Text.Trim() is { Length: > 0 } typed ? typed : null;
        if (saveFolder is not null && FolderCheck.Problem(saveFolder) is { } folderProblem)
        {
            args.Cancel = true;
            ErrorBar.Message = folderProblem;
            ErrorBar.IsOpen = true;
            return;
        }

        var links = LinksBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var problems = new List<string>();
        var badLinks = new List<string>();

        if (links.Length == 0 && _torrentFiles.Count == 0)
            problems.Add("Paste a link or choose a .torrent file.");

        foreach (var link in links)
        {
            try { App.Downloads.AddLink(link, category, saveFolder); }
            catch (Exception ex) when (ex is ArgumentException or FormatException) { badLinks.Add(link); }
        }
        foreach (var file in _torrentFiles)
        {
            try
            {
                if (DownloadService.ReadTorrentFiles(file).Count > 1) TorrentsToChoose.Add(new PendingTorrent(file, category, saveFolder));
                else App.Downloads.AddTorrentFile(file, category, saveFolder);
            }
            catch (Exception ex) { problems.Add($"Couldn't read {Path.GetFileName(file)}: {ex.Message}"); }
        }

        if (badLinks.Count > 0) problems.Add("These aren't valid web or magnet links. Fix or remove them.");
        if (problems.Count == 0) return;

        // Keep the dialog open, showing only what still needs fixing (the rest has been added).
        args.Cancel = true;
        LinksBox.Text = string.Join(Environment.NewLine, badLinks);
        _torrentFiles.Clear();
        TorrentsText.Text = "";
        ErrorBar.Message = string.Join("\n", problems);
        ErrorBar.IsOpen = true;
    }

    private async Task PasteLinkFromClipboardAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text)) return;
            var text = (await content.GetTextAsync()).Trim();
            if (text.StartsWith("http://") || text.StartsWith("https://") || text.StartsWith("magnet:"))
            {
                LinksBox.Text = text;
                LinksBox.SelectAll();
            }
        }
        catch (Exception)
        {
            // The clipboard can be locked by another app; just leave the box empty.
        }
    }
}
