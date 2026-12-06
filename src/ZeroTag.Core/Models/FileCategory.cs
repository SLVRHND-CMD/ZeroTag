namespace ZeroTag.Core.Models;

/// <summary>
/// High-level file category used to route files through inspection and sanitization pipelines.
/// </summary>
public enum FileCategory
{
    Image,
    Pdf,
    OfficeOpenXml,
    Video,
    Audio,
    PlainText,
    Unsupported
}
