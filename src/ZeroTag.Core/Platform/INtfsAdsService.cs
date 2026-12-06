namespace ZeroTag.Core.Platform;

/// <summary>
/// Inspects and removes Windows NTFS Alternate Data Streams (such as Zone.Identifier).
/// </summary>
public interface INtfsAdsService
{
    IReadOnlyList<NtfsAdsStreamInfo> EnumerateStreams(string filePath);

    IReadOnlyList<string> RemoveNonDefaultStreams(string filePath);
}
