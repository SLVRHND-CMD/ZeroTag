using ZeroTag.Core.Models;

namespace ZeroTag.Core.Routing;

/// <summary>
/// Maps file extensions to supported ZeroTag sanitization categories.
/// </summary>
public static class FileTypeRouter
{
    private static readonly Dictionary<string, FileCategory> ExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Images
        [".jpg"] = FileCategory.Image,
        [".jpeg"] = FileCategory.Image,
        [".png"] = FileCategory.Image,
        [".webp"] = FileCategory.Image,
        [".avif"] = FileCategory.Image,
        [".tif"] = FileCategory.Image,
        [".tiff"] = FileCategory.Image,
        [".gif"] = FileCategory.Image,
        [".bmp"] = FileCategory.Image,
        [".heic"] = FileCategory.Image,
        [".heif"] = FileCategory.Image,

        // PDF
        [".pdf"] = FileCategory.Pdf,

        // Office OpenXML
        [".docx"] = FileCategory.OfficeOpenXml,
        [".xlsx"] = FileCategory.OfficeOpenXml,
        [".pptx"] = FileCategory.OfficeOpenXml,

        // Video
        [".mp4"] = FileCategory.Video,
        [".mov"] = FileCategory.Video,
        [".mkv"] = FileCategory.Video,
        [".webm"] = FileCategory.Video,
        [".avi"] = FileCategory.Video,
        [".m4v"] = FileCategory.Video,

        // Audio
        [".mp3"] = FileCategory.Audio,
        [".wav"] = FileCategory.Audio,
        [".flac"] = FileCategory.Audio,
        [".m4a"] = FileCategory.Audio,
        [".ogg"] = FileCategory.Audio,
        [".aac"] = FileCategory.Audio,
        [".opus"] = FileCategory.Audio,

        // Plain Text / Markup
        [".txt"] = FileCategory.PlainText,
        [".md"] = FileCategory.PlainText,
        [".markdown"] = FileCategory.PlainText,
        [".csv"] = FileCategory.PlainText,
        [".json"] = FileCategory.PlainText,
        [".html"] = FileCategory.PlainText,
        [".htm"] = FileCategory.PlainText,
        [".xml"] = FileCategory.PlainText,
        [".rtf"] = FileCategory.PlainText,
    };

    public static IReadOnlyList<string> AllSupportedExtensions { get; } =
        ExtensionMap.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    public static FileCategory GetCategory(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return FileCategory.Unsupported;
        }

        var ext = Path.GetExtension(filePath);
        if (string.IsNullOrEmpty(ext))
        {
            return FileCategory.Unsupported;
        }

        return ExtensionMap.TryGetValue(ext, out var category)
            ? category
            : FileCategory.Unsupported;
    }

    public static bool IsSupported(string? filePath) => GetCategory(filePath) != FileCategory.Unsupported;
}
