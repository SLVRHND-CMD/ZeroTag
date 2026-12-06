namespace ZeroTag.Core.Tools;

/// <summary>
/// Executes local CLI binaries asynchronously using safe ArgumentList parameter binding.
/// </summary>
public interface IProcessRunner
{
    Task<ProcessExecutionResult> RunAsync(
        string executablePath,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}
