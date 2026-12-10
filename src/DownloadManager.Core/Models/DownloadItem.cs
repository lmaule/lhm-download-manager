using System.Text.Json.Serialization;

namespace DownloadManager.Core.Models;

/// <summary>
/// A single download, HTTP or torrent. The same object is the live queue entry
/// and, once finished, the history entry, so it is saved to disk as a whole.
/// </summary>
public sealed class DownloadItem : ObservableModel
{
    private string _source = "";
    private string _fileName = "";
    private string _folder = "";
    private string _category = "";
    private DownloadStatus _status = DownloadStatus.Queued;
    private long _totalBytes = -1;
    private long _downloadedBytes;
    private long _speed;
    private int _peers;
    private int _seeds;
    private DateTime? _completedAt;
    private string? _error;
    private List<DownloadSegment> _segments = [];
    private long _speedLimit;

    public Guid Id { get; init; } = Guid.NewGuid();
    public DownloadKind Kind { get; init; }

    /// <summary>The URL or magnet link the user added. HTTP links can be changed later (expired links).</summary>
    public string Source { get => _source; set => Set(ref _source, value); }

    /// <summary>Torrents only: our saved copy of the .torrent metadata.</summary>
    public string? TorrentFile { get; set; }

    /// <summary>False when the user picked a category by hand, so we never override it.</summary>
    public bool AutoCategory { get; init; } = true;

    /// <summary>True when the user chose where to save this download, so category folders don't apply.</summary>
    public bool CustomFolder { get; init; }

    public DateTime AddedAt { get; init; } = DateTime.Now;

    /// <summary>HTTP only: true when the server accepts byte ranges (multipart + resume).</summary>
    public bool SupportsRanges { get; set; }

    /// <summary>This download's own speed limit in bytes per second (0 = none). The overall limit still applies.</summary>
    public long SpeedLimit { get => _speedLimit; set => Set(ref _speedLimit, value); }

    /// <summary>Torrents only: files inside the torrent the user chose not to download (paths within the torrent).</summary>
    public List<string> SkippedFiles { get; set; } = [];

    /// <summary>HTTP only: the parts being fetched in parallel. Replaced (not edited) when planned.</summary>
    public List<DownloadSegment> Segments { get => _segments; set => Set(ref _segments, value); }

    public string FileName { get => _fileName; set { if (Set(ref _fileName, value)) OnPropertyChanged(nameof(Extension)); } }
    public string Folder { get => _folder; set => Set(ref _folder, value); }
    public string Category { get => _category; set => Set(ref _category, value); }
    public DateTime? CompletedAt { get => _completedAt; set => Set(ref _completedAt, value); }
    public string? Error { get => _error; set => Set(ref _error, value); }

    public DownloadStatus Status
    {
        get => _status;
        set
        {
            if (!Set(ref _status, value)) return;
            OnPropertyChanged(nameof(IsActive));
            if (value != DownloadStatus.Downloading) Speed = 0;
        }
    }

    /// <summary>Total size in bytes, or -1 while unknown.</summary>
    public long TotalBytes
    {
        get => _totalBytes;
        set { if (Set(ref _totalBytes, value)) OnPropertyChanged(nameof(Percent)); }
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set { if (Set(ref _downloadedBytes, value)) OnPropertyChanged(nameof(Percent)); }
    }

    /// <summary>Current speed in bytes per second (0 when not downloading).</summary>
    [JsonIgnore] public long Speed { get => _speed; set => Set(ref _speed, value); }
    [JsonIgnore] public int Peers { get => _peers; set => Set(ref _peers, value); }
    [JsonIgnore] public int Seeds { get => _seeds; set => Set(ref _seeds, value); }

    [JsonIgnore] public string FilePath => Path.Combine(Folder, FileName);
    [JsonIgnore] public string Extension => Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
    [JsonIgnore] public bool IsActive => Status is DownloadStatus.Queued or DownloadStatus.Downloading;

    [JsonIgnore]
    public double Percent => Status == DownloadStatus.Completed ? 100
        : TotalBytes > 0 ? Math.Min(100, DownloadedBytes * 100.0 / TotalBytes) : 0;
}
