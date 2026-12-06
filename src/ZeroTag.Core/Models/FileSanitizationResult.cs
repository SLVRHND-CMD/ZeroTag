namespace ZeroTag.Core.Models;

/// <summary>
/// Complete outcome of sanitizing and post-verifying a single queued file.
/// </summary>
public sealed record FileSanitizationResult(
    string SourcePath,
    string? OutputPath,
    bool Success,
    bool IsVerifiedClean,
    MetadataInspectionResult? BeforeInspection,
    MetadataInspectionResult? AfterInspection,
    MetadataDiffResult? Diff,
    string? ErrorMessage,
    IReadOnlyList<string> Warnings);
