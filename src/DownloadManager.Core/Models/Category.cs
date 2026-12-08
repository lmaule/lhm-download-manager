using System.Text.Json.Serialization;

namespace DownloadManager.Core.Models;

/// <summary>A download category: files with these extensions go into a folder of the same name.</summary>
public sealed class Category
{
    public const string Other = "Other";

    public string Name { get; set; } = "";
    public string Color { get; set; } = "#808080";
    public List<string> Extensions { get; set; } = [];

    /// <summary>Comma-separated form of <see cref="Extensions"/>, for editing in a text box.</summary>
    [JsonIgnore]
    public string ExtensionsText
    {
        get => string.Join(", ", Extensions);
        set => Extensions = value
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant())
            .Distinct()
            .ToList();
    }

    public bool Matches(string fileName) =>
        Extensions.Contains(Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant());

    public static List<Category> Defaults() =>
    [
        new() { Name = "Video", Color = "#C42B1C", ExtensionsText = "mp4, mkv, avi, mov, wmv, webm, m4v" },
        new() { Name = "Music", Color = "#8764B8", ExtensionsText = "mp3, flac, wav, aac, ogg, m4a, opus" },
        new() { Name = "Documents", Color = "#005FB8", ExtensionsText = "pdf, doc, docx, xls, xlsx, ppt, pptx, txt, epub" },
        new() { Name = "Software", Color = "#0F7B0F", ExtensionsText = "exe, msi, msix, iso, img, appx, deb, rpm" },
        new() { Name = "Compressed", Color = "#9D5D00", ExtensionsText = "zip, rar, 7z, tar, gz, xz, bz2, zst" },
        new() { Name = "Images", Color = "#00838F", ExtensionsText = "jpg, jpeg, png, gif, webp, svg, heic" },
    ];
}
