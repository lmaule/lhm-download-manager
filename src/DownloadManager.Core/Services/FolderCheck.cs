namespace DownloadManager.Core.Services;

/// <summary>Checks a folder can be used for downloads before the settings accept it.</summary>
public static class FolderCheck
{
    /// <summary>
    /// Returns null if downloads can be saved in <paramref name="folder"/> (creating it if
    /// needed), or a short explanation of why not.
    /// </summary>
    public static string? Problem(string folder)
    {
        folder = folder.Trim();
        if (folder.Length == 0) return "Choose a folder to save downloads in.";
        if (!Path.IsPathFullyQualified(folder)) return "Use a full path, such as C:\\Users\\you\\Downloads.";

        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".dm-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "Download Manager isn't allowed to save files in that folder.";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return $"That folder can't be used: {ex.Message}";
        }
    }
}
