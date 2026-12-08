namespace DownloadManager.Core.Engines;

/// <summary>Thrown when a download won't fit on the drive. Not retried: the user has to free space.</summary>
public sealed class NotEnoughSpaceException(string message) : IOException(message);

internal static class DiskSpace
{
    /// <summary>Asks Windows how many bytes are free on the drive holding a folder.</summary>
    internal static readonly Func<string, long> RealFreeBytes =
        folder => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    /// <summary>Replaceable so tests can fake a full disk; reset it to <see cref="RealFreeBytes"/> afterwards.</summary>
    internal static Func<string, long> FreeBytes { get; set; } = RealFreeBytes;

    /// <summary>Throws a friendly error if <paramref name="bytesNeeded"/> more bytes won't fit.</summary>
    public static void EnsureAvailable(string folder, long bytesNeeded)
    {
        if (bytesNeeded <= 0) return;
        long free;
        try { free = FreeBytes(folder); }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return; } // can't tell: let the write decide

        if (free < bytesNeeded)
            throw new NotEnoughSpaceException(
                $"Not enough disk space: needs {Size(bytesNeeded)} more, but only {Size(free)} is free on {Path.GetPathRoot(Path.GetFullPath(folder))}.");
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        _ => $"{bytes / 1024.0:0.#} KB",
    };
}
