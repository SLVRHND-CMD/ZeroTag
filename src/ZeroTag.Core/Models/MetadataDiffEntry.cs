namespace ZeroTag.Core.Models;

/// <summary>
/// Single row in a Before/After metadata sanitization diff.
/// </summary>
public sealed record MetadataDiffEntry(
    string Group,
    string Key,
    string? BeforeValue,
    string? AfterValue,
    RiskCategory Category,
    DiffChangeKind ChangeKind);
