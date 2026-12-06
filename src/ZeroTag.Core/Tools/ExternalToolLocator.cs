using ZeroTag.Core.Models;

namespace ZeroTag.Core.Tools;

/// <summary>
/// Discovers exiftool, ffmpeg, and qpdf in tools/ directories or system PATH gracefully.
/// </summary>
public sealed class ExternalToolLocator : IExternalToolLocator
{
    private readonly IProcessRunner _processRunner;
    private readonly string _baseDirectory;
    private readonly bool _searchPathFallback;

    public ExternalToolLocator(
        IProcessRunner processRunner,
        string? baseDirectory = null,
        bool searchPathFallback = true)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(baseDirectory);
        _searchPathFallback = searchPathFallback;
    }

    public string? ResolveToolPath(string toolName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);

        var fileNames = OperatingSystem.IsWindows()
            ? new[] { $"{toolName}.exe", toolName }
            : new[] { toolName, $"{toolName}.exe" };

        foreach (var toolsRoot in EnumerateCandidateToolsRoots())
        {
            if (!Directory.Exists(toolsRoot))
            {
                continue;
            }

            foreach (var subDir in new[]
            {
                toolsRoot,
                Path.Combine(toolsRoot, toolName),
                Path.Combine(toolsRoot, toolName, "bin"),
                Path.Combine(toolsRoot, "bin")
            })
            {
                if (!Directory.Exists(subDir))
                {
                    continue;
                }

                foreach (var fileName in fileNames)
                {
                    var candidate = Path.Combine(subDir, fileName);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
            }
        }

        if (_searchPathFallback)
        {
            return ResolveFromPath(fileNames);
        }

        return null;
    }

    public async Task<IReadOnlyList<ToolAvailabilityStatus>> ProbeAllAsync(CancellationToken cancellationToken = default)
    {
        var specs = new[]
        {
            (
                Name: "exiftool",
                Args: (IReadOnlyList<string>)["-ver"],
                Impact: "Required for lossless JPEG/WebP/AVIF/TIFF/HEIC & PDF metadata stripping (PNG uses built-in native scrubber when missing).",
                Hint: "Place exiftool.exe (and exiftool_files/) in tools/ or tools/exiftool/."
            ),
            (
                Name: "ffmpeg",
                Args: (IReadOnlyList<string>)["-version"],
                Impact: "Required for lossless video/audio container metadata & chapter stripping (MP4, MOV, MKV, MP3, FLAC, WAV).",
                Hint: "Place ffmpeg.exe in tools/ or tools/ffmpeg/bin/."
            ),
            (
                Name: "qpdf",
                Args: (IReadOnlyList<string>)["--version"],
                Impact: "Required for Structural Deep Clean flattening of PDF incremental save revisions.",
                Hint: "Place qpdf.exe and its DLLs in tools/ or tools/qpdf/bin/."
            )
        };

        var results = new List<ToolAvailabilityStatus>(specs.Length);
        foreach (var spec in specs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var resolved = ResolveToolPath(spec.Name);
            if (resolved is null)
            {
                results.Add(new ToolAvailabilityStatus(
                    spec.Name,
                    IsAvailable: false,
                    ResolvedPath: null,
                    Version: null,
                    MissingImpact: spec.Impact,
                    SetupHint: spec.Hint));
                continue;
            }

            var version = await TryReadVersionAsync(resolved, spec.Args, cancellationToken).ConfigureAwait(false);
            results.Add(new ToolAvailabilityStatus(
                spec.Name,
                IsAvailable: true,
                ResolvedPath: resolved,
                Version: version,
                MissingImpact: spec.Impact,
                SetupHint: spec.Hint));
        }

        return results;
    }

    private async Task<string?> TryReadVersionAsync(
        string executablePath,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _processRunner
                .RunAsync(executablePath, args, TimeSpan.FromSeconds(5), cancellationToken)
                .ConfigureAwait(false);

            if (result.ExitCode != 0 || result.TimedOut)
            {
                return null;
            }

            var firstLine = result.StandardOutput
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim();
            return string.IsNullOrWhiteSpace(firstLine) ? null : firstLine;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private IEnumerable<string> EnumerateCandidateToolsRoots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = new DirectoryInfo(_baseDirectory);

        for (var depth = 0; depth < 6 && current is not null; depth++)
        {
            var candidate = Path.Combine(current.FullName, "tools");
            if (seen.Add(candidate))
            {
                yield return candidate;
            }
            current = current.Parent;
        }
    }

    private static string? ResolveFromPath(IEnumerable<string> fileNames)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim();
            if (trimmed.Length == 0 || !Directory.Exists(trimmed))
            {
                continue;
            }

            foreach (var fileName in fileNames)
            {
                var candidate = Path.Combine(trimmed, fileName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        return null;
    }
}
