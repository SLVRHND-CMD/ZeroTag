namespace ZeroTag.Core.Models;

/// <summary>
/// Represents a supported source file queued for inspection and sanitization.
/// </summary>
public sealed record DiscoveredFile(
    string FullPath,
    FileCategory Category,
    long SizeBytes,
    string? SourceRootDirectory);
