namespace ZeroTag.Core.Models;

/// <summary>
/// Represents a single metadata entry, embedded chunk, or tracking artifact discovered in a file.
/// </summary>
public sealed record MetadataField(
    string Group,
    string Key,
    string Value,
    RiskCategory Category,
    string Source);
