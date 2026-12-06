using SkiaSharp;
using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Sanitization;

namespace ZeroTag.Tests;

public sealed class ImageInspectionAndScrubTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Img_{Guid.NewGuid():N}");

    [Fact]
    public async Task PngInspectorAndNativeScrubber_StripAiAndTrailingBytes_WhilePreservingIccProfile()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "ai_render.png");
        var dst = Path.Combine(_tempDir, "Cleaned", "ai_render.png");

        var pngBytes = TestDataFactory.CreateSamplePngWithChunks(
            width: 24,
            height: 16,
            includeIccProfile: true,
            includePromptChunk: true,
            includeC2paChunk: true,
            trailingBytes: "HIDDEN_PAYLOAD_AFTER_IEND"u8.ToArray());
        await File.WriteAllBytesAsync(src, pngBytes);

        var inspector = new PngChunkInspector();
        var beforeFields = await inspector.InspectAsync(src);

        Assert.Contains(beforeFields, f => f.Category == RiskCategory.AiC2pa);
        Assert.Contains(beforeFields, f => f.Category == RiskCategory.AiPrompt);
        Assert.Contains(beforeFields, f => f.Category == RiskCategory.HiddenRevisions && f.Key == "TrailingBytes");
        Assert.Contains(beforeFields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "ProfileDescription");

        var scrubber = new PngNativeScrubber();
        await scrubber.ScrubLosslessAsync(src, dst);

        var afterFields = await inspector.InspectAsync(dst);
        Assert.DoesNotContain(afterFields, f => RiskClassifier.IsRiskCategory(f.Category));
        Assert.Contains(afterFields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "ProfileDescription");

        using var decoded = SKBitmap.Decode(dst);
        Assert.NotNull(decoded);
        Assert.Equal(24, decoded.Width);
        Assert.Equal(16, decoded.Height);
    }

    [Fact]
    public async Task JpegInspector_DetectsApp11C2pa_PromptComment_AndTrailingBytes()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "ai_photo.jpg");

        var jpgBytes = TestDataFactory.CreateSampleJpegWithSegments(
            width: 32,
            height: 20,
            includeApp11C2pa: true,
            includeCommentPrompt: true,
            trailingBytes: [0xDE, 0xAD, 0xBE, 0xEF]);
        await File.WriteAllBytesAsync(src, jpgBytes);

        var inspector = new JpegContainerInspector();
        var fields = await inspector.InspectAsync(src);

        Assert.Contains(fields, f => f.Category == RiskCategory.AiC2pa && f.Key == "C2PA.APP11");
        Assert.Contains(fields, f => f.Category == RiskCategory.AiPrompt && f.Key == "Comment");
        Assert.Contains(fields, f => f.Category == RiskCategory.HiddenRevisions && f.Key == "TrailingBytes");
    }

    [Fact]
    public async Task SkiaPixelRebuilder_NuclearRebuild_WipesAllChunksIccAndTrailingBytes()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "nuclear_source.png");
        var dst = Path.Combine(_tempDir, "Cleaned", "nuclear_source.png");

        var pngBytes = TestDataFactory.CreateSamplePngWithChunks(
            width: 28,
            height: 18,
            includeIccProfile: true,
            includePromptChunk: true,
            includeC2paChunk: true,
            trailingBytes: [1, 2, 3, 4, 5, 6]);
        await File.WriteAllBytesAsync(src, pngBytes);

        var rebuilder = new SkiaPixelRebuilder();
        var outcome = await rebuilder.RebuildAsync(src, dst);

        Assert.False(outcome.FormatConvertedToPng);
        Assert.True(File.Exists(outcome.OutputPath));

        var afterFields = await new PngChunkInspector().InspectAsync(outcome.OutputPath);
        Assert.DoesNotContain(afterFields, f => RiskClassifier.IsRiskCategory(f.Category));
        Assert.DoesNotContain(afterFields, f => f.Key == "ProfileDescription");

        using var decoded = SKBitmap.Decode(outcome.OutputPath);
        Assert.NotNull(decoded);
        Assert.Equal(28, decoded.Width);
        Assert.Equal(18, decoded.Height);
    }

    [Fact]
    public async Task SkiaPixelRebuilder_NuclearRebuild_BakesExifOrientation6IntoPixelsAndSwapsDimensions()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "rotated_exif6.jpg");
        var dst = Path.Combine(_tempDir, "Cleaned", "rotated_exif6.jpg");

        await File.WriteAllBytesAsync(src, TestDataFactory.CreateSampleJpegWithSegments(width: 40, height: 20));

        var runner = new ZeroTag.Core.Tools.ProcessRunner();
        var locator = new ZeroTag.Core.Tools.ExternalToolLocator(runner, _tempDir, searchPathFallback: true);
        var exifTool = locator.ResolveToolPath("exiftool");
        Assert.NotNull(exifTool);

        var injectRes = await runner.RunAsync(exifTool!, ["-overwrite_original", "-EXIF:Orientation#=6", src]);
        Assert.Equal(0, injectRes.ExitCode);

        var outcome = await new SkiaPixelRebuilder().RebuildAsync(src, dst);
        Assert.False(outcome.FormatConvertedToPng);

        using var codec = SKCodec.Create(outcome.OutputPath);
        Assert.NotNull(codec);
        Assert.Equal(20, codec!.Info.Width);
        Assert.Equal(40, codec.Info.Height);
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
    }

    [Fact]
    public async Task SkiaPixelRebuilder_NuclearRebuild_ConvertsBmpToCleanPng()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "legacy.bmp");
        var requestedDst = Path.Combine(_tempDir, "Cleaned", "legacy.bmp");

        // Write valid uncompressed 24-bit 2x2 Windows BMP
        var bmp = new byte[54 + 16];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(2).CopyTo(bmp, 18);
        BitConverter.GetBytes(2).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        await File.WriteAllBytesAsync(src, bmp);

        var outcome = await new SkiaPixelRebuilder().RebuildAsync(src, requestedDst);

        Assert.True(outcome.FormatConvertedToPng);
        Assert.EndsWith(".png", outcome.OutputPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(outcome.OutputPath));
        Assert.True(File.Exists(src));

        using var decoded = SKBitmap.Decode(outcome.OutputPath);
        Assert.NotNull(decoded);
        Assert.Equal(2, decoded.Width);
        Assert.Equal(2, decoded.Height);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
