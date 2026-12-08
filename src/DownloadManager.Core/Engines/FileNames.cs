namespace DownloadManager.Core.Engines;

internal static class FileNames
{
    /// <summary>Best-guess file name from a URL, e.g. ".../ubuntu.iso?x=1" → "ubuntu.iso".</summary>
    public static string FromUrl(string url)
    {
        var name = Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath))
            : "";
        return Sanitize(string.IsNullOrWhiteSpace(name) ? "download" : name);
    }

    /// <summary>Removes characters Windows doesn't allow in file names.</summary>
    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var clean = new string(name.Trim().Trim('"').Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "download" : clean;
    }

    /// <summary>Returns the path, or "name (2).ext", "name (3).ext"… if it already exists.</summary>
    public static string MakeUnique(string path)
    {
        if (!File.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
