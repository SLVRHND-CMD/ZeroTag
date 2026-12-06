using ZeroTag.Core.Models;

namespace ZeroTag.Core.Routing;

/// <summary>
/// Recursively discovers supported files from dropped or browsed files and directories off the UI thread.
/// </summary>
public sealed class FileDiscoveryService
{
    public Task<IReadOnlyList<DiscoveredFile>> DiscoverAsync(
        IEnumerable<string> inputPaths,
        string? excludedOutputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputPaths);
        var pathSnapshot = inputPaths.ToArray();

        return Task.Run<IReadOnlyList<DiscoveredFile>>(() =>
        {
            var results = new List<DiscoveredFile>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalizedExcluded = NormalizeDirectoryPrefix(excludedOutputDirectory);

            foreach (var rawPath in pathSnapshot)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(rawPath);
                }
                catch (Exception)
                {
                    continue;
                }

                if (File.Exists(fullPath))
                {
                    TryAddFile(fullPath, sourceRootDirectory: null, normalizedExcluded, seenPaths, results);
                }
                else if (Directory.Exists(fullPath))
                {
                    var normalizedRoot = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var enumOptions = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.System
                    };

                    foreach (var filePath in Directory.EnumerateFiles(normalizedRoot, "*", enumOptions))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        TryAddFile(filePath, normalizedRoot, normalizedExcluded, seenPaths, results);
                    }
                }
            }

            return results;
        }, cancellationToken);
    }

    private static void TryAddFile(
        string filePath,
        string? sourceRootDirectory,
        string? normalizedExcludedDirectory,
        ISet<string> seenPaths,
        ICollection<DiscoveredFile> results)
    {
        var fullPath = Path.GetFullPath(filePath);

        if (normalizedExcludedDirectory is not null &&
            fullPath.StartsWith(normalizedExcludedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var category = FileTypeRouter.GetCategory(fullPath);
        if (category == FileCategory.Unsupported)
        {
            return;
        }

        if (!seenPaths.Add(fullPath))
        {
            return;
        }

        long sizeBytes = 0;
        try
        {
            sizeBytes = new FileInfo(fullPath).Length;
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        results.Add(new DiscoveredFile(fullPath, category, sizeBytes, sourceRootDirectory));
    }

    private static string? NormalizeDirectoryPrefix(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(directoryPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full + Path.DirectorySeparatorChar;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
