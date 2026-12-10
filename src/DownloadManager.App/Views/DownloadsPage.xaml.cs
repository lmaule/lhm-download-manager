using DownloadManager.App.Helpers;
using DownloadManager.App.ViewModels;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace DownloadManager.App.Views;

public sealed partial class DownloadsPage : Page
{
    public DownloadsPage() => InitializeComponent();

    public DownloadsViewModel ViewModel => App.DownloadsView;

    public string DownloadFolder => App.Downloads.Settings.DownloadFolder;

    protected override void OnNavigatedTo(NavigationEventArgs e) => Bindings.Update();   // settings may have changed

    private async void OnAddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new AddDownloadDialog { XamlRoot = XamlRoot };
        await dialog.ShowAsync();

        // Torrents with several files: let the user pick which ones before adding.
        foreach (var torrent in dialog.TorrentsToChoose)
        {
            try
            {
                var files = DownloadService.ReadTorrentFiles(torrent.Path);
                var choose = new TorrentFilesDialog(Path.GetFileNameWithoutExtension(torrent.Path), files, []) { XamlRoot = XamlRoot };
                if (await choose.ShowAsync() == ContentDialogResult.Primary)
                    App.Downloads.AddTorrentFile(torrent.Path, torrent.Category, torrent.SaveFolder, choose.SkippedFiles);
            }
            catch (Exception ex)
            {
                Log.Warn($"Couldn't add {torrent.Path}", ex);
                await ShowMessageAsync("Couldn't add the torrent", ex.Message);
            }
        }
    }

    /// <summary>Gives one download its own speed cap (on top of the overall limit, if that's on).</summary>
    private async void OnSpeedLimitClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var box = new NumberBox
        {
            Header = "Maximum speed (MB/s). Use 0 for no limit.",
            Minimum = 0,
            Maximum = 10000,
            SmallChange = 0.5,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Value = item.SpeedLimit / (1024.0 * 1024),
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Speed limit for {item.FileName}",
            Content = box,
            PrimaryButtonText = "Set",
            SecondaryButtonText = "No limit",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary) App.Downloads.SetSpeedLimit(item, 0);
        else if (result == ContentDialogResult.Primary && !double.IsNaN(box.Value))
            App.Downloads.SetSpeedLimit(item, (long)(box.Value * 1024 * 1024));
    }

    /// <summary>Changes which files of a torrent are downloaded, even while it's running.</summary>
    private async void OnChooseFilesClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        if (item.Kind != DownloadKind.Torrent || item.Status == DownloadStatus.Completed)
        {
            await ShowMessageAsync("No files to choose", "This works for torrents that haven't finished yet.");
            return;
        }
        if (DownloadService.GetTorrentFiles(item) is not { } files)
        {
            await ShowMessageAsync("Not yet", "The torrent's file list is still being fetched from other peers. Try again in a moment.");
            return;
        }

        var dialog = new TorrentFilesDialog(item.FileName, files, item.SkippedFiles) { XamlRoot = XamlRoot, PrimaryButtonText = "Save" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try { await App.Downloads.ChooseTorrentFilesAsync(item, dialog.SkippedFiles); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await ShowMessageAsync("Couldn't change the files", ex.Message);
        }
    }

    private void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        if (item.Status == DownloadStatus.Completed) ShellHelpers.ShowInFolder(item);
        else ViewModel.TogglePause(item);
    }

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { Status: not DownloadStatus.Completed } item) ViewModel.TogglePause(item);
    }

    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (List.SelectedItem is DownloadItem { Status: DownloadStatus.Completed } item) ShellHelpers.Open(item.FilePath);
    }

    private void OnOpenFileClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { Status: DownloadStatus.Completed } item) ShellHelpers.Open(item.FilePath);
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) ShellHelpers.ShowInFolder(item);
    }

    private void OnCopyLinkClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var package = new DataPackage();
        package.SetText(item.Source);
        Clipboard.SetContent(package);
    }

    /// <summary>For expired links: point the download at a fresh link and carry on from where it stopped.</summary>
    private async void OnChangeLinkClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        if (item.Kind != DownloadKind.Http || item.Status == DownloadStatus.Completed)
        {
            await ShowMessageAsync("Can't change this link", "Only unfinished web downloads can be pointed at a new link.");
            return;
        }

        var box = new TextBox { Text = item.Source, PlaceholderText = "https://…", TextWrapping = TextWrapping.Wrap };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Change link",
            Content = new StackPanel
            {
                Spacing = 8,
                Width = 460,
                Children =
                {
                    new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Paste a fresh link for \"{item.FileName}\". The download continues from where it stopped, as long as it's the same file." },
                    box,
                },
            },
            PrimaryButtonText = "Continue download",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try { await App.Downloads.ChangeLinkAsync(item, box.Text); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await ShowMessageAsync("Couldn't change the link", ex.Message);
        }
    }

    private async Task ShowMessageAsync(string title, string message) =>
        await new ContentDialog { XamlRoot = XamlRoot, Title = title, Content = message, CloseButtonText = "OK" }.ShowAsync();

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) await ViewModel.RemoveAsync(item, deleteFiles: false);
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete file?",
            Content = $"\"{item.FileName}\" will be removed from the list and deleted from disk. This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.RemoveAsync(item, deleteFiles: true);
    }

    private static DownloadItem? ItemOf(object sender) =>
        (sender as FrameworkElement)?.Tag as DownloadItem ?? (sender as FrameworkElement)?.DataContext as DownloadItem;
}
