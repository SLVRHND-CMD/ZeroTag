using Xunit;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;

namespace ZeroTag.Tests;

public sealed class OutputPathResolverTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Output_{Guid.NewGuid():N}");
    private readonly OutputPathResolver _resolver = new();

    [Fact]
    public void ResolveOutputPath_DefaultCleanedSubfolder_UsesCleanedNextToSource()
    {
        var sourceDir = Path.Combine(_tempDir, "Photos");
        Directory.CreateDirectory(sourceDir);
        var sourceFile = Path.Combine(sourceDir, "portrait.png");
        File.WriteAllBytes(sourceFile, [1, 2, 3]);

        var file = new DiscoveredFile(sourceFile, FileCategory.Image, 3, null);
        var options = new SanitizationOptions(CleaningMode.LosslessScrub, OutputDestinationMode.CleanedSubfolder, null, true);

        var output = _resolver.ResolveOutputPath(file, options);
        var expected = Path.GetFullPath(Path.Combine(sourceDir, "Cleaned", "portrait.png"));

        Assert.Equal(expected, output);
        Assert.NotEqual(Path.GetFullPath(sourceFile), output);
    }

    [Fact]
    public void ResolveOutputPath_CustomFolder_PreservesFolderStructureWhenEnabled()
    {
        var root = Path.Combine(_tempDir, "DroppedShoot");
        var subDir = Path.Combine(root, "2026", "Selects");
        var customOut = Path.Combine(_tempDir, "ExportOut");
        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(customOut);

        var sourceFile = Path.Combine(subDir, "frame.jpg");
        File.WriteAllBytes(sourceFile, [1, 2, 3]);

        var file = new DiscoveredFile(sourceFile, FileCategory.Image, 3, root);
        var options = new SanitizationOptions(
            CleaningMode.LosslessScrub,
            OutputDestinationMode.CustomFolder,
            customOut,
            PreserveFolderStructure: true);

        var output = _resolver.ResolveOutputPath(file, options);
        var expected = Path.GetFullPath(Path.Combine(customOut, "DroppedShoot", "2026", "Selects", "frame.jpg"));

        Assert.Equal(expected, output);
    }

    [Fact]
    public void ResolveOutputPath_CustomFolderFlat_HandlesCollisionsWithIncrementingSuffixes()
    {
        var customOut = Path.Combine(_tempDir, "FlatOut");
        Directory.CreateDirectory(customOut);

        var file1 = new DiscoveredFile(Path.Combine(_tempDir, "a", "dup.png"), FileCategory.Image, 10, Path.Combine(_tempDir, "a"));
        var file2 = new DiscoveredFile(Path.Combine(_tempDir, "b", "dup.png"), FileCategory.Image, 10, Path.Combine(_tempDir, "b"));
        var existingOnDisk = Path.Combine(customOut, "dup_2.png");
        File.WriteAllBytes(existingOnDisk, [9]);

        var options = new SanitizationOptions(
            CleaningMode.LosslessScrub,
            OutputDestinationMode.CustomFolder,
            customOut,
            PreserveFolderStructure: false);

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var out1 = _resolver.ResolveOutputPath(file1, options, reserved);
        var out2 = _resolver.ResolveOutputPath(file2, options, reserved);

        Assert.Equal(Path.GetFullPath(Path.Combine(customOut, "dup.png")), out1);
        Assert.Equal(Path.GetFullPath(Path.Combine(customOut, "dup_3.png")), out2);
    }

    [Fact]
    public void ResolveOutputPath_ThrowsIfCustomFolderWouldResolveToSourceFile()
    {
        var dir = Path.Combine(_tempDir, "SameDir");
        Directory.CreateDirectory(dir);
        var sourceFile = Path.Combine(dir, "locked.png");
        // Note: file does NOT exist yet at candidate path, so collision suffix wouldn't trigger unless guarded!
        var file = new DiscoveredFile(sourceFile, FileCategory.Image, 10, null);
        var options = new SanitizationOptions(
            CleaningMode.LosslessScrub,
            OutputDestinationMode.CustomFolder,
            dir,
            PreserveFolderStructure: false);

        Assert.Throws<InvalidOperationException>(() => _resolver.ResolveOutputPath(file, options));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
