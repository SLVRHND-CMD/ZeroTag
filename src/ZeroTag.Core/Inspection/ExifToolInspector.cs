using System.Text.Json;
using System.Text.RegularExpressions;
using ZeroTag.Core.Models;
using ZeroTag.Core.Tools;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Queries the local exiftool CLI (when present in tools/) to surface comprehensive EXIF/XMP/IPTC/C2PA fields
/// while filtering out non-identifying structural bitstream and codec headers.
/// </summary>
public sealed partial class ExifToolInspector
{
    private static readonly HashSet<string> IgnoredGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "File", "Composite", "JFIF", "MPEG", "FLAC", "ExifTool"
    };

    private static readonly HashSet<string> IgnoredKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "SourceFile", "ExifToolVersion", "FileName", "Directory", "FileSize",
        "FileModifyDate", "FileAccessDate", "FileInodeChangeDate", "FilePermissions",
        "FileType", "FileTypeExtension", "MIMEType", "ImageWidth", "ImageHeight",
        "BitDepth", "ColorType", "Compression", "Filter", "Interlace",
        "EncodingProcess", "BitsPerSample", "ColorComponents", "YCbCrSubSampling",
        "Megapixels", "ImageSize", "ExifByteOrder", "SRGBRendering",
        "SignificantBits", "PhysicalPixelDimensions", "BackgroundColor",
        "Transparency", "Palette", "PixelScale",
        "PixelsPerUnitX", "PixelsPerUnitY", "PixelUnits",
        "PDFVersion", "Linearized", "PageCount", "TaggedPDF", "PageMode", "PageLayout",
        "WebP_Flags", "VP8Version", "HorizontalScale", "VerticalScale",
        "Encoding", "NumChannels", "SampleRate", "AvgBytesPerSec",
        "XResolution", "YResolution", "ResolutionUnit", "YCbCrPositioning",
        "Gamma", "WhitePointX", "WhitePointY", "RedX", "RedY", "GreenX", "GreenY", "BlueX", "BlueY"
    };

    private static readonly HashSet<string> QuickTimeStructuralKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "MajorBrand", "MinorVersion", "CompatibleBrands", "MovieHeaderVersion",
        "TimeScale", "Duration", "PreferredRate", "PreferredVolume",
        "MatrixStructure", "PreviewTime", "PreviewDuration", "PosterTime",
        "SelectionTime", "SelectionDuration", "CurrentTime", "NextTrackID",
        "HandlerType", "HandlerVendorID", "HandlerDescription", "Free",
        "MediaDataSize", "MediaDataOffset", "MediaData", "MovieDataSize",
        "MovieDataOffset", "Rotation", "TrackHeaderVersion", "TrackID",
        "TrackDuration", "TrackLayer", "TrackVolume", "Unknown_edts",
        "MediaHeaderVersion", "MediaTimeScale", "MediaDuration", "MediaLanguageCode",
        "GraphicsMode", "OpColor", "CompressorID", "SourceImageWidth",
        "SourceImageHeight", "AVCConfiguration", "PixelAspectRatio", "BufferSize",
        "MaxBitrate", "AverageBitrate", "VideoFrameRate", "SyncSampleTable",
        "CompositionTimeToSample", "SampleToChunk", "SampleSizes", "ChunkOffset",
        "Balance", "AudioFormat", "AudioChannels", "AudioBitsPerSample",
        "AudioSampleRate", "Unknown_esds", "TimeToSampleTable",
        "SampleGroupDescription", "SampleToGroup"
    };

    private static readonly HashSet<string> ZeroedTimestampKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "CreateDate", "ModifyDate", "TrackCreateDate", "TrackModifyDate",
        "MediaCreateDate", "MediaModifyDate"
    };

    [GeneratedRegex(@"^Track\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackGroupRegex();

    private readonly IExternalToolLocator _toolLocator;
    private readonly IProcessRunner _processRunner;

    public ExifToolInspector(IExternalToolLocator toolLocator, IProcessRunner processRunner)
    {
        _toolLocator = toolLocator ?? throw new ArgumentNullException(nameof(toolLocator));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    public async Task<IReadOnlyList<MetadataField>> InspectAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var (fields, _) = await InspectDetailedAsync(filePath, cancellationToken).ConfigureAwait(false);
        return fields;
    }

    public async Task<(IReadOnlyList<MetadataField> Fields, bool ExifToolExecuted)> InspectDetailedAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var exifToolPath = _toolLocator.ResolveToolPath("exiftool");
        if (exifToolPath is null)
        {
            return ([], false);
        }

        var args = ExifToolCommandBuilder.BuildInspectArgs(filePath);
        ProcessExecutionResult result;
        try
        {
            result = await _processRunner
                .RunAsync(exifToolPath, args, TimeSpan.FromSeconds(10), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return ([], false);
        }

        if (result.ExitCode != 0 || result.TimedOut || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return ([], false);
        }

        return (ParseJsonOutput(result.StandardOutput), true);
    }

    public static IReadOnlyList<MetadataField> ParseJsonOutput(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return [];
            }

            var rootObj = doc.RootElement[0];
            if (rootObj.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            var fields = new List<MetadataField>();
            foreach (var prop in rootObj.EnumerateObject())
            {
                var rawName = prop.Name;
                var colonIdx = rawName.IndexOf(':');
                var group = colonIdx > 0 ? rawName[..colonIdx] : "Metadata";
                var key = colonIdx > 0 ? rawName[(colonIdx + 1)..] : rawName;

                var value = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    _ => prop.Value.GetRawText()
                };

                if (ShouldIgnoreTag(group, key, value))
                {
                    continue;
                }

                var truncated = value.Length > 400 ? value[..400] + "..." : value;
                var category = RiskClassifier.Classify(group, key, value);
                fields.Add(new MetadataField(group, key, truncated, category, "ExifTool"));
            }

            return fields;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool ShouldIgnoreTag(string group, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (IgnoredGroups.Contains(group) || IgnoredKeys.Contains(key))
        {
            return true;
        }

        if ((group.Equals("QuickTime", StringComparison.OrdinalIgnoreCase) || TrackGroupRegex().IsMatch(group)) &&
            QuickTimeStructuralKeys.Contains(key))
        {
            return true;
        }

        if (ZeroedTimestampKeys.Contains(key) &&
            (value == "0000:00:00 00:00:00" || value.StartsWith("0000:00:00", StringComparison.Ordinal)))
        {
            return true;
        }

        if (group.Equals("Vorbis", StringComparison.OrdinalIgnoreCase) &&
            key.Equals("Vendor", StringComparison.OrdinalIgnoreCase) &&
            (value.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase) ||
             value.StartsWith("reference libFLAC", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }
}
