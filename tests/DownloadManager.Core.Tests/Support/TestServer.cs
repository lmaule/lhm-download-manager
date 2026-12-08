using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace DownloadManager.Core.Tests.Support;

/// <summary>
/// A small local web server for tests. Serves files from memory and can be told to
/// ignore Range requests, go slowly, or drop connections at random (a "flaky" server).
/// </summary>
public sealed partial class TestServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Random _random = new(1234);

    public TestServer()
    {
        BaseUrl = $"http://127.0.0.1:{FreePort()}/";
        _listener.Prefixes.Add(BaseUrl);
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public string BaseUrl { get; }
    public System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> Files { get; } = new();

    /// <summary>When false, the server always sends the whole file with "200 OK" (no resume, no parts).</summary>
    public bool SupportsRanges { get; set; } = true;

    /// <summary>Sent as Content-Disposition, like sites that name the file in a header.</summary>
    public string? DispositionFileName { get; set; }

    /// <summary>Chance per 64 KB chunk that the server cuts the connection.</summary>
    public double DropChance { get; set; }

    /// <summary>Pause after each 64 KB chunk, to slow transfers down.</summary>
    public int ChunkDelayMs { get; set; }

    public int RequestCount;

    public string Url(string name) => BaseUrl + name;

    public static byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    public static int FreePort()
    {
        var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    public void Dispose()
    {
        try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
    }

    private async Task AcceptLoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception) { return; }   // stopped
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        Interlocked.Increment(ref RequestCount);
        var response = context.Response;
        try
        {
            if (!Files.TryGetValue(context.Request.Url!.AbsolutePath.Trim('/'), out var file))
            {
                response.StatusCode = 404;
                response.Close();
                return;
            }

            long start = 0, end = file.Length - 1;
            var range = RangeHeader().Match(context.Request.Headers["Range"] ?? "");
            if (SupportsRanges && range.Success)
            {
                start = long.Parse(range.Groups[1].Value);
                if (range.Groups[2].Value.Length > 0) end = Math.Min(end, long.Parse(range.Groups[2].Value));
                response.StatusCode = 206;
                response.AddHeader("Content-Range", $"bytes {start}-{end}/{file.Length}");
            }
            if (DispositionFileName is not null)
                response.AddHeader("Content-Disposition", $"attachment; filename=\"{DispositionFileName}\"");
            response.ContentLength64 = end - start + 1;

            for (var offset = start; offset <= end; offset += 64 * 1024)
            {
                if (DropChance > 0 && offset > start && NextDouble() < DropChance)
                {
                    response.Abort();
                    return;
                }
                var count = (int)Math.Min(64 * 1024, end - offset + 1);
                await response.OutputStream.WriteAsync(file.AsMemory((int)offset, count));
                if (ChunkDelayMs > 0) await Task.Delay(ChunkDelayMs);
            }
            response.Close();
        }
        catch (Exception)
        {
            try { response.Abort(); } catch { }   // the client went away (e.g. a paused download)
        }
    }

    private double NextDouble()
    {
        lock (_random) return _random.NextDouble();
    }

    [GeneratedRegex(@"bytes=(\d+)-(\d*)")]
    private static partial Regex RangeHeader();
}
