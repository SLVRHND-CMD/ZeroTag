using Xunit;
using ZeroTag.Core.Tools;

namespace ZeroTag.Tests;

public sealed class CliCommandBuilderTests
{
    [Fact]
    public void ExifTool_LosslessScrubArgs_PreserveIccAndOrientation_AndStripAllAndJumbf()
    {
        var src = "/tmp/in/photo & calc.exe; \"test\" $(whoami).jpg";
        var dst = "/tmp/out/photo & calc.exe; \"test\" $(whoami).jpg";

        var args = ExifToolCommandBuilder.BuildLosslessScrubArgs(src, dst);

        Assert.Contains("-all=", args);
        Assert.Contains("-JUMBF:all=", args);
        Assert.Contains("-tagsFromFile", args);
        Assert.Contains("@", args);
        Assert.Contains("-ICC_Profile", args);
        Assert.Contains("-Orientation", args);
        Assert.Contains("-o", args);

        // Shell metacharacters must stay unsplit literal items for ProcessStartInfo.ArgumentList
        Assert.Equal(dst, args[^2]);
        Assert.Equal(src, args[^1]);
    }

    [Fact]
    public void Ffmpeg_LosslessStripArgs_DisableMetadataAndChaptersWithoutReencoding()
    {
        var args = FfmpegCommandBuilder.BuildLosslessStripArgs("/in/clip (final).mp4", "/out/clip (final).mp4");

        Assert.Contains("-map_metadata", args);
        Assert.Contains("-1", args);
        Assert.Contains("-map_chapters", args);
        Assert.Contains("-c", args);
        Assert.Contains("copy", args);
        Assert.Contains("-movflags", args);
        Assert.Contains("+faststart", args);
        Assert.Equal("/out/clip (final).mp4", args[^1]);

        var mp3Args = FfmpegCommandBuilder.BuildLosslessStripArgs("/in/song.mp3", "/out/song.mp3");
        Assert.Contains("-id3v2_version", mp3Args);
        Assert.Contains("0", mp3Args);
        Assert.Contains("-write_id3v1", mp3Args);
    }

    [Fact]
    public void Qpdf_DeepCleanArgs_FlattenStreamsAndLinearize()
    {
        var args = QpdfCommandBuilder.BuildDeepCleanArgs("/in/report; rm -rf.pdf", "/out/report; rm -rf.pdf");

        Assert.Equal(
            [
                "--object-streams=generate",
                "--remove-unreferenced-resources=yes",
                "--linearize",
                "/in/report; rm -rf.pdf",
                "/out/report; rm -rf.pdf"
            ],
            args);
    }

    [Fact]
    public async Task ExternalToolLocator_GracefullyReportsMissingToolsWithoutThrowing()
    {
        var emptyBase = Path.Combine(Path.GetTempPath(), $"ZeroTag_NoTools_{Guid.NewGuid():N}");
        Directory.CreateDirectory(emptyBase);
        try
        {
            var locator = new ExternalToolLocator(new ProcessRunner(), baseDirectory: emptyBase, searchPathFallback: false);
            var statuses = await locator.ProbeAllAsync();

            Assert.Equal(3, statuses.Count);
            Assert.All(statuses, s =>
            {
                Assert.False(s.IsAvailable);
                Assert.Null(s.ResolvedPath);
                Assert.False(string.IsNullOrWhiteSpace(s.SetupHint));
            });
        }
        finally
        {
            Directory.Delete(emptyBase, recursive: true);
        }
    }
}
