namespace ZeroTag.Core.Models;

/// <summary>
/// Full Before/After comparison generated after cleaning and post-clean verification scanning.
/// </summary>
public sealed record MetadataDiffResult(
    IReadOnlyList<MetadataDiffEntry> Entries,
    int RemovedCount,
    int PreservedCount,
    int RemainingRiskCount,
    IReadOnlyList<string> ActionsPerformed,
    bool IsVerifiedClean);
