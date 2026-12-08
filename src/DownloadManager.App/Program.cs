using System.Runtime.InteropServices;
using DownloadManager.Core.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace DownloadManager.App;

/// <summary>
/// Entry point. Keeps the app single-instance: if it's already running, a second launch
/// (for example from clicking a magnet link in a browser) hands its link to the running
/// copy and exits, instead of opening a second window.
/// </summary>
public static class Program
{
    private const string InstanceKey = "DownloadManager.Main";

    [STAThread]
    private static void Main()
    {
        try
        {
            Run();
        }
        catch (Exception ex)
        {
            // Without this, a start-up failure just looks like "nothing happens".
            Log.Error("The app failed to start", ex);
            MessageBox(IntPtr.Zero,
                $"Download Manager couldn't start.\n\n{ex.Message}\n\nDetails are in {Log.FilePath ?? App.DataFolder}",
                "Download Manager", 0x10 /* MB_ICONERROR */);
        }
    }

    private static void Run()
    {
        Log.Initialize(App.DataFolder);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal exception", e.ExceptionObject as Exception);
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var mainInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (!mainInstance.IsCurrent)
        {
            // Let the running copy bring its window to the front, then pass the activation over.
            AllowSetForegroundWindow(mainInstance.ProcessId);
            Task.Run(async () => await mainInstance.RedirectActivationToAsync(activation)).Wait();
            return;
        }

        Application.Start(callbackParams =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            try
            {
                _ = new App();
            }
            catch (Exception ex)
            {
                Log.Error("The app failed to start", ex);
                MessageBox(IntPtr.Zero, $"Download Manager couldn't start.\n\n{ex.Message}\n\nDetails are in {Log.FilePath}",
                    "Download Manager", 0x10);
                Environment.Exit(1);
            }
        });
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}
