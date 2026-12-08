using System.Text.Json.Serialization;

namespace DownloadManager.Core.Models;

/// <summary>
/// One byte range of an HTTP download, fetched over its own connection.
/// Segments are saved with the download, which is what makes resuming possible.
/// </summary>
public sealed class DownloadSegment : ObservableModel
{
    private long _downloaded;

    public long Start { get; set; }

    /// <summary>Last byte of the range (inclusive), or -1 while the file size is unknown.</summary>
    public long End { get; set; }

    /// <summary>Bytes written so far. Thread-safe: the engine writes it while the UI reads it.</summary>
    public long Downloaded
    {
        get => Interlocked.Read(ref _downloaded);
        set => Interlocked.Exchange(ref _downloaded, value);
    }

    [JsonIgnore] public long Length => End < 0 ? -1 : End - Start + 1;
    [JsonIgnore] public long NextOffset => Start + Downloaded;
    [JsonIgnore] public bool IsComplete => End >= 0 && Downloaded >= Length;
    [JsonIgnore] public double Percent => Length > 0 ? Downloaded * 100.0 / Length : 0;

    internal void Advance(int bytes) => Interlocked.Add(ref _downloaded, bytes);

    internal void NotifyProgress() => OnPropertyChanged(nameof(Percent));
}
