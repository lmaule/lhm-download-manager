using System.Text;

namespace DownloadManager.Core.Diagnostics;

/// <summary>
/// A tiny file logger: one line per event in "log.txt" in the app's data folder.
/// When the file passes 1 MB it's renamed to "log.old.txt" and a new one starts,
/// so it never grows without limit. Attach log.txt to bug reports.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly Lock Gate = new();
    private static string? _path;

    public static string? FilePath => _path;

    public static void Initialize(string folder)
    {
        var path = Path.Combine(folder, "log.txt");
        if (_path == path) return;                   // already logging there
        Directory.CreateDirectory(folder);
        _path = path;
        Info($"--- Started {typeof(Log).Assembly.GetName().Version} on {Environment.OSVersion} ---");
    }

    public static void Info(string message) => Write("INFO ", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN ", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        if (_path is null) return;
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').Append(level).Append(' ').Append(message);
        if (ex is not null) line.AppendLine().Append(ex);
        line.AppendLine();

        lock (Gate)
        {
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
                    File.Move(_path, Path.ChangeExtension(_path, ".old.txt"), overwrite: true);
                File.AppendAllText(_path, line.ToString());
            }
            catch (IOException) { }                // logging must never take the app down
            catch (UnauthorizedAccessException) { }
        }
    }
}
