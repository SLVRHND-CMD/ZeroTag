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

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
