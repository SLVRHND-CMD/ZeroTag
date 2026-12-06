namespace ZeroTag.Core.Models;

/// <summary>
/// Controls how aggressively ZeroTag sanitizes metadata, hidden document structures, and pixel containers.
/// </summary>
public enum CleaningMode
{
    LosslessScrub,
    StructuralDeepClean,
    NuclearRebuild
}
