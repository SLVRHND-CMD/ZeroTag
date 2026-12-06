namespace ZeroTag.Core.Platform;

/// <summary>
/// Describes a non-default NTFS Alternate Data Stream attached to a file on Windows.
/// </summary>
public sealed record NtfsAdsStreamInfo(
    string StreamName,
    long SizeBytes,
    string? PreviewContent);
