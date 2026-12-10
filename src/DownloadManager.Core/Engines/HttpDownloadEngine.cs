using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace DownloadManager.Core.Engines;

/// <summary>
/// Multipart HTTP/HTTPS downloader.
///
/// 1. Probe: ask for byte 0 only. A "206 Partial Content" reply means the server supports
///    ranges, and tells us the total size.
/// 2. Split the file into segments and fetch each over its own connection, writing
///    straight to its offset in a single "&lt;name&gt;.part" file.
/// 3. Segment progress is saved with the item, so a paused or crashed download
///    continues from where each segment stopped.
/// 4. When every segment is complete, rename the .part file to its final name.
/// </summary>
public sealed class HttpDownloadEngine : IDownloadEngine
{
    private const long MinSegmentSize = 1024 * 1024;            // don't split below 1 MB per part
    private const int BufferSize = 128 * 1024;
    private const int LimitedChunkSize = 16 * 1024;
    private const int MaxAttempts = 5;                           // per segment, before giving up
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>Base pause between retries. Tests shorten it.</summary>
    internal static TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    private readonly HttpClient _http;
    private readonly RateLimiter _overallLimit;
    private long _overallLimitBytesPerSecond;

    public HttpDownloadEngine(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new SocketsHttpHandler
        {
            MaxConnectionsPerServer = 64,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = Timeout.InfiniteTimeSpan };          // stalls are handled per read instead

        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("DownloadManager/1.0");
        _overallLimit = new RateLimiter(() => OverallLimit);
    }

    /// <summary>Speed cap in bytes per second shared by all web downloads (0 = none). Can change at any time.</summary>
    public long OverallLimit
    {
        get => Interlocked.Read(ref _overallLimitBytesPerSecond);
        set => Interlocked.Exchange(ref _overallLimitBytesPerSecond, value);
    }

    public DownloadKind Kind => DownloadKind.Http;

    public async Task DownloadAsync(DownloadItem item, AppSettings settings, CancellationToken ct)
    {
        if (item.Segments.Count == 0)
            await WithRetriesAsync(() => ProbeAsync(item, settings, ct), "Checking the link", ct);
        else if (!item.SupportsRanges)
            item.Segments[0].Downloaded = 0;             // can't resume without ranges: start over

        Directory.CreateDirectory(item.Folder);
        var partPath = item.FilePath + ".part";
        var alreadyReserved = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        DiskSpace.EnsureAvailable(item.Folder, item.TotalBytes - alreadyReserved);

        using (var file = File.OpenHandle(partPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous))
        {
            if (item.TotalBytes > 0 && RandomAccess.GetLength(file) != item.TotalBytes)
                RandomAccess.SetLength(file, item.TotalBytes);  // reserve the space up front

            var itemLimit = new RateLimiter(() => item.SpeedLimit);     // this download's own cap, if any
            await DownloadSegmentsAsync(item, file, itemLimit, ct);
        }

        var finalPath = FileNames.MakeUnique(item.FilePath);
        File.Move(partPath, finalPath);
        item.FileName = Path.GetFileName(finalPath);
    }

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Learns the size, real file name and range support, then plans the segments.</summary>
    private async Task ProbeAsync(DownloadItem item, AppSettings settings, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, item.Source);
        request.Headers.Range = new RangeHeaderValue(0, 0);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var headers = response.Content.Headers;
        item.SupportsRanges = response.StatusCode == HttpStatusCode.PartialContent && headers.ContentRange?.Length > 0;
        item.TotalBytes = item.SupportsRanges ? headers.ContentRange!.Length!.Value : headers.ContentLength ?? -1;

        var serverName = headers.ContentDisposition?.FileNameStar ?? headers.ContentDisposition?.FileName;
        if (!string.IsNullOrWhiteSpace(serverName))
        {
            item.FileName = FileNames.Sanitize(serverName);
            settings.PlaceInCategory(item);               // the real name may mean a different category
        }

        var parts = item.SupportsRanges ? settings.ConnectionsPerDownload : 1;
        item.Segments = PlanSegments(item.TotalBytes, parts);
    }

    internal static List<DownloadSegment> PlanSegments(long totalBytes, int connections)
    {
        if (totalBytes <= 0)
            return [new DownloadSegment { Start = 0, End = -1 }];   // unknown size: one stream

        var count = (int)Math.Clamp(totalBytes / MinSegmentSize, 1, Math.Max(1, connections));
        var size = totalBytes / count;
        return Enumerable.Range(0, count)
            .Select(i => new DownloadSegment
            {
                Start = i * size,
                End = i == count - 1 ? totalBytes - 1 : (i + 1) * size - 1,
            })
            .ToList();
    }

    private async Task DownloadSegmentsAsync(DownloadItem item, SafeFileHandle file, RateLimiter itemLimit, CancellationToken ct)
    {
        // If one segment fails for good, stop the others too.
        using var stopAll = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var stopReporting = new CancellationTokenSource();
        var reporting = ReportProgressAsync(item, stopReporting.Token);

        async Task Run(DownloadSegment segment)
        {
            try { await DownloadSegmentAsync(item, segment, file, itemLimit, stopAll.Token); }
            catch { stopAll.Cancel(); throw; }
        }

        try
        {
            await Task.WhenAll(item.Segments.Where(s => !s.IsComplete).Select(Run));
        }
        finally
        {
            stopReporting.Cancel();
            await reporting;
        }

        var stream = item.Segments[0];
        if (stream.End < 0)                               // size was unknown until now
        {
            stream.End = stream.Downloaded - 1;
            item.TotalBytes = stream.Downloaded;
            RandomAccess.SetLength(file, stream.Downloaded); // drop leftovers from an earlier attempt
        }
    }

    private Task DownloadSegmentAsync(DownloadItem item, DownloadSegment segment, SafeFileHandle file, RateLimiter itemLimit, CancellationToken ct) =>
        WithRetriesAsync(() => TransferAsync(item, segment, file, itemLimit, ct), $"{item.FileName}, part from byte {segment.Start}", ct);

    /// <summary>Runs <paramref name="action"/>, retrying network hiccups with a growing pause (2 s, 4 s, 6 s…).</summary>
    private static async Task WithRetriesAsync(Func<Task> action, string what, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception ex) when (IsTransient(ex) && attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                Log.Warn($"{what}: attempt {attempt} failed, retrying. {ex.Message}");
                await Task.Delay(RetryDelay * attempt, ct);
            }
        }
    }

    private static bool IsTransient(Exception ex) => (ex is IOException and not NotEnoughSpaceException) || ex is TimeoutException
        || (ex is HttpRequestException http && (http.StatusCode is null || (int)http.StatusCode >= 500 || http.StatusCode == HttpStatusCode.TooManyRequests));

    /// <summary>Streams one segment's remaining bytes from the server into the file.</summary>
    private async Task TransferAsync(DownloadItem item, DownloadSegment segment, SafeFileHandle file, RateLimiter itemLimit, CancellationToken ct)
    {
        if (!item.SupportsRanges) segment.Downloaded = 0;   // no ranges: every attempt restarts

        using var request = new HttpRequestMessage(HttpMethod.Get, item.Source);
        if (item.SupportsRanges)
            request.Headers.Range = new RangeHeaderValue(segment.NextOffset, segment.End);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (item.SupportsRanges && response.StatusCode != HttpStatusCode.PartialContent)
            throw new InvalidOperationException("The server stopped accepting partial downloads. Remove and add the download again.");
        if (item.SupportsRanges && response.Content.Headers.ContentRange?.Length is { } size && size != item.TotalBytes)
            throw new InvalidOperationException(
                "The file at this link isn't the same file any more (its size changed). Use Change link… to point at the right file, or remove it and start again.");

        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            while (!segment.IsComplete)
            {
                var chunk = OverallLimit > 0 || item.SpeedLimit > 0 ? LimitedChunkSize : buffer.Length;   // small reads keep limited speeds smooth
                var wanted = segment.End < 0 ? chunk : (int)Math.Min(chunk, segment.Length - segment.Downloaded);
                var read = await ReadAsync(body, buffer.AsMemory(0, wanted), ct);
                if (read == 0) break;

                await _overallLimit.WaitAsync(read, ct);
                await itemLimit.WaitAsync(read, ct);

                await RandomAccess.WriteAsync(file, buffer.AsMemory(0, read), segment.NextOffset, ct);
                segment.Advance(read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (segment.End >= 0 && !segment.IsComplete)
            throw new IOException("The server closed the connection early.");
    }

    /// <summary>A read that gives up if the server sends nothing for <see cref="StallTimeout"/>.</summary>
    private static async ValueTask<int> ReadAsync(Stream body, Memory<byte> buffer, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(StallTimeout);
        try
        {
            return await body.ReadAsync(buffer, stall.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"No data received for {StallTimeout.TotalSeconds:0} seconds.");
        }
    }

    /// <summary>Publishes bytes and speed to the item twice a second (not on every read).</summary>
    private static async Task ReportProgressAsync(DownloadItem item, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var lastBytes = item.Segments.Sum(s => s.Downloaded);
        double speed = 0;

        using var timer = new PeriodicTimer(ReportInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) Report();
        }
        catch (OperationCanceledException) { }
        Report();

        void Report()
        {
            var bytes = item.Segments.Sum(s => s.Downloaded);
            var seconds = clock.Elapsed.TotalSeconds;
            clock.Restart();
            if (seconds > 0)                              // smooth the speed so it doesn't jump around
                speed = speed == 0 ? (bytes - lastBytes) / seconds : speed * 0.7 + (bytes - lastBytes) / seconds * 0.3;
            lastBytes = bytes;

            item.DownloadedBytes = bytes;
            item.Speed = (long)speed;
            foreach (var segment in item.Segments) segment.NotifyProgress();
        }
    }
}
