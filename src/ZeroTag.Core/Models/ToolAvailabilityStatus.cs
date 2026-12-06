namespace ZeroTag.Core.Models;

/// <summary>
/// Availability status for an optional local CLI dependency (exiftool, ffmpeg, qpdf).
/// </summary>
public sealed record ToolAvailabilityStatus(
    string ToolName,
    bool IsAvailable,
    string? ResolvedPath,
    string? Version,
    string MissingImpact,
    string SetupHint);
