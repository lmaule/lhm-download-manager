using System.Runtime.InteropServices;
using DownloadManager.App.Helpers;
using DownloadManager.App.Services;
using DownloadManager.App.ViewModels;
using DownloadManager.App.Views;
using DownloadManager.Core.Models;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace DownloadManager.App;

public sealed partial class MainWindow : Window
{
    private const string CategoryTagPrefix = "category:";
    private readonly TrayIcon _tray = new("Download Manager");
    private bool _exiting;
    private bool _toldAboutTray;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
        AppWindow.Closing += OnClosing;

        _tray.OpenRequested += ShowAndActivate;
        _tray.ResumeAllRequested += App.Downloads.ResumeAll;
        _tray.PauseAllRequested += App.Downloads.PauseAll;
        _tray.ExitRequested += () => _ = ExitAsync();
        _tray.IsSpeedLimited = () => App.Downloads.Settings.SpeedLimitEnabled;
        _tray.SpeedLimitToggled += () =>
        {
            App.Downloads.Settings.SpeedLimitEnabled = !App.Downloads.Settings.SpeedLimitEnabled;
            App.Downloads.SaveSettings();
        };
        _tray.ClipboardChanged += ClipboardWatcher.OnClipboardChanged;
        ShellIntegration.RefreshIfEnabled();

        ApplyTheme(App.Downloads.Settings.Theme);
        BuildCategoryItems();
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    public void ApplyTheme(AppTheme theme)
    {
        Root.RequestedTheme = theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    /// <summary>Adds one navigation item per category, under the "Categories" header.</summary>
    public void BuildCategoryItems()
    {
        var start = Nav.MenuItems.IndexOf(CategoriesHeader) + 1;
        while (Nav.MenuItems.Count > start) Nav.MenuItems.RemoveAt(start);

        var names = App.Downloads.Settings.Categories.Select(c => c.Name).Append(Category.Other);
        foreach (var name in names)
        {
            Nav.MenuItems.Add(new NavigationViewItem
            {
                Content = name,
                Tag = CategoryTagPrefix + name,
                Icon = new PathIcon   // a small dot in the category's colour
                {
                    Data = new EllipseGeometry { Center = new Windows.Foundation.Point(5, 5), RadiusX = 5, RadiusY = 5 },
                    Foreground = Format.CategoryBrush(name),
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            });
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage));
            return;
        }

        var tag = (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "all";
        var filter = tag.StartsWith(CategoryTagPrefix)
            ? DownloadFilter.ForCategory(tag[CategoryTagPrefix.Length..])
            : DownloadFilter.FromTag(tag);

        App.DownloadsView.ShowFilter(filter);
        if (ContentFrame.Content is not DownloadsPage) ContentFrame.Navigate(typeof(DownloadsPage));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var data = e.DataView;
        if (!data.Contains(StandardDataFormats.StorageItems) && !data.Contains(StandardDataFormats.Text)
            && !data.Contains(StandardDataFormats.WebLink)) return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to downloads";
    }

    /// <summary>Adds dropped .torrent files and links (from a browser's address bar or a text selection).</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var data = e.DataView;
            var values = new List<string>();
            if (data.Contains(StandardDataFormats.StorageItems))
                values.AddRange((await data.GetStorageItemsAsync()).OfType<StorageFile>().Select(f => f.Path));
            if (data.Contains(StandardDataFormats.WebLink))
                values.Add((await data.GetWebLinkAsync()).OriginalString);
            else if (data.Contains(StandardDataFormats.Text))
                values.AddRange((await data.GetTextAsync()).Split(['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries));

            if (ActivationHandler.AddAll(values) == 0 && values.Count > 0)
                await new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = "Nothing to download",
                    Content = "Drop a web link, a magnet link or a .torrent file.",
                    CloseButtonText = "OK",
                }.ShowAsync();
        }
        catch (Exception ex)
        {
            Core.Diagnostics.Log.Warn("Couldn't read what was dropped", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) =>
        App.DownloadsView.SearchText = sender.Text;

    /// <summary>Shows the window (even if it's hidden in the tray) and brings it to the front.</summary>
    public void ShowAndActivate()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>Really quits: saves progress of running downloads, removes the tray icon, closes.</summary>
    public async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        if (ContentFrame.Content is SettingsPage settings) settings.Save();
        await App.Downloads.DisposeAsync();
        _tray.Dispose();
        Notifier.Shutdown();
        Close();
    }

    /// <summary>The window's X button: hide to the tray (if enabled), otherwise quit.</summary>
    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting) return;
        args.Cancel = true;

        if (App.Downloads.Settings.CloseToTray)
        {
            AppWindow.Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                Notifier.ShowMessage("Still running in the background",
                    "Downloads carry on. Open or exit Download Manager from its icon in the notification area.");
            }
            return;
        }

        await ExitAsync();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
