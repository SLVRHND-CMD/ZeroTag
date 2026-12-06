using System.Buffers.Binary;
using System.Text;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Inspects JPEG marker segments (APP1 EXIF/XMP, APP2 ICC, APP11 JUMBF/C2PA, APP13 IPTC, COM)
/// and detects trailing bytes after EOI (0xFFD9).
/// </summary>
public sealed class JpegContainerInspector
{
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();
    private static readonly byte[] IccHeader = "ICC_PROFILE\0"u8.ToArray();
    private static readonly byte[] PhotoshopHeader = "Photoshop 3.0\0"u8.ToArray();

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
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return [];
        }

        var fields = new List<MetadataField>();
        var pos = 2;

        while (pos + 1 < bytes.Length)
        {
            while (pos < bytes.Length && bytes[pos] != 0xFF)
            {
                pos++;
            }

            while (pos < bytes.Length && bytes[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= bytes.Length)
            {
                break;
            }

            var marker = bytes[pos++];

            if (marker == 0xD9) // EOI
            {
                if (pos < bytes.Length)
                {
                    var trailing = bytes.Length - pos;
                    fields.Add(new MetadataField("Container", "TrailingBytes", $"{trailing} trailing bytes after JPEG EOI", RiskCategory.HiddenRevisions, "JpegNative"));
                }
                break;
            }

            if (marker == 0xDA) // SOS — scan entropy-coded stream for EOI
            {
                pos = FindEoiAfterSos(bytes, pos);
                if (pos > 0 && pos < bytes.Length)
                {
                    var trailing = bytes.Length - pos;
                    fields.Add(new MetadataField("Container", "TrailingBytes", $"{trailing} trailing bytes after JPEG EOI", RiskCategory.HiddenRevisions, "JpegNative"));
                }
                break;
            }

            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xD8))
            {
                continue;
            }

            if (pos + 2 > bytes.Length)
            {
                break;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(pos, 2));
            if (segmentLength < 2 || pos + segmentLength > bytes.Length)
            {
                break;
            }

            var payload = bytes.Slice(pos + 2, segmentLength - 2);
            pos += segmentLength;

            switch (marker)
            {
                case 0xE1: // APP1
                    ParseApp1(payload, fields);
                    break;
                case 0xE2: // APP2
                    if (payload.StartsWith(IccHeader))
                    {
                        fields.Add(new MetadataField("ICC_Profile", "ICC_Profile", $"Embedded ICC profile segment ({payload.Length} bytes)", RiskCategory.PreservedProfile, "JpegNative"));
                    }
                    break;
                case 0xEB: // APP11 (JUMBF / C2PA)
                    var app11Ascii = Encoding.ASCII.GetString(payload.Slice(0, Math.Min(payload.Length, 128)));
                    var isC2pa = app11Ascii.Contains("jumb", StringComparison.OrdinalIgnoreCase) ||
                                 app11Ascii.Contains("c2pa", StringComparison.OrdinalIgnoreCase) ||
                                 app11Ascii.StartsWith("JP", StringComparison.Ordinal);
                    fields.Add(new MetadataField(
                        isC2pa ? "JUMBF" : "JPEG",
                        isC2pa ? "C2PA.APP11" : "APP11",
                        $"JUMBF/C2PA box ({payload.Length} bytes)",
                        isC2pa ? RiskCategory.AiC2pa : RiskCategory.GeneralMetadata,
                        "JpegNative"));
                    break;
                case 0xED: // APP13 (IPTC)
                    if (payload.StartsWith(PhotoshopHeader))
                    {
                        fields.Add(new MetadataField("IPTC", "APP13", $"Photoshop/IPTC segment ({payload.Length} bytes)", RiskCategory.GpsExif, "JpegNative"));
                    }
                    break;
                case 0xFE: // COM
                    var comment = Encoding.UTF8.GetString(payload).TrimEnd('\0');
                    var truncated = comment.Length > 400 ? comment[..400] + "..." : comment;
                    fields.Add(new MetadataField("JPEG", "Comment", truncated, RiskClassifier.Classify("JPEG", "Comment", comment), "JpegNative"));
                    break;
            }
        }

        return fields;
    }

    private static void ParseApp1(ReadOnlySpan<byte> payload, ICollection<MetadataField> fields)
    {
        if (payload.StartsWith(ExifHeader))
        {
            fields.Add(new MetadataField("EXIF", "APP1", $"EXIF metadata block ({payload.Length} bytes)", RiskCategory.GpsExif, "JpegNative"));
            return;
        }

        if (payload.StartsWith(XmpHeader))
        {
            var xmpText = Encoding.UTF8.GetString(payload[XmpHeader.Length..]);
            var category = RiskClassifier.Classify("XMP", "Packet", xmpText);
            var preview = xmpText.Length > 300 ? xmpText[..300] + "..." : xmpText;
            fields.Add(new MetadataField("XMP", "Packet", preview, category, "JpegNative"));
        }
    }

    private static int FindEoiAfterSos(ReadOnlySpan<byte> bytes, int start)
    {
        for (var i = start; i + 1 < bytes.Length; i++)
        {
            if (bytes[i] != 0xFF)
            {
                continue;
            }

            var next = bytes[i + 1];
            if (next == 0xD9)
            {
                return i + 2;
            }

            if (next == 0x00 || next is >= 0xD0 and <= 0xD7)
            {
                i++;
            }
        }

        return -1;
    }
}
