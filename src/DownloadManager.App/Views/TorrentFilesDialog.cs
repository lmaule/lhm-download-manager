using DownloadManager.App.Helpers;
using DownloadManager.Core.Engines;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DownloadManager.App.Views;

/// <summary>
/// "Choose files": a tick list of the files inside a torrent, so you can download only
/// some of them (one episode instead of the whole season). Built in code because it's
/// just a list of check boxes.
/// </summary>
public sealed class TorrentFilesDialog : ContentDialog
{
    private readonly List<(TorrentFileInfo File, CheckBox Box)> _rows = [];
    private readonly TextBlock _summary = new() { Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };

    public TorrentFilesDialog(string torrentName, IReadOnlyList<TorrentFileInfo> files, IEnumerable<string> skippedFiles)
    {
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        Title = "Choose files";
        PrimaryButtonText = "Download";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        var skipped = skippedFiles.ToHashSet();
        var list = new StackPanel { Spacing = 2 };
        foreach (var file in files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            var box = new CheckBox
            {
                IsChecked = !skipped.Contains(file.Path),
                Content = new TextBlock { Text = $"{file.Path}   ({Format.Bytes(file.Length)})", TextTrimming = TextTrimming.CharacterEllipsis },
            };
            box.Checked += (_, _) => UpdateSummary();
            box.Unchecked += (_, _) => UpdateSummary();
            ToolTipService.SetToolTip(box, file.Path);
            _rows.Add((file, box));
            list.Children.Add(box);
        }

        var selectAll = new HyperlinkButton { Content = "Select all" };
        selectAll.Click += (_, _) => SetAll(true);
        var selectNone = new HyperlinkButton { Content = "Select none" };
        selectNone.Click += (_, _) => SetAll(false);

        Content = new StackPanel
        {
            Width = 520,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = torrentName, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { selectAll, selectNone } },
                new ScrollViewer { Content = list, MaxHeight = 360 },
                _summary,
            },
        };
        UpdateSummary();
    }

    /// <summary>The files left unticked: these won't be downloaded.</summary>
    public List<string> SkippedFiles => _rows.Where(r => r.Box.IsChecked != true).Select(r => r.File.Path).ToList();

    private void SetAll(bool isChecked)
    {
        foreach (var (_, box) in _rows) box.IsChecked = isChecked;
    }

    private void UpdateSummary()
    {
        var chosen = _rows.Where(r => r.Box.IsChecked == true).ToList();
        _summary.Text = $"{chosen.Count} of {_rows.Count} files · {Format.Bytes(chosen.Sum(r => r.File.Length))}";
        IsPrimaryButtonEnabled = chosen.Count > 0;            // a torrent with nothing to download makes no sense
    }
}
