namespace ZeroTag.Core.Models;

/// <summary>
/// Per-run options controlling cleaning intensity and output routing.
/// </summary>
public sealed record SanitizationOptions(
    CleaningMode Mode,
    OutputDestinationMode OutputMode,
    string? CustomOutputDirectory,
    bool PreserveFolderStructure,
    int NuclearJpegQuality = 92);
