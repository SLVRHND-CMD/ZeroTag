using System.Buffers.Binary;
using System.Text;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Native container inspector for WebP, AVIF/HEIF/MP4/MOV ISOBMFF boxes, MP3 ID3v2 tags, FLAC Vorbis comments, and WAV chunks.
/// </summary>
public sealed class WebpAvifMediaInspector
{
    private static readonly byte[] C2paUuid =
    [
        0xD8, 0xFE, 0xC3, 0xD6, 0x1B, 0x0E, 0x48, 0x3C,
        0x92, 0x97, 0x58, 0x28, 0x87, 0x7E, 0xC4, 0x81
    ];

    private static readonly byte[] XmpUuid =
    [
        0xBE, 0x7A, 0xCF, 0xCB, 0x97, 0xA9, 0x42, 0xE8,
        0x9C, 0x71, 0x99, 0x94, 0x91, 0xE3, 0xAF, 0xAC
    ];

    public async Task<IReadOnlyList<MetadataField>> InspectAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        byte[] bytes;
        try
        {
            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            // Cap native inspection read at 16 MB for large videos; header/box inspection checks prefixes too.
            var toRead = (int)Math.Min(fs.Length, 16 * 1024 * 1024);
            bytes = new byte[toRead];
            var totalRead = 0;
            while (totalRead < toRead)
            {
                var read = await fs.ReadAsync(bytes.AsMemory(totalRead, toRead - totalRead), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                totalRead += read;
            }
            if (totalRead < bytes.Length)
            {
                Array.Resize(ref bytes, totalRead);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }

        return ext switch
        {
            ".webp" => InspectWebp(bytes),
            ".wav" => InspectWav(bytes),
            ".flac" => InspectFlac(bytes),
            ".mp3" => InspectMp3(bytes),
            ".avif" or ".heic" or ".heif" or ".mp4" or ".mov" or ".m4a" or ".m4v" => InspectIsoBmff(bytes),
            _ => []
        };
    }

    public static IReadOnlyList<MetadataField> InspectWebp(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 ||
            !bytes[..4].SequenceEqual("RIFF"u8) ||
            !bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return [];
        }

        var fields = new List<MetadataField>();
        var offset = 12;

        while (offset + 8 <= bytes.Length)
        {
            var chunkId = Encoding.ASCII.GetString(bytes.Slice(offset, 4));
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4));
            var padded = (int)(chunkSize + (chunkSize & 1));
            var payloadEnd = offset + 8L + chunkSize;
            if (payloadEnd > bytes.Length)
            {
                break;
            }

            var payload = bytes.Slice(offset + 8, (int)chunkSize);
            switch (chunkId)
            {
                case "EXIF":
                    fields.Add(new MetadataField("EXIF", "WebP:EXIF", $"EXIF chunk ({chunkSize} bytes)", RiskCategory.GpsExif, "WebpNative"));
                    break;
                case "XMP ":
                    var xmp = Encoding.UTF8.GetString(payload);
                    var preview = xmp.Length > 300 ? xmp[..300] + "..." : xmp;
                    fields.Add(new MetadataField("XMP", "WebP:XMP", preview, RiskClassifier.Classify("XMP", "WebP:XMP", xmp), "WebpNative"));
                    break;
                case "ICCP":
                    fields.Add(new MetadataField("ICC_Profile", "WebP:ICCP", $"ICC color profile ({chunkSize} bytes)", RiskCategory.PreservedProfile, "WebpNative"));
                    break;
                case "C2PA":
                case "JUMB":
                case "c2pa":
                case "jumb":
                    fields.Add(new MetadataField("C2PA", $"WebP:{chunkId.Trim()}", $"Content Credentials / JUMBF chunk ({chunkSize} bytes)", RiskCategory.AiC2pa, "WebpNative"));
                    break;
            }

            offset += 8 + padded;
        }

        return fields;
    }

    public static IReadOnlyList<MetadataField> InspectIsoBmff(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || !bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            return [];
        }

        var fields = new List<MetadataField>();
        WalkIsoBoxes(bytes, depth: 0, fields);
        return fields;
    }

    private static void WalkIsoBoxes(ReadOnlySpan<byte> span, int depth, ICollection<MetadataField> fields)
    {
        if (depth > 5)
        {
            return;
        }

        var offset = 0;
        while (offset + 8 <= span.Length)
        {
            ulong boxSize = BinaryPrimitives.ReadUInt32BigEndian(span.Slice(offset, 4));
            var boxType = Encoding.Latin1.GetString(span.Slice(offset + 4, 4));
            var headerSize = 8;

            if (boxSize == 1)
            {
                if (offset + 16 > span.Length)
                {
                    break;
                }
                boxSize = BinaryPrimitives.ReadUInt64BigEndian(span.Slice(offset + 8, 8));
                headerSize = 16;
            }
            else if (boxSize == 0)
            {
                boxSize = (ulong)(span.Length - offset);
            }

            if (boxSize < (ulong)headerSize || offset + (long)boxSize > span.Length)
            {
                break;
            }

            var payload = span.Slice(offset + headerSize, (int)boxSize - headerSize);
            offset += (int)boxSize;

            switch (boxType)
            {
                case "uuid" when payload.Length >= 16:
                    var uuid = payload[..16];
                    if (uuid.SequenceEqual(C2paUuid))
                    {
                        fields.Add(new MetadataField("C2PA", "ISOBMFF:C2PA_UUID", $"C2PA JUMBF UUID box ({payload.Length} bytes)", RiskCategory.AiC2pa, "IsoBmffNative"));
                    }
                    else if (uuid.SequenceEqual(XmpUuid))
                    {
                        var xmp = Encoding.UTF8.GetString(payload[16..]);
                        var preview = xmp.Length > 300 ? xmp[..300] + "..." : xmp;
                        fields.Add(new MetadataField("XMP", "ISOBMFF:XMP", preview, RiskClassifier.Classify("XMP", "ISOBMFF:XMP", xmp), "IsoBmffNative"));
                    }
                    break;
                case "jumb" or "c2pa" or "c2ma":
                    fields.Add(new MetadataField("C2PA", $"ISOBMFF:{boxType}", $"C2PA / JUMBF box ({payload.Length} bytes)", RiskCategory.AiC2pa, "IsoBmffNative"));
                    break;
                case "XMP_":
                    var rawXmp = Encoding.UTF8.GetString(payload);
                    fields.Add(new MetadataField("XMP", "ISOBMFF:XMP_", rawXmp.Length > 300 ? rawXmp[..300] + "..." : rawXmp, RiskClassifier.Classify("XMP", "ISOBMFF:XMP_", rawXmp), "IsoBmffNative"));
                    break;
                case "colr" when payload.Length >= 4:
                    var colorType = Encoding.ASCII.GetString(payload[..4]);
                    if (colorType is "rICC" or "prof")
                    {
                        fields.Add(new MetadataField("ICC_Profile", "ISOBMFF:colr", $"Embedded {colorType} color profile", RiskCategory.PreservedProfile, "IsoBmffNative"));
                    }
                    break;
                case "udta" or "ilst" or "moov":
                    WalkIsoBoxes(payload, depth + 1, fields);
                    break;
                case "meta" when payload.Length >= 4:
                    // FullBox has 4-byte version+flags before nested boxes
                    WalkIsoBoxes(payload[4..], depth + 1, fields);
                    break;
                case "©too" or "©cmt" or "©art" or "©ART" or "©nam" or "desc":
                    var text = ExtractPrintableAscii(payload);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        fields.Add(new MetadataField("Media", $"Atom:{boxType}", text, RiskClassifier.Classify("Media", boxType, text), "IsoBmffNative"));
                    }
                    break;
            }
        }
    }

    private static IReadOnlyList<MetadataField> InspectMp3(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 10 || !bytes[..3].SequenceEqual("ID3"u8))
        {
            return [];
        }

        var tagSize = ((bytes[6] & 0x7F) << 21) |
                      ((bytes[7] & 0x7F) << 14) |
                      ((bytes[8] & 0x7F) << 7) |
                      (bytes[9] & 0x7F);
        var sliceLen = Math.Min(tagSize, bytes.Length - 10);
        if (sliceLen <= 0)
        {
            return [];
        }

        var text = ExtractPrintableAscii(bytes.Slice(10, sliceLen));
        var category = RiskClassifier.Classify("ID3", "ID3v2", text);
        if (category == RiskCategory.GeneralMetadata)
        {
            category = RiskCategory.GpsExif;
        }

        var preview = text.Length > 250 ? text[..250] + "..." : text;
        return [new MetadataField("ID3", "ID3v2", string.IsNullOrWhiteSpace(preview) ? $"ID3v2 header ({sliceLen} bytes)" : preview, category, "Mp3Native")];
    }

    private static IReadOnlyList<MetadataField> InspectFlac(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8 || !bytes[..4].SequenceEqual("fLaC"u8))
        {
            return [];
        }

        var fields = new List<MetadataField>();
        var offset = 4;

        while (offset + 4 <= bytes.Length)
        {
            var header = bytes[offset];
            var isLast = (header & 0x80) != 0;
            var blockType = header & 0x7F;
            var length = (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            offset += 4;

            if (offset + length > bytes.Length)
            {
                break;
            }

            if (blockType == 4) // VORBIS_COMMENT
            {
                ParseVorbisComments(bytes.Slice(offset, length), fields);
            }

            offset += length;
            if (isLast)
            {
                break;
            }
        }

        return fields;
    }

    private static void ParseVorbisComments(ReadOnlySpan<byte> payload, ICollection<MetadataField> fields)
    {
        if (payload.Length < 8)
        {
            return;
        }

        var pos = 0;
        var vendorLen = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;
        if (vendorLen > payload.Length - pos)
        {
            return;
        }

        var vendor = Encoding.UTF8.GetString(payload.Slice(pos, (int)vendorLen));
        pos += (int)vendorLen;
        if (!string.IsNullOrWhiteSpace(vendor) &&
            !vendor.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase) &&
            !vendor.StartsWith("reference libFLAC", StringComparison.OrdinalIgnoreCase))
        {
            fields.Add(new MetadataField("FLAC", "Vendor", vendor, RiskClassifier.Classify("FLAC", "Vendor", vendor), "FlacNative"));
        }

        if (pos + 4 > payload.Length)
        {
            return;
        }

        var commentCount = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;

        for (uint i = 0; i < commentCount && pos + 4 <= payload.Length; i++)
        {
            var len = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos, 4));
            pos += 4;
            if (len > payload.Length - pos)
            {
                break;
            }

            var entry = Encoding.UTF8.GetString(payload.Slice(pos, (int)len));
            pos += (int)len;

            var eq = entry.IndexOf('=');
            var key = eq > 0 ? entry[..eq] : "Comment";
            var val = eq > 0 ? entry[(eq + 1)..] : entry;
            fields.Add(new MetadataField("FLAC", key, val, RiskClassifier.Classify("FLAC", key, val), "FlacNative"));
        }
    }

    private static IReadOnlyList<MetadataField> InspectWav(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 ||
            !bytes[..4].SequenceEqual("RIFF"u8) ||
            !bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            return [];
        }

        var fields = new List<MetadataField>();
        var offset = 12;

        while (offset + 8 <= bytes.Length)
        {
            var chunkId = Encoding.ASCII.GetString(bytes.Slice(offset, 4));
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4));
            var padded = (int)(chunkSize + (chunkSize & 1));
            if (offset + 8L + chunkSize > bytes.Length)
            {
                break;
            }

            var payload = bytes.Slice(offset + 8, (int)chunkSize);
            if (chunkId is "LIST" or "iXML" or "axml" or "id3 ")
            {
                var text = ExtractPrintableAscii(payload);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var preview = text.Length > 250 ? text[..250] + "..." : text;
                    fields.Add(new MetadataField("WAV", chunkId.Trim(), preview, RiskClassifier.Classify("WAV", chunkId, text), "WavNative"));
                }
            }

            offset += 8 + padded;
        }

        return fields;
    }

    private static string ExtractPrintableAscii(ReadOnlySpan<byte> span)
    {
        var sb = new StringBuilder();
        var prevSpace = true;

        foreach (var b in span)
        {
            if (b is >= 32 and <= 126)
            {
                sb.Append((char)b);
                prevSpace = false;
            }
            else if (!prevSpace)
            {
                sb.Append(' ');
                prevSpace = true;
            }

            if (sb.Length >= 512)
            {
                break;
            }
        }

        return sb.ToString().Trim();
    }
}
