using System.Runtime.InteropServices;

namespace ZeroTag.Core.Platform;

/// <summary>
/// Win32 NTFS Alternate Data Stream (ADS) enumerator and stripper using kernel32 stream APIs.
/// Safely returns empty results on non-Windows platforms.
/// </summary>
public sealed class Win32NtfsAdsService : INtfsAdsService
{
    private static readonly IntPtr InvalidHandleValue = new(-1);

    public IReadOnlyList<NtfsAdsStreamInfo> EnumerateStreams(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!OperatingSystem.IsWindows() || !File.Exists(filePath))
        {
            return [];
        }

        var streams = new List<NtfsAdsStreamInfo>();
        var handle = FindFirstStreamW(filePath, 0, out var findData, 0);
        if (handle == InvalidHandleValue || handle == IntPtr.Zero)
        {
            return streams;
        }

        try
        {
            do
            {
                var streamName = ParseStreamName(findData.cStreamName);
                if (streamName is null)
                {
                    continue;
                }

                string? preview = TryReadStreamPreview(filePath, streamName);
                streams.Add(new NtfsAdsStreamInfo(streamName, findData.StreamSize, preview));
            }
            while (FindNextStreamW(handle, out findData));
        }
        finally
        {
            FindClose(handle);
        }

        return streams;
    }

    public IReadOnlyList<string> RemoveNonDefaultStreams(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!OperatingSystem.IsWindows() || !File.Exists(filePath))
        {
            return [];
        }

        var existing = EnumerateStreams(filePath);
        if (existing.Count == 0)
        {
            return [];
        }

        var removed = new List<string>();
        foreach (var stream in existing)
        {
            var adsPath = $"{filePath}:{stream.StreamName}:$DATA";
            if (DeleteFileW(adsPath) || DeleteFileW($"{filePath}:{stream.StreamName}"))
            {
                removed.Add(stream.StreamName);
            }
        }

        return removed;
    }

    /// <summary>
    /// Extracts the friendly ADS stream name from a Win32 stream string (e.g. ":Zone.Identifier:$DATA" -> "Zone.Identifier").
    /// Returns null for the default unnamed file data stream ("::$DATA").
    /// </summary>
    public static string? ParseStreamName(string? rawWin32StreamName)
    {
        if (string.IsNullOrWhiteSpace(rawWin32StreamName))
        {
            return null;
        }

        var trimmed = rawWin32StreamName.Trim();
        if (string.Equals(trimmed, "::$DATA", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (trimmed.StartsWith(':'))
        {
            trimmed = trimmed[1..];
        }

        const string dataSuffix = ":$DATA";
        if (trimmed.EndsWith(dataSuffix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^dataSuffix.Length];
        }

        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// Parses INI-like lines from a Zone.Identifier Alternate Data Stream into key-value pairs.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseZoneIdentifierContent(string? content)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content))
        {
            return result;
        }

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('[') || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            var value = line[(eqIdx + 1)..].Trim();
            if (key.Length > 0)
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static string? TryReadStreamPreview(string filePath, string streamName)
    {
        try
        {
            var adsPath = $"{filePath}:{streamName}";
            using var fs = new FileStream(adsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            Span<char> buffer = stackalloc char[512];
            var read = reader.Read(buffer);
            return read > 0 ? new string(buffer[..read]).Trim() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WIN32_FIND_STREAM_DATA
    {
        public long StreamSize;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string cStreamName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstStreamW(
        string lpFileName,
        int infoLevel,
        out WIN32_FIND_STREAM_DATA lpFindStreamData,
        uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextStreamW(
        IntPtr hFindStream,
        out WIN32_FIND_STREAM_DATA lpFindStreamData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr hFindFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string lpFileName);
}
