using System.Diagnostics;

namespace DownloadManager.Core.Engines;

/// <summary>
/// Caps how fast data flows, shared by any number of connections (a "token bucket").
/// The limit is read on every call, so it can change while downloads run.
/// A limit of 0 means unlimited.
/// </summary>
public sealed class RateLimiter(Func<long> bytesPerSecond)
{
    private readonly Lock _gate = new();
    private double _allowance;
    private long _lastTimestamp = Stopwatch.GetTimestamp();

    /// <summary>Waits until <paramref name="bytes"/> more bytes are allowed under the limit.</summary>
    public async ValueTask WaitAsync(int bytes, CancellationToken ct)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                var rate = bytesPerSecond();
                var now = Stopwatch.GetTimestamp();
                var elapsed = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
                _lastTimestamp = now;

                if (rate <= 0)
                {
                    _allowance = 0;
                    return;
                }

                // Save up at most a quarter of a second's worth, so speed stays smooth.
                var maxSaved = Math.Max(rate / 4.0, bytes);
                _allowance = Math.Min(maxSaved, _allowance + elapsed * rate);
                if (_allowance >= bytes)
                {
                    _allowance -= bytes;
                    return;
                }
                wait = TimeSpan.FromSeconds((bytes - _allowance) / rate);
            }
            await Task.Delay(wait < TimeSpan.FromMilliseconds(5) ? TimeSpan.FromMilliseconds(5) : wait, ct);
        }
    }
}
