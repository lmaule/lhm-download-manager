using DownloadManager.Core.Models;

namespace DownloadManager.Core.Engines;

/// <summary>Knows how to fetch one kind of download (HTTP or torrent).</summary>
public interface IDownloadEngine : IAsyncDisposable
{
    DownloadKind Kind { get; }

    /// <summary>
    /// Downloads (or resumes) the item and returns when the file is complete.
    /// Pausing is done by cancelling <paramref name="ct"/>; the item keeps enough
    /// state to resume later. Any other failure is thrown.
    /// </summary>
    Task DownloadAsync(DownloadItem item, AppSettings settings, CancellationToken ct);

    /// <summary>Releases anything the engine holds for this item (e.g. when it is removed).</summary>
    Task ForgetAsync(DownloadItem item) => Task.CompletedTask;
}
