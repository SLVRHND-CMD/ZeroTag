namespace ZeroTag.Core.Tools;

/// <summary>
/// Builds safe argument lists for ExifTool inspection and lossless metadata scrubbing.
/// </summary>
public static class ExifToolCommandBuilder
{
    public static IReadOnlyList<string> BuildInspectArgs(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return ["-j", "-G1", "-a", "-u", "-s", filePath];
    }

    /// <summary>
    /// Strips all metadata and C2PA/JUMBF boxes while preserving ICC color profiles and orientation flags.
    /// </summary>
    public static IReadOnlyList<string> BuildLosslessScrubArgs(string sourcePath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return
        [
            "-all=",
            "-JUMBF:all=",
            "-tagsFromFile",
            "@",
            "-ICC_Profile",
            "-Orientation",
            "-ColorSpaceTags",
            "-o",
            outputPath,
            sourcePath
        ];
    }

    public static IReadOnlyList<string> BuildPdfMetadataStripArgs(string sourcePath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return ["-all=", "-o", outputPath, sourcePath];
    }
}
