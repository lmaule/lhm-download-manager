using System.ComponentModel;
using DownloadManager.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DownloadManager.App.Controls;

/// <summary>
/// Progress bar split into one slice per download part, each as wide as its share of
/// the file, so you can watch the connections fill in. Torrents get a single bar.
/// Uses ProgressBar's built-in paused (yellow) and error (red) states, which follow the theme.
/// </summary>
public sealed partial class SegmentBar : Grid
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(DownloadItem), typeof(SegmentBar),
        new PropertyMetadata(null, (d, e) => ((SegmentBar)d).Attach(e.NewValue as DownloadItem)));

    private readonly List<(DownloadSegment? Segment, ProgressBar Bar)> _bars = [];
    private DownloadItem? _attached;

    public SegmentBar()
    {
        ColumnSpacing = 2;
        Loaded += (_, _) => Attach(Item);
        Unloaded += (_, _) => Attach(null);
    }

    public DownloadItem? Item
    {
        get => (DownloadItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    private void Attach(DownloadItem? item)
    {
        if (_attached is not null) _attached.PropertyChanged -= OnItemChanged;
        _attached = item;
        if (item is not null) item.PropertyChanged += OnItemChanged;
        Rebuild();
    }

    private void Rebuild()
    {
        foreach (var (segment, _) in _bars)
            if (segment is not null) segment.PropertyChanged -= OnSegmentChanged;
        _bars.Clear();
        Children.Clear();
        ColumnDefinitions.Clear();
        if (_attached is null) return;

        if (_attached.Kind == DownloadKind.Http && _attached.Segments.Count > 1)
        {
            foreach (var segment in _attached.Segments)
            {
                AddBar(segment, segment.Length);
                segment.PropertyChanged += OnSegmentChanged;
            }
        }
        else
        {
            AddBar(null, 1);
        }
        UpdateBars();
    }

    private void AddBar(DownloadSegment? segment, double width)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, width), GridUnitType.Star) });
        var bar = new ProgressBar { Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
        SetColumn(bar, ColumnDefinitions.Count - 1);
        Children.Add(bar);
        _bars.Add((segment, bar));
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadItem.Segments)) Rebuild();
        else if (e.PropertyName is nameof(DownloadItem.Status) or nameof(DownloadItem.Percent)) UpdateBars();
    }

    private void OnSegmentChanged(object? sender, PropertyChangedEventArgs e) => UpdateBars();

    private void UpdateBars()
    {
        if (_attached is not { } item) return;
        foreach (var (segment, bar) in _bars)
        {
            bar.Value = item.Status == DownloadStatus.Completed ? 100 : segment?.Percent ?? item.Percent;
            bar.ShowPaused = item.Status == DownloadStatus.Paused;
            bar.ShowError = item.Status == DownloadStatus.Failed;
            // Size not known yet (probing, or fetching torrent metadata): show activity instead.
            bar.IsIndeterminate = item.Status == DownloadStatus.Downloading && item.TotalBytes <= 0;
        }
    }
}
