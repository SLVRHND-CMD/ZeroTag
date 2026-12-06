using System.Security.Cryptography;
using System.Text;
using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.Tests;

public sealed class RealCliIntegrationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_RealCli_{Guid.NewGuid():N}");
    private readonly ProcessRunner _runner = new();
    private readonly ExternalToolLocator _locator;
    private readonly SanitizationPipeline _pipeline;

    public RealCliIntegrationTests()
    {
        Directory.CreateDirectory(_tempDir);
        _locator = new ExternalToolLocator(_runner, baseDirectory: _tempDir, searchPathFallback: true);

        var ads = new Win32NtfsAdsService();
        var inspector = new CompositeMetadataInspector(
            new PngChunkInspector(),
            new JpegContainerInspector(),
            new WebpAvifMediaInspector(),
            new OpenXmlInspector(),
            new PdfNativeInspector(),
            new UnicodeWatermarkInspector(),
            new ExifToolInspector(_locator, _runner),
            ads);

        _pipeline = new SanitizationPipeline(
            inspector,
            new OutputPathResolver(),
            _locator,
            _runner,
            new OpenXmlScrubber(),
            new PngNativeScrubber(),
            new UnicodeWatermarkScrubber(),
            new SkiaPixelRebuilder(),
            ads);
    }

    [Fact]
    public async Task RealExifTool_JpegLosslessScrub_StripsGpsExifXmpC2pa_PreservesOrientation_AndVerifiesClean()
    {
        var exifTool = _locator.ResolveToolPath("exiftool");
        Assert.NotNull(exifTool);

        var src = Path.Combine(_tempDir, "dirty_gps_c2pa.jpg");
        await File.WriteAllBytesAsync(src, TestDataFactory.CreateSampleJpegWithSegments(
            width: 40,
            height: 20,
            includeApp11C2pa: true,
            includeCommentPrompt: true,
            trailingBytes: "TRAILING_BYTES"u8.ToArray()));

        var injectRes = await _runner.RunAsync(exifTool!, [
            "-overwrite_original",
            "-EXIF:Make=Canon",
            "-EXIF:Model=EOS R5",
            "-EXIF:GPSLatitude=37.7749",
            "-EXIF:GPSLongitude=-122.4194",
            "-EXIF:Orientation#=6",
            "-XMP:DigitalSourceType=trainedAlgorithmicMedia",
            "-XMP:CreatorTool=Midjourney",
            src
        ]);
        Assert.Equal(0, injectRes.ExitCode);

        var originalHash = ComputeSha256(src);
        var file = new DiscoveredFile(src, FileCategory.Image, new FileInfo(src).Length, null);
        var options = new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true);

        var result = await _pipeline.SanitizeFileAsync(file, options);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean, $"Residual risks: {string.Join(", ", result.AfterInspection?.Fields.Select(f => $"{f.Group}:{f.Key}={f.Value}") ?? [])}");
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.NotNull(result.OutputPath);
        Assert.True(File.Exists(result.OutputPath));

        Assert.Contains(result.BeforeInspection!.Fields, f => f.Key == "Make");
        Assert.Contains(result.BeforeInspection.Fields, f => f.Category == RiskCategory.AiC2pa);
        Assert.Contains(result.AfterInspection!.Fields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "Orientation");
        Assert.DoesNotContain(result.AfterInspection.Fields, f => f.Key is "Make" or "Model" or "GPSLatitude" or "TrailingBytes");
        Assert.Contains(result.Diff!.Entries, e => e.ChangeKind == DiffChangeKind.Preserved && e.Key == "Orientation");
    }

    [Fact]
    public async Task RealExifTool_PngLosslessScrub_StripsPromptC2paAndTrailingBytes_PreservesIcc_AndVerifiesClean()
    {
        var exifTool = _locator.ResolveToolPath("exiftool");
        Assert.NotNull(exifTool);

        var src = Path.Combine(_tempDir, "dirty_ai.png");
        await File.WriteAllBytesAsync(src, TestDataFactory.CreateSamplePngWithChunks(
            width: 32,
            height: 24,
            includeIccProfile: true,
            includePromptChunk: true,
            includeC2paChunk: true,
            trailingBytes: "SECRET_TAIL"u8.ToArray()));

        var injectRes = await _runner.RunAsync(exifTool!, [
            "-overwrite_original",
            "-EXIF:Orientation#=1",
            src
        ]);
        Assert.Equal(0, injectRes.ExitCode);

        var originalHash = ComputeSha256(src);
        var file = new DiscoveredFile(src, FileCategory.Image, new FileInfo(src).Length, null);
        var options = new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true);

        var result = await _pipeline.SanitizeFileAsync(file, options);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean, $"Residual fields: {string.Join(", ", result.AfterInspection?.Fields.Where(f => RiskClassifier.IsRiskCategory(f.Category)).Select(f => $"{f.Group}:{f.Key}") ?? [])}");
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.Contains(result.AfterInspection!.Fields, f => f.Category == RiskCategory.PreservedProfile && (f.Key == "ProfileDescription" || f.Key == "Orientation"));
    }

    [Fact]
    public async Task RealExifTool_WebpLosslessScrub_StripsExifAndXmp_PreservesOrientation_AndVerifiesClean()
    {
        var ffmpeg = _locator.ResolveToolPath("ffmpeg");
        var exifTool = _locator.ResolveToolPath("exiftool");
        Assert.NotNull(ffmpeg);
        Assert.NotNull(exifTool);

        var src = Path.Combine(_tempDir, "dirty_ai.webp");
        var genRes = await _runner.RunAsync(ffmpeg!, [
            "-y", "-v", "error", "-f", "lavfi", "-i", "color=c=purple:s=32x24:d=0.1", "-frames:v", "1", src
        ]);
        Assert.Equal(0, genRes.ExitCode);

        var injectRes = await _runner.RunAsync(exifTool!, [
            "-overwrite_original",
            "-EXIF:Make=Sony",
            "-EXIF:Orientation#=6",
            "-XMP:DigitalSourceType=trainedAlgorithmicMedia",
            src
        ]);
        Assert.Equal(0, injectRes.ExitCode);

        var originalHash = ComputeSha256(src);
        var result = await _pipeline.SanitizeFileAsync(
            new DiscoveredFile(src, FileCategory.Image, new FileInfo(src).Length, null),
            new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean);
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.Contains(result.AfterInspection!.Fields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "Orientation");
    }

    [Fact]
    public async Task RealExifToolAndQpdf_PdfStructuralDeepClean_FlattensRevisionsStripsInfoAndXmp_AndPassesQpdfCheck()
    {
        var exifTool = _locator.ResolveToolPath("exiftool");
        var qpdf = _locator.ResolveToolPath("qpdf");
        Assert.NotNull(exifTool);
        Assert.NotNull(qpdf);

        var src = Path.Combine(_tempDir, "multi_rev.pdf");
        await File.WriteAllBytesAsync(src, BuildMultiRevisionPdfBytes());
        var originalHash = ComputeSha256(src);

        var result = await _pipeline.SanitizeFileAsync(
            new DiscoveredFile(src, FileCategory.Pdf, new FileInfo(src).Length, null),
            new SanitizationOptions(CleaningMode.StructuralDeepClean, OutputDestinationMode.CleanedSubfolder, null, true));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean, $"Residual fields: {string.Join(", ", result.AfterInspection?.Fields.Select(f => $"{f.Group}:{f.Key}={f.Value}") ?? [])}");
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.Contains(result.BeforeInspection!.Fields, f => f.Key == "IncrementalSave");
        Assert.Contains(result.BeforeInspection.Fields, f => f.Key == "Author");

        var outputBytes = await File.ReadAllBytesAsync(result.OutputPath!);
        var outputAscii = Encoding.Latin1.GetString(outputBytes);
        Assert.DoesNotContain("Secret AI Author", outputAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("ComfyUI PDF", outputAscii, StringComparison.Ordinal);
        Assert.DoesNotContain("xmpmeta", outputAscii, StringComparison.Ordinal);

        var checkRes = await _runner.RunAsync(qpdf!, ["--check", result.OutputPath!]);
        Assert.Equal(0, checkRes.ExitCode);
    }

    [Fact]
    public async Task RealFfmpeg_Mp4LosslessScrub_StripsContainerMetadata_AndVerifiesClean()
    {
        var ffmpeg = _locator.ResolveToolPath("ffmpeg");
        Assert.NotNull(ffmpeg);

        var src = Path.Combine(_tempDir, "ai_clip.mp4");
        var genRes = await _runner.RunAsync(ffmpeg!, [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=blue:s=64x64:d=0.4",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=0.4",
            "-c:v", "libx264", "-c:a", "aac",
            "-metadata", "title=AI Scene",
            "-metadata", "artist=Runway Gen-3",
            "-metadata", "comment=Steps: 20, Seed: 42",
            src
        ]);
        Assert.Equal(0, genRes.ExitCode);
        var originalHash = ComputeSha256(src);

        var result = await _pipeline.SanitizeFileAsync(
            new DiscoveredFile(src, FileCategory.Video, new FileInfo(src).Length, null),
            new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean, $"Residual MP4 fields: {string.Join(", ", result.AfterInspection?.Fields.Select(f => $"{f.Group}:{f.Key}={f.Value}") ?? [])}");
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.NotEmpty(result.BeforeInspection!.DetectedRisks);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    [InlineData("wav")]
    public async Task RealFfmpeg_AudioLosslessScrub_StripsAiTags_AndVerifiesClean(string ext)
    {
        var ffmpeg = _locator.ResolveToolPath("ffmpeg");
        Assert.NotNull(ffmpeg);

        var src = Path.Combine(_tempDir, $"ai_track.{ext}");
        var genRes = await _runner.RunAsync(ffmpeg!, [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=0.4",
            "-metadata", "title=AI Melody",
            "-metadata", "artist=Suno AI",
            "-metadata", "comment=Generated by Suno",
            src
        ]);
        Assert.Equal(0, genRes.ExitCode);
        var originalHash = ComputeSha256(src);

        var result = await _pipeline.SanitizeFileAsync(
            new DiscoveredFile(src, FileCategory.Audio, new FileInfo(src).Length, null),
            new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsVerifiedClean, $"Residual {ext} fields: {string.Join(", ", result.AfterInspection?.Fields.Select(f => $"{f.Group}:{f.Key}={f.Value}") ?? [])}");
        Assert.Equal(originalHash, ComputeSha256(src));
        Assert.NotEmpty(result.BeforeInspection!.DetectedRisks);

        if (ext == "mp3")
        {
            var header = (await File.ReadAllBytesAsync(result.OutputPath!))[..3];
            Assert.False(header.AsSpan().SequenceEqual("ID3"u8));
        }
    }

    private static byte[] BuildMultiRevisionPdfBytes()
    {
        const string xmp = """
            <?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/">
              <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:Iptc4xmpExt="http://iptc.org/std/Iptc4xmpExt/2008-02-29/">
                  <Iptc4xmpExt:DigitalSourceType>trainedAlgorithmicMedia</Iptc4xmpExt:DigitalSourceType>
                </rdf:Description>
              </rdf:RDF>
            </x:xmpmeta>
            <?xpacket end="w"?>
            """;

        var objs = new[]
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R /Metadata 5 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>\nendobj\n",
            "4 0 obj\n<< /Author (Secret AI Author) /Creator (ComfyUI PDF) /Producer (SecretPro) /Title (Confidential) >>\nendobj\n",
            $"5 0 obj\n<< /Type /Metadata /Subtype /XML /Length {Encoding.ASCII.GetByteCount(xmp)} >>\nstream\n{xmp}\nendstream\nendobj\n"
        };

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var obj in objs)
        {
            offsets.Add(Encoding.Latin1.GetByteCount(sb.ToString()));
            sb.Append(obj);
        }

        var xref1 = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objs.Length + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets.Skip(1))
        {
            sb.Append($"{off:D10} 00000 n \n");
        }
        sb.Append($"trailer\n<< /Size {objs.Length + 1} /Root 1 0 R /Info 4 0 R >>\nstartxref\n{xref1}\n%%EOF\n");

        var incOff = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append("4 0 obj\n<< /Author (Secret AI Author v2) /Creator (ComfyUI PDF) >>\nendobj\n");
        var xref2 = Encoding.Latin1.GetByteCount(sb.ToString());
        sb.Append($"xref\n4 1\n{incOff:D10} 00000 n \ntrailer\n<< /Size {objs.Length + 1} /Root 1 0 R /Info 4 0 R /Prev {xref1} >>\nstartxref\n{xref2}\n%%EOF\n");

        return Encoding.Latin1.GetBytes(sb.ToString());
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
