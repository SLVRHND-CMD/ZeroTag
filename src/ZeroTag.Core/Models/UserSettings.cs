namespace ZeroTag.Core.Models;

/// <summary>
/// Locally persisted user preferences for cleaning mode and output destination.
/// </summary>
public sealed record UserSettings(
    CleaningMode DefaultMode = CleaningMode.LosslessScrub,
    OutputDestinationMode OutputMode = OutputDestinationMode.CleanedSubfolder,
    string CustomOutputDirectory = "",
    bool PreserveFolderStructure = true);
