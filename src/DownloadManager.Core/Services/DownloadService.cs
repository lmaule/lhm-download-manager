using System.Collections.ObjectModel;
using DownloadManager.Core.Diagnostics;
using DownloadManager.Core.Engines;
using DownloadManager.Core.Models;
using MonoTorrent;

namespace DownloadManager.Core.Services;

/// <summary>
/// The download queue. Owns the list of downloads, starts up to
/// <see cref="AppSettings.MaxConcurrentDownloads"/> at a time, and saves everything.
/// Call its methods from the UI thread; the engines do their work on background threads.
/// </summary>
public sealed class DownloadService : IAsyncDisposable
{
    private static readonly TimeSpan AutoSaveInterval = TimeSpan.FromSeconds(5);

    private readonly JsonStore _store;
    private readonly HttpDownloadEngine _http = new();
    private readonly TorrentDownloadEngine _torrents;
    private readonly Dictionary<Guid, (CancellationTokenSource Cancel, Task Task)> _running = [];
    private readonly Lock _itemsLock = new();
    private readonly Timer _autoSave;
    private readonly Timer _speedLimits;
    private bool _shuttingDown;

    public DownloadService(string dataFolder)
    {
        Log.Initialize(dataFolder);
        _store = new JsonStore(dataFolder);
        _torrents = new TorrentDownloadEngine(_store.Folder);
        Settings = _store.LoadSettings();
        Items = new ObservableCollection<DownloadItem>(_store.LoadDownloads());

        // Anything that was running when the app closed carries on where it stopped.
        foreach (var item in Items.Where(i => i.Status == DownloadStatus.Downloading))
            item.Status = DownloadStatus.Queued;

        _autoSave = new Timer(_ => { if (_running.Count > 0) SaveDownloads(); }, null, AutoSaveInterval, AutoSaveInterval);
        _speedLimits = new Timer(_ => ApplySpeedLimits(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    /// <summary>All downloads, newest first. Finished ones are the history.</summary>
    public ObservableCollection<DownloadItem> Items { get; }

    public AppSettings Settings { get; }

    public event EventHandler<DownloadItem>? DownloadFinished;

    /// <summary>Starts whatever is queued. Call once the UI is ready.</summary>
    public void Start() => StartQueued();

    /// <summary>Adds an http(s) URL or a magnet link.</summary>
    /// <param name="category">A category chosen by the user, or null to pick one from the file type.</param>
    /// <param name="saveFolder">A folder chosen by the user, or null to use the category's folder.</param>
    public DownloadItem AddLink(string link, string? category = null, string? saveFolder = null)
    {
        link = link.Trim();
        DownloadItem item;

        if (link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            var magnet = MagnetLink.Parse(link);     // throws if the link is malformed
            item = NewItem(DownloadKind.Torrent, link, magnet.Name ?? "Fetching torrent info…", category, saveFolder);
        }
        else if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            item = NewItem(DownloadKind.Http, link, FileNames.FromUrl(link), category, saveFolder);
        }
        else
        {
            throw new ArgumentException($"Not a web or magnet link: {link}");
        }

        return Enqueue(item);
    }

    /// <param name="skippedFiles">Files inside the torrent not to download (paths as listed by <see cref="ReadTorrentFiles"/>).</param>
    public DownloadItem AddTorrentFile(string path, string? category = null, string? saveFolder = null, IEnumerable<string>? skippedFiles = null)
    {
        var item = NewItem(DownloadKind.Torrent, path, Path.GetFileNameWithoutExtension(path), category, saveFolder);
        item.TorrentFile = _torrents.ImportTorrentFile(path, item.Id);
        item.SkippedFiles = skippedFiles?.ToList() ?? [];
        return Enqueue(item);
    }

    /// <summary>The files inside a .torrent file, e.g. to let the user choose before adding it.</summary>
    public static IReadOnlyList<TorrentFileInfo> ReadTorrentFiles(string torrentPath) => TorrentDownloadEngine.ReadFiles(torrentPath);

    /// <summary>The files inside a torrent download, or null while a magnet link's file list is still being fetched.</summary>
    public static IReadOnlyList<TorrentFileInfo>? GetTorrentFiles(DownloadItem item) =>
        item.Kind == DownloadKind.Torrent ? TorrentDownloadEngine.FilesOf(item) : null;

    /// <summary>Changes which files of a torrent are downloaded. Takes effect straight away, even mid-download.</summary>
    public async Task ChooseTorrentFilesAsync(DownloadItem item, IEnumerable<string> skippedFiles)
    {
        if (item.Kind != DownloadKind.Torrent) throw new InvalidOperationException("Only torrents have files to choose.");
        if (item.Status == DownloadStatus.Completed) throw new InvalidOperationException("This torrent has already finished.");
        var files = GetTorrentFiles(item) ?? throw new InvalidOperationException("The torrent's file list hasn't arrived yet. Try again in a moment.");

        var skipped = skippedFiles.Intersect(files.Select(f => f.Path)).ToList();
        if (skipped.Count == files.Count) throw new ArgumentException("Choose at least one file to download.");

        item.SkippedFiles = skipped;
        await _torrents.ApplyFileChoiceAsync(item);
        Log.Info($"{item.FileName}: downloading {files.Count - skipped.Count} of {files.Count} files");
        SaveDownloads();
    }

    /// <summary>Sets one download's own speed limit in bytes per second (0 = none). Applies straight away.</summary>
    public void SetSpeedLimit(DownloadItem item, long bytesPerSecond)
    {
        item.SpeedLimit = Math.Max(0, bytesPerSecond);
        SaveDownloads();
    }

    public void Pause(DownloadItem item)
    {
        if (_running.TryGetValue(item.Id, out var run)) run.Cancel.Cancel();   // RunAsync marks it Paused
        else if (item.Status == DownloadStatus.Queued) item.Status = DownloadStatus.Paused;
    }

    public void Resume(DownloadItem item)
    {
        if (item.Status is not (DownloadStatus.Paused or DownloadStatus.Failed)) return;
        item.Error = null;
        item.Status = DownloadStatus.Queued;
        StartQueued();
    }

    public void PauseAll()
    {
        foreach (var item in Items.Where(i => i.IsActive).ToList()) Pause(item);
    }

    public void ResumeAll()
    {
        foreach (var item in Items.Where(i => i.Status == DownloadStatus.Paused).ToList()) Resume(item);
    }

    /// <summary>
    /// Points an HTTP download at a new link (for example when the old one expired) and
    /// carries on from where it stopped. If the new link turns out to be a different file,
    /// the download fails with a message saying so rather than mixing two files together.
    /// </summary>
    public async Task ChangeLinkAsync(DownloadItem item, string newLink)
    {
        newLink = newLink.Trim();
        if (item.Kind != DownloadKind.Http)
            throw new InvalidOperationException("Only web downloads can change their link.");
        if (item.Status == DownloadStatus.Completed)
            throw new InvalidOperationException("This download has already finished.");
        if (!Uri.TryCreate(newLink, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"Not a web link: {newLink}");

        if (_running.Remove(item.Id, out var run))
        {
            run.Cancel.Cancel();
            await run.Task;
        }

        Log.Info($"Link changed for {item.FileName}: {item.Source} -> {newLink}");
        item.Source = newLink;
        item.Error = null;
        item.CompletedAt = null;
        item.Status = DownloadStatus.Queued;
        SaveDownloads();
        StartQueued();
    }

    public async Task RemoveAsync(DownloadItem item, bool deleteFiles)
    {
        if (_running.Remove(item.Id, out var run))
        {
            run.Cancel.Cancel();
            await run.Task;
        }
        await EngineFor(item).ForgetAsync(item);

        Log.Info($"Removed {item.FileName}{(deleteFiles ? " and deleted its files" : "")}");
        lock (_itemsLock) Items.Remove(item);
        DeleteFiles(item, deleteDownloadedFile: deleteFiles);
        SaveDownloads();
        StartQueued();
    }

    /// <summary>Removes finished and failed entries from the list. Files stay on disk.</summary>
    public void ClearHistory()
    {
        lock (_itemsLock)
        {
            foreach (var item in Items.Where(i => i.Status is DownloadStatus.Completed or DownloadStatus.Failed).ToList())
            {
                Items.Remove(item);
                DeleteFiles(item, deleteDownloadedFile: false);   // leftovers only: .part / saved .torrent
            }
        }
        SaveDownloads();
    }

    /// <summary>
    /// Replaces the category list. Downloads in a renamed category follow the new name, and
    /// downloads in a deleted category move to Other, so nothing disappears from the sidebar.
    /// Files stay where they are on disk.
    /// </summary>
    /// <param name="renamed">Old name → new name, for categories the user renamed.</param>
    public void UpdateCategories(List<Category> categories, IReadOnlyDictionary<string, string> renamed)
    {
        Settings.Categories = categories;
        var known = categories.Select(c => c.Name).Append(Category.Other).ToHashSet();

        lock (_itemsLock)
        {
            foreach (var item in Items)
            {
                if (renamed.TryGetValue(item.Category, out var newName)) item.Category = newName;
                else if (!known.Contains(item.Category)) item.Category = Category.Other;
            }
        }
        SaveSettings();
        SaveDownloads();
    }

    public void SaveSettings()
    {
        _store.SaveSettings(Settings);
        ApplySpeedLimits();
        StartQueued();                                 // the concurrency limit may have changed
    }

    public async ValueTask DisposeAsync()
    {
        _shuttingDown = true;
        await _autoSave.DisposeAsync();
        await _speedLimits.DisposeAsync();
        var runs = _running.Values.ToList();
        foreach (var run in runs) run.Cancel.Cancel();
        await Task.WhenAll(runs.Select(r => r.Task));
        SaveDownloads();
        await _http.DisposeAsync();
        await _torrents.DisposeAsync();
    }

    private DownloadItem NewItem(DownloadKind kind, string source, string fileName, string? category, string? saveFolder) => new()
    {
        Kind = kind,
        Source = source,
        FileName = fileName,
        AutoCategory = category is null,
        Category = category ?? "",
        CustomFolder = !string.IsNullOrWhiteSpace(saveFolder),
        Folder = saveFolder?.Trim() ?? "",
    };

    private DownloadItem Enqueue(DownloadItem item)
    {
        Settings.PlaceInCategory(item);
        Log.Info($"Added {item.Kind} download {item.FileName} ({item.Category}): {item.Source}");
        lock (_itemsLock) Items.Insert(0, item);
        SaveDownloads();
        StartQueued();
        return item;
    }

    private void StartQueued()
    {
        while (!_shuttingDown && _running.Count < Settings.MaxConcurrentDownloads)
        {
            var next = Items.Where(i => i.Status == DownloadStatus.Queued).MinBy(i => i.AddedAt);
            if (next is null) return;

            var cancel = new CancellationTokenSource();
            Log.Info($"Starting {next.FileName}");
            next.Status = DownloadStatus.Downloading;
            _running[next.Id] = (cancel, RunAsync(next, cancel));
        }
    }

    private async Task RunAsync(DownloadItem item, CancellationTokenSource cancel)
    {
        var engine = EngineFor(item);
        try
        {
            // Task.Run keeps the engine's work off the UI thread.
            await Task.Run(() => engine.DownloadAsync(item, Settings, cancel.Token), cancel.Token);
            item.DownloadedBytes = item.TotalBytes;
            item.CompletedAt = DateTime.Now;
            item.Status = DownloadStatus.Completed;
            Log.Info($"Completed {item.FileName} ({item.TotalBytes:N0} bytes)");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            item.Status = _shuttingDown ? DownloadStatus.Queued : DownloadStatus.Paused;
        }
        catch (Exception ex)
        {
            Log.Error($"Failed {item.FileName} from {item.Source}", ex);
            item.Error = ex.Message;
            item.CompletedAt = DateTime.Now;
            item.Status = DownloadStatus.Failed;
        }
        finally
        {
            if (_running.TryGetValue(item.Id, out var run) && run.Cancel == cancel) _running.Remove(item.Id);
            cancel.Dispose();
        }

        if (_shuttingDown) return;
        if (item.Status is DownloadStatus.Completed or DownloadStatus.Failed) DownloadFinished?.Invoke(this, item);
        SaveDownloads();
        StartQueued();
    }

    /// <summary>
    /// Shares the overall speed limit between web downloads and torrents: whichever are
    /// running get it all, and if both are running they get half each. Runs every second.
    /// </summary>
    private void ApplySpeedLimits()
    {
        var limit = Settings.SpeedLimitBytesPerSecond;
        DownloadItem[] running;
        lock (_itemsLock) running = Items.Where(i => i.Status == DownloadStatus.Downloading).ToArray();
        var web = running.Any(i => i.Kind == DownloadKind.Http);
        var torrents = running.Any(i => i.Kind == DownloadKind.Torrent);
        var share = web && torrents ? limit / 2 : limit;

        _http.OverallLimit = share;
        _torrents.OverallLimit = share;
    }

    private IDownloadEngine EngineFor(DownloadItem item) => item.Kind == DownloadKind.Torrent ? _torrents : _http;

    private void SaveDownloads()
    {
        DownloadItem[] snapshot;
        lock (_itemsLock) snapshot = [.. Items];
        _store.SaveDownloads(snapshot);
    }

    private static void DeleteFiles(DownloadItem item, bool deleteDownloadedFile)
    {
        TryDelete(item.FilePath + ".part");
        if (item.Kind == DownloadKind.Torrent && item.TorrentFile is not null) TryDelete(item.TorrentFile);
        if (deleteDownloadedFile) TryDelete(item.FilePath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);   // multi-file torrent
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
