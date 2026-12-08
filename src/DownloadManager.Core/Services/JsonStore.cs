using System.Text.Json;
using System.Text.Json.Serialization;
using DownloadManager.Core.Models;

namespace DownloadManager.Core.Services;

/// <summary>
/// Saves settings and the download list (which doubles as history) as JSON files
/// in the app's data folder. Writes go to a temp file first, so a crash never
/// leaves a half-written file behind.
/// </summary>
public sealed class JsonStore(string folder)
{
    private const string SettingsFile = "settings.json";
    private const string DownloadsFile = "downloads.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _writeLock = new();

    public string Folder { get; } = Directory.CreateDirectory(folder).FullName;

    public AppSettings LoadSettings() => Load<AppSettings>(SettingsFile) ?? new AppSettings();
    public List<DownloadItem> LoadDownloads() => Load<List<DownloadItem>>(DownloadsFile) ?? [];

    public void SaveSettings(AppSettings settings) => Save(SettingsFile, settings);
    public void SaveDownloads(IReadOnlyCollection<DownloadItem> items) => Save(DownloadsFile, items);

    private T? Load<T>(string name)
    {
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path)) return default;
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream, Options);
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".broken", overwrite: true);   // keep it for inspection, start fresh
            return default;
        }
    }

    private void Save<T>(string name, T value)
    {
        var path = Path.Combine(Folder, name);
        lock (_writeLock)
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Options));
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }
}
