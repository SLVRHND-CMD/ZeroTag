namespace ZeroTag.Core.Tools;

/// <summary>
/// Captures the exit code and buffered outputs from an external CLI invocation.
/// </summary>
public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut);
