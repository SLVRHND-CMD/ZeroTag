namespace ZeroTag.Core.Tools;

/// <summary>
/// Builds safe argument lists for lossless FFmpeg media stream copying with metadata and chapter removal.
/// </summary>
public static class FfmpegCommandBuilder
{
    private static readonly HashSet<string> FastStartExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4a", ".m4v"
    };

    public static IReadOnlyList<string> BuildLosslessStripArgs(string sourcePath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var args = new List<string>
        {
            "-y",
            "-nostdin",
            "-v",
            "error",
            "-i",
            sourcePath,
            "-map",
            "0",
            "-map_metadata",
            "-1",
            "-map_chapters",
            "-1",
            "-c",
            "copy",
            "-fflags",
            "+bitexact"
        };

        var ext = Path.GetExtension(outputPath);
        if (FastStartExtensions.Contains(ext))
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }
        else if (ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("-id3v2_version");
            args.Add("0");
            args.Add("-write_id3v1");
            args.Add("0");
        }

        args.Add(outputPath);
        return args;
    }
}
