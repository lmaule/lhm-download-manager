using System.Collections.ObjectModel;
using System.Reflection;
using DownloadManager.App.Helpers;
using DownloadManager.App.Services;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace DownloadManager.App.Views;

/// <summary>Edits <see cref="AppSettings"/>; saves when the user navigates away.</summary>
public sealed partial class SettingsPage : Page
{
    private static AppSettings Settings => App.Downloads.Settings;

    public SettingsPage() => InitializeComponent();

    public ObservableCollection<Category> Categories { get; } = new(Settings.Categories);

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ThemeChoice.SelectedIndex = (int)Settings.Theme;        // System, Light, Dark: same order as the enum
        FolderBox.Text = Settings.DownloadFolder;
        CategoryFoldersSwitch.IsOn = Settings.UseCategoryFolders;
        ConcurrentBox.Value = Settings.MaxConcurrentDownloads;
        ConnectionsBox.Value = Settings.ConnectionsPerDownload;
        CloseToTraySwitch.IsOn = Settings.CloseToTray;
        NotifySwitch.IsOn = Settings.NotifyWhenFinished;
        TorrentLinksSwitch.IsOn = Settings.OpenTorrentLinks;

        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        VersionText.Text = $"Download Manager {version.Split('+')[0]}";
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => Save();

    /// <summary>Copies the page's values into the settings and saves them.</summary>
    public void Save()
    {
        if (!string.IsNullOrWhiteSpace(FolderBox.Text)) Settings.DownloadFolder = FolderBox.Text.Trim();
        Settings.UseCategoryFolders = CategoryFoldersSwitch.IsOn;
        Settings.CloseToTray = CloseToTraySwitch.IsOn;
        Settings.NotifyWhenFinished = NotifySwitch.IsOn;
        Settings.MaxConcurrentDownloads = ValueOr(ConcurrentBox, Settings.MaxConcurrentDownloads);
        Settings.ConnectionsPerDownload = ValueOr(ConnectionsBox, Settings.ConnectionsPerDownload);
        Settings.Categories = Categories.Where(c => !string.IsNullOrWhiteSpace(c.Name) && c.Name != Category.Other).ToList();

        App.Downloads.SaveSettings();
        Format.ResetCategoryBrushes();
        App.MainWindow.BuildCategoryItems();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeChoice.SelectedIndex < 0) return;
        Settings.Theme = (AppTheme)ThemeChoice.SelectedIndex;
        App.MainWindow.ApplyTheme(Settings.Theme);              // switch straight away
    }

    private void OnTorrentLinksToggled(object sender, RoutedEventArgs e)
    {
        if (TorrentLinksSwitch.IsOn == Settings.OpenTorrentLinks) return;   // just loading the page
        try
        {
            if (TorrentLinksSwitch.IsOn) ShellIntegration.Register();
            else ShellIntegration.Unregister();
            Settings.OpenTorrentLinks = TorrentLinksSwitch.IsOn;
        }
        catch (Exception ex)
        {
            Log.Error("Changing magnet/.torrent registration failed", ex);
            TorrentLinksSwitch.IsOn = Settings.OpenTorrentLinks;
        }
    }

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e) => ShellHelpers.OpenFolder(App.DataFolder);

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var picked = await new FolderPicker(App.MainWindow.AppWindow.Id).PickSingleFolderAsync();
        if (picked is not null) FolderBox.Text = picked.Path;
    }

    private void OnAddCategoryClick(object sender, RoutedEventArgs e) =>
        Categories.Add(new Category { Name = "New category", Color = "#6E6E6E" });

    private void OnRemoveCategoryClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Category category) Categories.Remove(category);
    }

    private static int ValueOr(NumberBox box, int fallback) =>
        double.IsNaN(box.Value) ? fallback : (int)Math.Round(box.Value);
}
