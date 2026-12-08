using System.Runtime.InteropServices;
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
            _ = new App();
        });
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
