using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DownloadManager.App.Helpers;
using DownloadManager.Core.Models;
using DownloadManager.Core.Services;
using Microsoft.UI.Dispatching;

namespace DownloadManager.App.ViewModels;

/// <summary>
/// The filtered, searchable list behind the downloads page, plus its commands.
/// Updates <see cref="Visible"/> in place (rather than rebuilding it) so scroll
/// position and selection survive status changes.
/// </summary>
public sealed partial class DownloadsViewModel : ObservableObject
{
    private static readonly HashSet<string> ListAffectingProperties =
        [nameof(DownloadItem.Status), nameof(DownloadItem.Category), nameof(DownloadItem.FileName)];

    private readonly DownloadService _service;
    private readonly DispatcherQueueTimer _speedTimer;
    private DownloadFilter _filter = DownloadFilter.All;

    public DownloadsViewModel(DownloadService service)
    {
        _service = service;
        Title = DownloadFilter.All.Title;
        Summary = SpeedText = "";
        SearchText = "";
        _service.Items.CollectionChanged += OnItemsChanged;
        foreach (var item in _service.Items) item.PropertyChanged += OnItemChanged;

        _speedTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _speedTimer.Interval = TimeSpan.FromSeconds(1);
        _speedTimer.Tick += (_, _) => UpdateTotals();
        _speedTimer.Start();

        Refresh();
    }

    public ObservableCollection<DownloadItem> Visible { get; } = [];

    [ObservableProperty] public partial string Title { get; set; }
    [ObservableProperty] public partial string Summary { get; set; }
    [ObservableProperty] public partial string SpeedText { get; set; }
    [ObservableProperty] public partial bool IsHistory { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; }

    partial void OnSearchTextChanged(string value) => Refresh();

    public void ShowFilter(DownloadFilter filter)
    {
        _filter = filter;
        Title = filter.Title;
        IsHistory = filter.IsHistory;
        Refresh();
    }

    public void TogglePause(DownloadItem item)
    {
        if (item.IsActive) _service.Pause(item);
        else _service.Resume(item);
    }

    public Task RemoveAsync(DownloadItem item, bool deleteFiles) => _service.RemoveAsync(item, deleteFiles);

    [RelayCommand] private void PauseAll() => _service.PauseAll();
    [RelayCommand] private void ResumeAll() => _service.ResumeAll();
    [RelayCommand] private void ClearHistory() => _service.ClearHistory();

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (DownloadItem item in e.OldItems ?? Array.Empty<DownloadItem>()) item.PropertyChanged -= OnItemChanged;
        foreach (DownloadItem item in e.NewItems ?? Array.Empty<DownloadItem>()) item.PropertyChanged += OnItemChanged;
        Refresh();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ListAffectingProperties.Contains(e.PropertyName ?? "")) Refresh();
    }

    private void Refresh()
    {
        var query = _service.Items.Where(_filter.Matches)
            .Where(i => SearchText.Length == 0 || i.FileName.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        var wanted = (_filter.IsHistory ? query.OrderByDescending(i => i.CompletedAt) : query).ToList();

        // Bring Visible in line with wanted using the fewest changes.
        var keep = wanted.ToHashSet();
        for (var i = Visible.Count - 1; i >= 0; i--)
            if (!keep.Contains(Visible[i])) Visible.RemoveAt(i);

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Visible.Count && ReferenceEquals(Visible[i], wanted[i])) continue;
            var current = Visible.IndexOf(wanted[i]);
            if (current >= 0) Visible.Move(current, i);
            else Visible.Insert(i, wanted[i]);
        }

        IsEmpty = Visible.Count == 0;
        UpdateTotals();
    }

    private void UpdateTotals()
    {
        var items = _service.Items;
        var running = items.Count(i => i.Status == DownloadStatus.Downloading);
        var queued = items.Count(i => i.Status == DownloadStatus.Queued);
        var paused = items.Count(i => i.Status == DownloadStatus.Paused);
        var today = items.Count(i => i.Status == DownloadStatus.Completed && i.CompletedAt?.Date == DateTime.Today);

        Summary = $"{running} active · {queued} queued · {paused} paused · {today} completed today";
        SpeedText = $"↓ {Format.Bytes(items.Sum(i => i.Speed))}/s";
    }
}
