using DownloadManager.App.Helpers;
using DownloadManager.App.ViewModels;
using DownloadManager.Core.Models;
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

    private async void OnAddClick(object sender, RoutedEventArgs e) =>
        await new AddDownloadDialog { XamlRoot = XamlRoot }.ShowAsync();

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
