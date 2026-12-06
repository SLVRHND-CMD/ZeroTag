using System.Security.Cryptography;
using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.Tests;

public sealed class SanitizationPipelineTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Pipe_{Guid.NewGuid():N}");

    [Fact]
    public async Task EndToEnd_PngLossless_PreservesOriginalSha256_PreservesIcc_AndGeneratesVerifiedDiff()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "sample_ai.png");
        await File.WriteAllBytesAsync(src, TestDataFactory.CreateSamplePngWithChunks(
            includeIccProfile: true,
            includePromptChunk: true,
            includeC2paChunk: true,
            trailingBytes: "TRAILING"u8.ToArray()));

        var originalHash = ComputeSha256(src);
        var pipeline = CreatePipeline();
        var file = new DiscoveredFile(src, FileCategory.Image, new FileInfo(src).Length, null);
        var options = new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true);

        var result = await pipeline.SanitizeFileAsync(file, options);

        Assert.True(result.Success);
        Assert.True(result.IsVerifiedClean);
        Assert.NotNull(result.OutputPath);
        Assert.True(File.Exists(result.OutputPath));
        Assert.Equal(originalHash, ComputeSha256(src));

        Assert.NotNull(result.Diff);
        Assert.True(result.Diff!.RemovedCount >= 3);
        Assert.True(result.Diff.PreservedCount >= 1);
        Assert.Equal(0, result.Diff.RemainingRiskCount);
        Assert.Contains(result.Diff.Entries, e => e.ChangeKind == DiffChangeKind.Preserved && e.Key == "ProfileDescription");
        Assert.Contains(result.Diff.Entries, e => e.ChangeKind == DiffChangeKind.Removed && e.Category == RiskCategory.AiC2pa);
    }

    [Fact]
    public async Task EndToEnd_CustomOutputFolder_RoutesDocxAndMarkdownSafely()
    {
        Directory.CreateDirectory(_tempDir);
        var sourceRoot = Path.Combine(_tempDir, "ProjectDocs");
        var subDir = Path.Combine(sourceRoot, "Nested");
        var customOutput = Path.Combine(_tempDir, "SanitizedExport");
        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(customOutput);

        var docxPath = Path.Combine(subDir, "memo.docx");
        var mdPath = Path.Combine(sourceRoot, "notes.md");

        TestDataFactory.CreateSyntheticDocx(docxPath, includeWatermark: true);
        await File.WriteAllTextAsync(mdPath, "Confidential\u200B summary\u200C");

        var docxHash = ComputeSha256(docxPath);
        var mdHash = ComputeSha256(mdPath);

        var pipeline = CreatePipeline();
        var options = new SanitizationOptions(
            CleaningMode.StructuralDeepClean,
            OutputDestinationMode.CustomFolder,
            customOutput,
            PreserveFolderStructure: true);

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var docxRes = await pipeline.SanitizeFileAsync(
            new DiscoveredFile(docxPath, FileCategory.OfficeOpenXml, new FileInfo(docxPath).Length, sourceRoot),
            options,
            reserved);
        var mdRes = await pipeline.SanitizeFileAsync(
            new DiscoveredFile(mdPath, FileCategory.PlainText, new FileInfo(mdPath).Length, sourceRoot),
            options,
            reserved);

        Assert.True(docxRes.Success && docxRes.IsVerifiedClean);
        Assert.True(mdRes.Success && mdRes.IsVerifiedClean);
        Assert.Equal(Path.GetFullPath(Path.Combine(customOutput, "ProjectDocs", "Nested", "memo.docx")), docxRes.OutputPath);
        Assert.Equal(Path.GetFullPath(Path.Combine(customOutput, "ProjectDocs", "notes.md")), mdRes.OutputPath);
        Assert.Equal(docxHash, ComputeSha256(docxPath));
        Assert.Equal(mdHash, ComputeSha256(mdPath));
    }

    [Fact]
    public async Task MissingExternalTool_ReturnsGracefulErrorWithoutCrashingOrModifyingSource()
    {
        Directory.CreateDirectory(_tempDir);
        var mp4Path = Path.Combine(_tempDir, "clip.mp4");
        await File.WriteAllBytesAsync(mp4Path, [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p']);

        var pipeline = CreatePipeline();
        var result = await pipeline.SanitizeFileAsync(
            new DiscoveredFile(mp4Path, FileCategory.Video, 8, null),
            new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true));

        Assert.False(result.Success);
        Assert.False(result.IsVerifiedClean);
        Assert.Contains("ffmpeg", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(mp4Path));
    }

    [Fact]
    public async Task JsonSettingsStore_RoundTripsCustomOutputDestinationPreferences()
    {
        Directory.CreateDirectory(_tempDir);
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        var store = new JsonSettingsStore(settingsPath);

        var expected = new UserSettings(
            DefaultMode: CleaningMode.StructuralDeepClean,
            OutputMode: OutputDestinationMode.CustomFolder,
            CustomOutputDirectory: @"D:\Exports\ZeroTag",
            PreserveFolderStructure: false);

        await store.SaveAsync(expected);
        var loaded = await store.LoadAsync();

        Assert.Equal(expected, loaded);
    }

    private SanitizationPipeline CreatePipeline()
    {
        var runner = new ProcessRunner();
        var locator = new ExternalToolLocator(runner, baseDirectory: _tempDir, searchPathFallback: false);
        var ads = new Win32NtfsAdsService();

        var inspector = new CompositeMetadataInspector(
            new PngChunkInspector(),
            new JpegContainerInspector(),
            new WebpAvifMediaInspector(),
            new OpenXmlInspector(),
            new PdfNativeInspector(),
            new UnicodeWatermarkInspector(),
            new ExifToolInspector(locator, runner),
            ads);

        return new SanitizationPipeline(
            inspector,
            new OutputPathResolver(),
            locator,
            runner,
            new OpenXmlScrubber(),
            new PngNativeScrubber(),
            new UnicodeWatermarkScrubber(),
            new SkiaPixelRebuilder(),
            ads);
    }

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
