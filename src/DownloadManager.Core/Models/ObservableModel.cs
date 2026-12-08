using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DownloadManager.Core.Models;

/// <summary>
/// Base class for models the UI binds to.
/// Download engines update models from background threads, so change notifications
/// are posted to <see cref="UiContext"/> (set once by the app at start-up).
/// </summary>
public abstract class ObservableModel : INotifyPropertyChanged
{
    public static SynchronizationContext? UiContext { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        var context = UiContext;
        if (context is null || context == SynchronizationContext.Current)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        else
            context.Post(_ => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)), null);
    }
}
