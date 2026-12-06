using System.Text;
using System.Text.RegularExpressions;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Inspects PDF files for Info dictionary fields, XMP metadata packets, C2PA claims, and incremental save history.
/// </summary>
public sealed partial class PdfNativeInspector
{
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
        if (bytes.Length < 5 || !bytes[..5].SequenceEqual("%PDF-"u8))
        {
            return [];
        }

        var text = Encoding.Latin1.GetString(bytes);
        var fields = new List<MetadataField>();

        var eofCount = EofRegex().Count(text);
        if (eofCount > 1)
        {
            fields.Add(new MetadataField(
                "PDF",
                "IncrementalSave",
                $"{eofCount} %%EOF markers detected ({eofCount - 1} incremental save revision(s))",
                RiskCategory.HiddenRevisions,
                "PdfNative"));
        }

        foreach (Match match in InfoKeyRegex().Matches(text))
        {
            var key = match.Groups["key"].Value;
            var value = match.Groups["val"].Value.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var preview = value.Length > 200 ? value[..200] + "..." : value;
            var category = RiskClassifier.Classify("PDF", key, preview);
            if (category == RiskCategory.GeneralMetadata)
            {
                category = RiskCategory.GpsExif;
            }

            fields.Add(new MetadataField("PDF", key, preview, category, "PdfNative"));
        }

        var xmpMatch = XmpPacketRegex().Match(text);
        if (xmpMatch.Success)
        {
            var packet = xmpMatch.Value;
            var preview = packet.Length > 280 ? packet[..280] + "..." : packet;
            var category = RiskClassifier.Classify("XMP", "Packet", packet);
            if (category == RiskCategory.GeneralMetadata)
            {
                category = RiskCategory.GpsExif;
            }
            fields.Add(new MetadataField("XMP", "Packet", preview, category, "PdfNative"));
        }
        else if (text.Contains("c2pa", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("trainedAlgorithmicMedia", StringComparison.OrdinalIgnoreCase))
        {
            fields.Add(new MetadataField(
                "C2PA",
                "PDF:ProvenanceMarker",
                "C2PA / DigitalSourceType marker found inside PDF structure",
                RiskCategory.AiC2pa,
                "PdfNative"));
        }

        return fields;
    }

    [GeneratedRegex(@"%%EOF", RegexOptions.CultureInvariant)]
    private static partial Regex EofRegex();

    [GeneratedRegex(@"/(?<key>Author|Creator|Producer|Title|Subject|Keywords|CreationDate|ModDate)\s*\((?<val>[^()\r\n]{1,500})\)", RegexOptions.CultureInvariant)]
    private static partial Regex InfoKeyRegex();

    [GeneratedRegex(@"<x:xmpmeta[\s\S]{0,16000}?</x:xmpmeta>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex XmpPacketRegex();
}
