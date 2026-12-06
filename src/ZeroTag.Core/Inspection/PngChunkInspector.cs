using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Inspects PNG chunks (tEXt, zTXt, iTXt, eXIf, caBX/c2pa, iCCP, tIME) and trailing bytes after IEND.
/// </summary>
public sealed class PngChunkInspector
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<IReadOnlyList<MetadataField>> InspectAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }

        return InspectBytes(bytes);
    }

    public static IReadOnlyList<MetadataField> InspectBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < PngSignature.Length || !bytes[..PngSignature.Length].SequenceEqual(PngSignature))
        {
            return [];
        }

        var fields = new List<MetadataField>();
        var offset = PngSignature.Length;

        while (offset + 12 <= bytes.Length)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));
            if (chunkLength > int.MaxValue || offset + 12L + chunkLength > bytes.Length)
            {
                break;
            }

            var length = (int)chunkLength;
            var chunkType = Encoding.ASCII.GetString(bytes.Slice(offset + 4, 4));
            var payload = bytes.Slice(offset + 8, length);
            offset += 12 + length;

            switch (chunkType)
            {
                case "tEXt":
                    ParseTextChunk(payload, fields);
                    break;
                case "zTXt":
                    ParseCompressedTextChunk(payload, fields);
                    break;
                case "iTXt":
                    ParseInternationalTextChunk(payload, fields);
                    break;
                case "eXIf":
                    fields.Add(new MetadataField("PNG", "eXIf", $"Embedded EXIF block ({length} bytes)", RiskCategory.GpsExif, "PngNative"));
                    break;
                case "caBX":
                case "c2pa":
                case "jumb":
                case "JUMB":
                    fields.Add(new MetadataField("C2PA", $"PNG:{chunkType}", $"Content Credentials / JUMBF chunk ({length} bytes)", RiskCategory.AiC2pa, "PngNative"));
                    break;
                case "iCCP":
                    var nulIdx = payload.IndexOf((byte)0);
                    var profileName = nulIdx > 0 ? Encoding.Latin1.GetString(payload[..nulIdx]) : "Embedded ICC Profile";
                    fields.Add(new MetadataField("ICC_Profile", "ProfileDescription", profileName, RiskCategory.PreservedProfile, "PngNative"));
                    break;
                case "sRGB":
                    fields.Add(new MetadataField("ICC_Profile", "sRGB", $"Rendering intent {(length > 0 ? payload[0] : 0)}", RiskCategory.PreservedProfile, "PngNative"));
                    break;
                case "tIME":
                    fields.Add(new MetadataField("PNG", "tIME", $"Last modification timestamp ({length} bytes)", RiskCategory.GeneralMetadata, "PngNative"));
                    break;
                case "IEND":
                    if (offset < bytes.Length)
                    {
                        var trailing = bytes.Length - offset;
                        fields.Add(new MetadataField("Container", "TrailingBytes", $"{trailing} trailing bytes after PNG IEND", RiskCategory.HiddenRevisions, "PngNative"));
                    }
                    return fields;
            }
        }

        return fields;
    }

    private static void ParseTextChunk(ReadOnlySpan<byte> payload, ICollection<MetadataField> fields)
    {
        var nul = payload.IndexOf((byte)0);
        if (nul <= 0)
        {
            return;
        }

        var keyword = Encoding.Latin1.GetString(payload[..nul]);
        var value = Encoding.Latin1.GetString(payload[(nul + 1)..]);
        AddTextField(keyword, value, fields);
    }

    private static void ParseCompressedTextChunk(ReadOnlySpan<byte> payload, ICollection<MetadataField> fields)
    {
        var nul = payload.IndexOf((byte)0);
        if (nul <= 0 || nul + 2 > payload.Length)
        {
            return;
        }

        var keyword = Encoding.Latin1.GetString(payload[..nul]);
        var compressionMethod = payload[nul + 1];
        if (compressionMethod != 0)
        {
            return;
        }

        var compressed = payload[(nul + 2)..];
        var value = DecompressZlib(compressed, Encoding.Latin1);
        AddTextField(keyword, value, fields);
    }

    private static void ParseInternationalTextChunk(ReadOnlySpan<byte> payload, ICollection<MetadataField> fields)
    {
        var nul1 = payload.IndexOf((byte)0);
        if (nul1 <= 0 || nul1 + 3 >= payload.Length)
        {
            return;
        }

        var keyword = Encoding.UTF8.GetString(payload[..nul1]);
        var compressionFlag = payload[nul1 + 1];
        var compressionMethod = payload[nul1 + 2];

        var rest = payload[(nul1 + 3)..];
        var langNul = rest.IndexOf((byte)0);
        if (langNul < 0 || langNul + 1 >= rest.Length)
        {
            return;
        }

        rest = rest[(langNul + 1)..];
        var transNul = rest.IndexOf((byte)0);
        if (transNul < 0)
        {
            return;
        }

        var textBytes = rest[(transNul + 1)..];
        var value = compressionFlag == 1 && compressionMethod == 0
            ? DecompressZlib(textBytes, Encoding.UTF8)
            : Encoding.UTF8.GetString(textBytes);

        AddTextField(keyword, value, fields);
    }

    private static void AddTextField(string keyword, string value, ICollection<MetadataField> fields)
    {
        var truncated = value.Length > 400 ? value[..400] + "..." : value;
        var category = RiskClassifier.Classify("PNG", keyword, value);
        fields.Add(new MetadataField("PNG", keyword, truncated, category, "PngNative"));
    }

    private static string DecompressZlib(ReadOnlySpan<byte> data, Encoding encoding)
    {
        try
        {
            using var ms = new MemoryStream(data.ToArray());
            using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
            using var reader = new StreamReader(zlib, encoding);
            return reader.ReadToEnd();
        }
        catch (Exception)
        {
            return $"<compressed {data.Length} bytes>";
        }
    }
}
