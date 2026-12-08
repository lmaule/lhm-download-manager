using DownloadManager.App.Services;
using DownloadManager.App.ViewModels;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DownloadManager.App;

public partial class App : Application
{
    public static readonly string DataFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DownloadManager");

    /// <summary>The download queue, shared by every page.</summary>
    public static DownloadService Downloads { get; private set; } = null!;

    /// <summary>The list the downloads page shows (one instance, so filters survive navigation).</summary>
    public static DownloadsViewModel DownloadsView { get; private set; } = null!;

    public static MainWindow MainWindow { get; private set; } = null!;

    public App()
    {
        InitializeComponent();

        // Log anything unexpected, so bug reports come with a log.txt worth reading.
        UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;                     // keep running; the error is in the log
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Lets the download engines raise change notifications from background threads.
        ObservableModel.UiContext = SynchronizationContext.Current;

        Downloads = new DownloadService(DataFolder);
        DownloadsView = new DownloadsViewModel(Downloads);
        Notifier.Initialize();
        Downloads.DownloadFinished += (_, item) => Notifier.DownloadFinished(item);

        MainWindow = new MainWindow();
        MainWindow.Activate();

        // Later launches (magnet links, .torrent files, notification clicks) arrive here.
        var current = AppInstance.GetCurrent();
        current.Activated += (_, activation) =>
            MainWindow.DispatcherQueue.TryEnqueue(() => ActivationHandler.Handle(activation, bringToFront: true));
        ActivationHandler.Handle(current.GetActivatedEventArgs(), bringToFront: false);

        Downloads.Start();
    }
}
