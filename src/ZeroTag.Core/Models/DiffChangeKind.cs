namespace ZeroTag.Core.Models;

/// <summary>
/// Describes how a metadata field changed between the original file and the cleaned output file.
/// </summary>
public enum DiffChangeKind
{
    Removed,
    Preserved,
    Modified,
    RemainingRisk
}
