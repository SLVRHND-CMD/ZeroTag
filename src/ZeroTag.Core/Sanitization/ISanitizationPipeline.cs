using ZeroTag.Core.Models;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Orchestrates file sanitization across CleaningMode strategies and executes automatic post-clean verification.
/// </summary>
public interface ISanitizationPipeline
{
    Task<FileSanitizationResult> SanitizeFileAsync(
        DiscoveredFile file,
        SanitizationOptions options,
        ISet<string>? reservedOutputPaths = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
