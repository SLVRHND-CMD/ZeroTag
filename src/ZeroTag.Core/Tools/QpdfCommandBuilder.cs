namespace ZeroTag.Core.Tools;

/// <summary>
/// Builds safe argument lists for QPDF structural deep cleaning to flatten incremental save history.
/// </summary>
public static class QpdfCommandBuilder
{
    public static IReadOnlyList<string> BuildDeepCleanArgs(string sourcePath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return
        [
            "--object-streams=generate",
            "--remove-unreferenced-resources=yes",
            "--linearize",
            sourcePath,
            outputPath
        ];
    }
}
