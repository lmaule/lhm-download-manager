using System.Collections.ObjectModel;
using System.Reflection;
using DownloadManager.App.Helpers;
using DownloadManager.App.Services;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace DownloadManager.App.Views;

/// <summary>Edits <see cref="AppSettings"/>; saves when the user navigates away.</summary>
public sealed partial class SettingsPage : Page
{
    private static AppSettings Settings => App.Downloads.Settings;

    /// <summary>Each category's name when the page opened, to spot renames on save.</summary>
    private readonly Dictionary<Category, string> _originalNames;

    public SettingsPage()
    {
        InitializeComponent();
        _originalNames = Categories.ToDictionary(c => c, c => c.Name);
    }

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
        ClipboardSwitch.IsOn = Settings.WatchClipboard;
        UpdatesSwitch.IsOn = Settings.CheckForUpdates;
        SpeedLimitSwitch.IsOn = Settings.SpeedLimitEnabled;
        SpeedLimitBox.Value = Settings.SpeedLimitMBps;

        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        VersionText.Text = $"Download Manager {version.Split('+')[0]}";
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => Save();

    /// <summary>Copies the page's values into the settings and saves them.</summary>
    public void Save()
    {
        var folder = FolderBox.Text.Trim();
        if (folder != Settings.DownloadFolder)
        {
            if (FolderCheck.Problem(folder) is { } problem) Log.Warn($"Kept the old download folder; \"{folder}\" was rejected: {problem}");
            else Settings.DownloadFolder = folder;
        }
        Settings.UseCategoryFolders = CategoryFoldersSwitch.IsOn;
        Settings.CloseToTray = CloseToTraySwitch.IsOn;
        Settings.NotifyWhenFinished = NotifySwitch.IsOn;
        Settings.WatchClipboard = ClipboardSwitch.IsOn;
        Settings.CheckForUpdates = UpdatesSwitch.IsOn;
        Settings.SpeedLimitEnabled = SpeedLimitSwitch.IsOn;
        if (!double.IsNaN(SpeedLimitBox.Value) && SpeedLimitBox.Value > 0) Settings.SpeedLimitMBps = SpeedLimitBox.Value;
        Settings.MaxConcurrentDownloads = ValueOr(ConcurrentBox, Settings.MaxConcurrentDownloads);
        Settings.ConnectionsPerDownload = ValueOr(ConnectionsBox, Settings.ConnectionsPerDownload);
        SaveCategories();
        Format.ResetCategoryBrushes();
        App.MainWindow.BuildCategoryItems();
    }

    /// <summary>Saves the category list; downloads follow renamed categories and move to Other from deleted ones.</summary>
    private void SaveCategories()
    {
        foreach (var category in Categories) category.Name = category.Name.Trim();
        var kept = Categories
            .Where(c => c.Name.Length > 0 && !c.Name.Equals(Category.Other, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var renamed = kept
            .Where(c => _originalNames.TryGetValue(c, out var before) && before != c.Name)
            .GroupBy(c => _originalNames[c])
            .ToDictionary(g => g.Key, g => g.First().Name);

        App.Downloads.UpdateCategories(kept, renamed);
        foreach (var category in kept) _originalNames[category] = category.Name;   // in case Save runs twice
    }

    private void OnFolderBoxLostFocus(object sender, RoutedEventArgs e) => CheckFolder();

    /// <summary>Shows why the typed folder can't be used, straight away rather than on save.</summary>
    private void CheckFolder()
    {
        var problem = FolderCheck.Problem(FolderBox.Text);
        FolderProblem.Message = problem ?? "";
        FolderProblem.IsOpen = problem is not null;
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

    private string? _updatePage;

    private async void OnCheckForUpdatesClick(object sender, RoutedEventArgs e)
    {
        UpdateProgress.IsActive = true;
        UpdateLink.Visibility = Visibility.Collapsed;
        UpdateResult.Text = "Checking…";
        var update = await Updates.CheckAsync();
        UpdateProgress.IsActive = false;

        if (update is null)
        {
            UpdateResult.Text = $"You have the latest version ({Updates.CurrentVersion}), or GitHub couldn't be reached.";
            return;
        }
        UpdateResult.Text = $"Version {update.Version} is available.";
        _updatePage = update.PageUrl;
        UpdateLink.Visibility = Visibility.Visible;
        App.DownloadsView.AvailableUpdate = update;
    }

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_updatePage is not null) ShellHelpers.Open(_updatePage);
    }

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e) => ShellHelpers.OpenFolder(App.DataFolder);

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var picked = await new FolderPicker(App.MainWindow.AppWindow.Id).PickSingleFolderAsync();
        if (picked is null) return;
        FolderBox.Text = picked.Path;
        CheckFolder();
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
