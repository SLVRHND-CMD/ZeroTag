using Xunit;
using ZeroTag.Core.Models;
using ZeroTag.Core.Routing;

namespace ZeroTag.Tests;

public sealed class FileTypeRouterTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Router_{Guid.NewGuid():N}");

    [Theory]
    [InlineData("photo.JPG", FileCategory.Image)]
    [InlineData("render.png", FileCategory.Image)]
    [InlineData("shot.webp", FileCategory.Image)]
    [InlineData("hdr.avif", FileCategory.Image)]
    [InlineData("scan.heic", FileCategory.Image)]
    [InlineData("doc.PDF", FileCategory.Pdf)]
    [InlineData("deck.pptx", FileCategory.OfficeOpenXml)]
    [InlineData("sheet.xlsx", FileCategory.OfficeOpenXml)]
    [InlineData("report.docx", FileCategory.OfficeOpenXml)]
    [InlineData("clip.mp4", FileCategory.Video)]
    [InlineData("song.mp3", FileCategory.Audio)]
    [InlineData("track.flac", FileCategory.Audio)]
    [InlineData("notes.md", FileCategory.PlainText)]
    [InlineData("readme.TXT", FileCategory.PlainText)]
    [InlineData("program.exe", FileCategory.Unsupported)]
    [InlineData("archive.zip", FileCategory.Unsupported)]
    [InlineData("", FileCategory.Unsupported)]
    public void GetCategory_MapsExtensionsAccurately(string fileName, FileCategory expected)
    {
        Assert.Equal(expected, FileTypeRouter.GetCategory(fileName));
    }

    [Fact]
    public async Task DiscoverAsync_RecursivelyFindsSupportedFiles_Deduplicates_AndExcludesOutputFolder()
    {
        Directory.CreateDirectory(_tempDir);
        var nestedDir = Path.Combine(_tempDir, "BatchA", "Sub");
        var excludedDir = Path.Combine(_tempDir, "CustomOut");
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(excludedDir);

        var imgPath = Path.Combine(nestedDir, "sample.png");
        var txtPath = Path.Combine(_tempDir, "BatchA", "notes.md");
        var unsupportedPath = Path.Combine(_tempDir, "BatchA", "binary.exe");
        var alreadyCleaned = Path.Combine(excludedDir, "cleaned.png");

        await File.WriteAllBytesAsync(imgPath, [1, 2, 3]);
        await File.WriteAllTextAsync(txtPath, "hello");
        await File.WriteAllBytesAsync(unsupportedPath, [0x4D, 0x5A]);
        await File.WriteAllBytesAsync(alreadyCleaned, [1, 2, 3]);

        var discovery = new FileDiscoveryService();
        var rootDrop = Path.Combine(_tempDir, "BatchA");
        var results = await discovery.DiscoverAsync(
            [rootDrop, imgPath, excludedDir],
            excludedOutputDirectory: excludedDir);

        Assert.Equal(2, results.Count);

        var discoveredPng = Assert.Single(results, r => r.FullPath == Path.GetFullPath(imgPath));
        Assert.Equal(Path.GetFullPath(rootDrop), discoveredPng.SourceRootDirectory);

        var discoveredTxt = Assert.Single(results, r => r.FullPath == Path.GetFullPath(txtPath));
        Assert.Equal(FileCategory.PlainText, discoveredTxt.Category);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
