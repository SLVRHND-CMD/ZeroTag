using System.Buffers.Binary;
using System.Text;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Losslessly scrubs metadata, AI prompt text chunks, EXIF, C2PA/JUMBF, and trailing bytes from PNG files
/// while preserving pixel data and ICC color profiles (iCCP, sRGB, cHRM, gAMA).
/// </summary>
public sealed class PngNativeScrubber
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> PreservedChunkTypes = new(StringComparer.Ordinal)
    {
        "IHDR", "PLTE", "IDAT", "IEND",
        "tRNS", "iCCP", "sRGB", "cHRM", "gAMA", "pHYs", "bKGD", "sBIT",
        "acTL", "fcTL", "fdAT"
    };

    public async Task<IReadOnlyList<string>> ScrubLosslessAsync(
        string sourcePath,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        var (cleanedBytes, actions) = ScrubBytes(bytes);

        var parentDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        await File.WriteAllBytesAsync(outputPath, cleanedBytes, cancellationToken).ConfigureAwait(false);
        return actions;
    }

    public static (byte[] CleanedBytes, IReadOnlyList<string> Actions) ScrubBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < PngSignature.Length || !bytes[..PngSignature.Length].SequenceEqual(PngSignature))
        {
            throw new InvalidDataException("Input file is not a valid PNG image.");
        }

        using var output = new MemoryStream(bytes.Length);
        output.Write(PngSignature);

        var removedChunks = new List<string>();
        var preservedProfiles = new List<string>();
        var offset = PngSignature.Length;
        var sawIend = false;

        while (offset + 12 <= bytes.Length)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));
            if (chunkLength > int.MaxValue || offset + 12L + chunkLength > bytes.Length)
            {
                throw new InvalidDataException("PNG chunk length exceeds available file bytes.");
            }

            var totalChunkLen = 12 + (int)chunkLength;
            var chunkType = Encoding.ASCII.GetString(bytes.Slice(offset + 4, 4));
            var chunkBytes = bytes.Slice(offset, totalChunkLen);
            offset += totalChunkLen;

            if (PreservedChunkTypes.Contains(chunkType))
            {
                output.Write(chunkBytes);
                if (chunkType is "iCCP" or "sRGB")
                {
                    preservedProfiles.Add(chunkType);
                }
            }
            else
            {
                removedChunks.Add(chunkType);
            }

            if (chunkType == "IEND")
            {
                sawIend = true;
                if (offset < bytes.Length)
                {
                    removedChunks.Add($"TrailingBytes({bytes.Length - offset}B)");
                }
                break;
            }
        }

        if (!sawIend)
        {
            throw new InvalidDataException("PNG stream ended without an IEND chunk.");
        }

        var actions = new List<string>();
        if (removedChunks.Count > 0)
        {
            actions.Add($"Removed PNG metadata/trailing chunks: {string.Join(", ", removedChunks.Distinct())}");
        }
        if (preservedProfiles.Count > 0)
        {
            actions.Add($"Preserved color profile chunks: {string.Join(", ", preservedProfiles.Distinct())}");
        }

        return (output.ToArray(), actions);
    }
}
