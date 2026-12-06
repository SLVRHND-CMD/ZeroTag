using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.Tests;

public sealed class NtfsAdsServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Ads_{Guid.NewGuid():N}");

    [Theory]
    [InlineData("::$DATA", null)]
    [InlineData(":Zone.Identifier:$DATA", "Zone.Identifier")]
    [InlineData(":SmartScreen:$DATA", "SmartScreen")]
    [InlineData("   ", null)]
    public void ParseStreamName_ExtractsNonDefaultStreamsOnly(string raw, string? expected)
    {
        Assert.Equal(expected, Win32NtfsAdsService.ParseStreamName(raw));
    }

    [Fact]
    public void ParseZoneIdentifierContent_ExtractsZoneIdAndUrls()
    {
        const string content = """
            [ZoneTransfer]
            ZoneId=3
            ReferrerUrl=https://example.com/ai-generator
            HostUrl=https://cdn.example.com/render.png
            """;

        var parsed = Win32NtfsAdsService.ParseZoneIdentifierContent(content);

        Assert.Equal("3", parsed["ZoneId"]);
        Assert.Equal("https://example.com/ai-generator", parsed["ReferrerUrl"]);
        Assert.Equal("https://cdn.example.com/render.png", parsed["HostUrl"]);
    }

    [Fact]
    public async Task Pipeline_StripsNtfsAdsInStructuralDeepCleanMode()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "notes.txt");
        await File.WriteAllTextAsync(src, "Clean text without watermarks");

        var fakeAds = new FakeNtfsAdsService();
        var processRunner = new ProcessRunner();
        var locator = new ExternalToolLocator(processRunner, baseDirectory: _tempDir, searchPathFallback: false);
        var inspector = new CompositeMetadataInspector(
            new PngChunkInspector(),
            new JpegContainerInspector(),
            new WebpAvifMediaInspector(),
            new OpenXmlInspector(),
            new PdfNativeInspector(),
            new UnicodeWatermarkInspector(),
            new ExifToolInspector(locator, processRunner),
            fakeAds);

        var pipeline = new SanitizationPipeline(
            inspector,
            new OutputPathResolver(),
            locator,
            processRunner,
            new OpenXmlScrubber(),
            new PngNativeScrubber(),
            new UnicodeWatermarkScrubber(),
            new SkiaPixelRebuilder(),
            fakeAds);

        var file = new DiscoveredFile(src, FileCategory.PlainText, 28, null);
        var options = new SanitizationOptions(CleaningMode.StructuralDeepClean, OutputDestinationMode.CleanedSubfolder, null, true);

        var result = await pipeline.SanitizeFileAsync(file, options);

        Assert.True(result.Success);
        Assert.True(result.IsVerifiedClean);
        Assert.Contains(result.OutputPath!, fakeAds.CleanedOutputPaths);
        Assert.Contains(result.BeforeInspection!.Fields, f => f.Category == RiskCategory.NtfsAds);
        Assert.DoesNotContain(result.AfterInspection!.Fields, f => f.Category == RiskCategory.NtfsAds);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeNtfsAdsService : INtfsAdsService
    {
        public List<string> CleanedOutputPaths { get; } = [];
        private readonly HashSet<string> _stripped = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<NtfsAdsStreamInfo> EnumerateStreams(string filePath)
        {
            if (_stripped.Contains(filePath))
            {
                return [];
            }
            return [new NtfsAdsStreamInfo("Zone.Identifier", 128, "ZoneId=3")];
        }

        public IReadOnlyList<string> RemoveNonDefaultStreams(string filePath)
        {
            _stripped.Add(filePath);
            CleanedOutputPaths.Add(filePath);
            return ["Zone.Identifier"];
        }
    }
}
