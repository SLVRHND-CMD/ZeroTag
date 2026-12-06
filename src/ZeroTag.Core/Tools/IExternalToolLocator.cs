using ZeroTag.Core.Models;

namespace ZeroTag.Core.Tools;

/// <summary>
/// Locates bundled local CLI tools in tools/ (or PATH) without throwing when tools are absent.
/// </summary>
public interface IExternalToolLocator
{
    string? ResolveToolPath(string toolName);

    Task<IReadOnlyList<ToolAvailabilityStatus>> ProbeAllAsync(CancellationToken cancellationToken = default);
}
