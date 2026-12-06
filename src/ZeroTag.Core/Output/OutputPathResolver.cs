using ZeroTag.Core.Models;

namespace ZeroTag.Core.Output;

/// <summary>
/// Resolves safe, collision-free output file paths and strictly enforces that source files are never overwritten.
/// </summary>
public sealed class OutputPathResolver
{
    public const string DefaultSubfolderName = "Cleaned";

    public string ResolveOutputPath(
        DiscoveredFile file,
        SanitizationOptions options,
        ISet<string>? reservedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(options);

        var canonicalSource = Path.GetFullPath(file.FullPath);
        var sourceDirectory = Path.GetDirectoryName(canonicalSource)
            ?? throw new InvalidOperationException($"Cannot determine parent directory for '{canonicalSource}'.");
        var fileName = Path.GetFileName(canonicalSource);

        string targetDirectory = options.OutputMode switch
        {
            OutputDestinationMode.CleanedSubfolder => Path.Combine(sourceDirectory, DefaultSubfolderName),
            OutputDestinationMode.CustomFolder => ResolveCustomDirectory(sourceDirectory, file.SourceRootDirectory, options),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.OutputMode, "Unsupported output destination mode.")
        };

        var canonicalTargetDirectory = Path.GetFullPath(targetDirectory);
        var candidate = BuildUniqueCandidatePath(canonicalTargetDirectory, fileName, reservedPaths);
        var canonicalOutput = Path.GetFullPath(candidate);

        if (string.Equals(canonicalSource, canonicalOutput, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Safety violation prevented: resolved output path '{canonicalOutput}' matches source path '{canonicalSource}'.");
        }

        reservedPaths?.Add(canonicalOutput);
        return canonicalOutput;
    }

    private static string ResolveCustomDirectory(
        string sourceDirectory,
        string? sourceRootDirectory,
        SanitizationOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.CustomOutputDirectory))
        {
            throw new InvalidOperationException("Custom output folder is selected, but no destination directory has been configured.");
        }

        var customBase = Path.GetFullPath(options.CustomOutputDirectory);
        if (!options.PreserveFolderStructure || string.IsNullOrWhiteSpace(sourceRootDirectory))
        {
            return customBase;
        }

        var canonicalRoot = Path.GetFullPath(sourceRootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootFolderName = Path.GetFileName(canonicalRoot);
        var relativeDirectory = Path.GetRelativePath(canonicalRoot, sourceDirectory);

        if (string.IsNullOrWhiteSpace(relativeDirectory) ||
            relativeDirectory == "." ||
            IsEscapingRelativePath(relativeDirectory))
        {
            return string.IsNullOrWhiteSpace(rootFolderName)
                ? customBase
                : Path.Combine(customBase, SanitizeSegment(rootFolderName));
        }

        var safeSegments = relativeDirectory
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Where(static s => s is not "." and not "..")
            .Select(SanitizeSegment)
            .ToArray();

        var pathParts = new List<string> { customBase };
        if (!string.IsNullOrWhiteSpace(rootFolderName))
        {
            pathParts.Add(SanitizeSegment(rootFolderName));
        }
        pathParts.AddRange(safeSegments);

        return Path.Combine([.. pathParts]);
    }

    private static bool IsEscapingRelativePath(string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            return true;
        }

        var firstSegment = relativePath
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        return string.Equals(firstSegment, "..", StringComparison.Ordinal);
    }

    private static string SanitizeSegment(string segment)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = segment.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }

    private static string BuildUniqueCandidatePath(
        string targetDirectory,
        string fileName,
        ISet<string>? reservedPaths)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        var candidate = Path.GetFullPath(Path.Combine(targetDirectory, fileName));
        if (!IsOccupied(candidate, reservedPaths))
        {
            return candidate;
        }

        var suffix = 2;
        while (true)
        {
            candidate = Path.GetFullPath(Path.Combine(targetDirectory, $"{stem}_{suffix}{extension}"));
            if (!IsOccupied(candidate, reservedPaths))
            {
                return candidate;
            }
            suffix++;
        }
    }

    private static bool IsOccupied(
        string candidatePath,
        ISet<string>? reservedPaths)
    {
        if (File.Exists(candidatePath))
        {
            return true;
        }

        if (reservedPaths is not null && reservedPaths.Contains(candidatePath))
        {
            return true;
        }

        return false;
    }
}
