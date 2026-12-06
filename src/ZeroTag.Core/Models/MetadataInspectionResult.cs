namespace ZeroTag.Core.Models;

/// <summary>
/// Aggregated result of inspecting a single file for metadata, AI provenance, hidden revisions, and tracking streams.
/// </summary>
public sealed record MetadataInspectionResult(
    string FilePath,
    FileCategory Category,
    long FileSizeBytes,
    IReadOnlyList<MetadataField> Fields,
    IReadOnlyList<RiskCategory> DetectedRisks,
    IReadOnlyList<string> Notices);
