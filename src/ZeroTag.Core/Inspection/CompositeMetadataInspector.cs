using ZeroTag.Core.Models;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Routing;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Combines native format-specific inspectors, ExifTool (if installed), Unicode watermark detection,
/// and Win32 NTFS ADS enumeration into a unified file inspection report.
/// </summary>
public sealed class CompositeMetadataInspector : IMetadataInspector
{
    private readonly PngChunkInspector _pngInspector;
    private readonly JpegContainerInspector _jpegInspector;
    private readonly WebpAvifMediaInspector _mediaInspector;
    private readonly OpenXmlInspector _openXmlInspector;
    private readonly PdfNativeInspector _pdfInspector;
    private readonly UnicodeWatermarkInspector _unicodeInspector;
    private readonly ExifToolInspector _exifToolInspector;
    private readonly INtfsAdsService _adsService;

    public CompositeMetadataInspector(
        PngChunkInspector pngInspector,
        JpegContainerInspector jpegInspector,
        WebpAvifMediaInspector mediaInspector,
        OpenXmlInspector openXmlInspector,
        PdfNativeInspector pdfInspector,
        UnicodeWatermarkInspector unicodeInspector,
        ExifToolInspector exifToolInspector,
        INtfsAdsService adsService)
    {
        _pngInspector = pngInspector;
        _jpegInspector = jpegInspector;
        _mediaInspector = mediaInspector;
        _openXmlInspector = openXmlInspector;
        _pdfInspector = pdfInspector;
        _unicodeInspector = unicodeInspector;
        _exifToolInspector = exifToolInspector;
        _adsService = adsService;
    }

    public async Task<MetadataInspectionResult> InspectAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        var category = FileTypeRouter.GetCategory(fullPath);
        var sizeBytes = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0L;

        var fields = new List<MetadataField>();
        var notices = new List<string>();
        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        var exifToolRan = false;

        switch (category)
        {
            case FileCategory.Image:
                IReadOnlyList<MetadataField> nativeImageFields = ext switch
                {
                    ".png" => await _pngInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false),
                    ".jpg" or ".jpeg" => await _jpegInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false),
                    ".webp" or ".avif" or ".heic" or ".heif" => await _mediaInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false),
                    _ => []
                };

                var (exifFields, ran) = await _exifToolInspector.InspectDetailedAsync(fullPath, cancellationToken).ConfigureAwait(false);
                exifToolRan = ran;

                foreach (var nf in nativeImageFields)
                {
                    if (exifToolRan && IsOpaqueExifOrIptcBlobSummary(nf))
                    {
                        // ExifTool already inspects inside APP1/EXIF/IPTC/eXIf, avoiding false-positives when only Orientation is preserved.
                        continue;
                    }
                    fields.Add(nf);
                }

                fields.AddRange(exifFields);
                break;

            case FileCategory.Pdf:
                fields.AddRange(await _pdfInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false));
                fields.AddRange(await _exifToolInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false));
                break;

            case FileCategory.OfficeOpenXml:
                fields.AddRange(await _openXmlInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false));
                break;

            case FileCategory.Video:
            case FileCategory.Audio:
                fields.AddRange(await _mediaInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false));
                fields.AddRange(await _exifToolInspector.InspectAsync(fullPath, cancellationToken).ConfigureAwait(false));
                break;

            case FileCategory.PlainText:
                fields.AddRange(await _unicodeInspector.InspectFileAsync(fullPath, cancellationToken).ConfigureAwait(false));
                break;
        }

        foreach (var stream in _adsService.EnumerateStreams(fullPath))
        {
            var detail = string.IsNullOrWhiteSpace(stream.PreviewContent)
                ? $"NTFS Alternate Data Stream ({stream.SizeBytes} bytes)"
                : stream.PreviewContent;
            fields.Add(new MetadataField("ADS", stream.StreamName, detail, RiskCategory.NtfsAds, "Win32NtfsAds"));
        }

        var deduplicated = DeduplicateFields(fields);
        var detectedRisks = deduplicated
            .Select(static f => f.Category)
            .Where(RiskClassifier.IsRiskCategory)
            .Distinct()
            .OrderBy(static c => c)
            .ToArray();

        return new MetadataInspectionResult(
            fullPath,
            category,
            sizeBytes,
            deduplicated,
            detectedRisks,
            notices);
    }

    private static bool IsOpaqueExifOrIptcBlobSummary(MetadataField field) =>
        (field.Group == "EXIF" && field.Key is "APP1" or "WebP:EXIF") ||
        (field.Group == "IPTC" && field.Key == "APP13") ||
        (field.Group == "PNG" && field.Key == "eXIf");

    private static IReadOnlyList<MetadataField> DeduplicateFields(IEnumerable<MetadataField> rawFields)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<MetadataField>();

        foreach (var field in rawFields)
        {
            var sig = $"{field.Group}|{field.Key}|{field.Value}";
            if (seen.Add(sig))
            {
                list.Add(field);
            }
        }

        return list;
    }
}
