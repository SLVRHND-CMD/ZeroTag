using System.Text;
using ZeroTag.Core.Inspection;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Strips invisible Unicode watermark characters while preserving valid emoji ZWJ and VS16 sequences.
/// </summary>
public sealed class UnicodeWatermarkScrubber
{
    public static (string CleanedText, int RemovedCount) StripWatermarks(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Length == 0)
        {
            return (string.Empty, 0);
        }

        var runes = input.EnumerateRunes().ToArray();
        var sb = new StringBuilder(input.Length);
        var removedCount = 0;

        for (var i = 0; i < runes.Length; i++)
        {
            if (UnicodeWatermarkInspector.IsWatermarkCodePoint(runes, i, out _))
            {
                removedCount++;
                continue;
            }

            sb.Append(runes[i].ToString());
        }

        return (sb.ToString(), removedCount);
    }

    public async Task<int> ScrubFileAsync(
        string sourcePath,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        string original;
        await using (var readStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true))
        using (var reader = new StreamReader(readStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            original = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        var (cleaned, removedCount) = StripWatermarks(original);

        var parentDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        await using var writeStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await using var writer = new StreamWriter(writeStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        await writer.WriteAsync(cleaned.AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);

        return removedCount;
    }
}
