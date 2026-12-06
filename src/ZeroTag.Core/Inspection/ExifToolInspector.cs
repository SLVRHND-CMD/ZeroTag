using System.Text.Json;
using ZeroTag.Core.Models;
using ZeroTag.Core.Tools;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Queries the local exiftool CLI (when present in tools/) to surface comprehensive EXIF/XMP/IPTC/C2PA fields.
/// </summary>
public sealed class ExifToolInspector
{
    private static readonly HashSet<string> IgnoredKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "SourceFile", "ExifToolVersion", "FileName", "Directory", "FileSize",
        "FileModifyDate", "FileAccessDate", "FileInodeChangeDate", "FilePermissions",
        "FileType", "FileTypeExtension", "MIMEType", "ImageWidth", "ImageHeight",
        "BitDepth", "ColorType", "Compression", "Filter", "Interlace",
        "EncodingProcess", "BitsPerSample", "ColorComponents", "YCbCrSubSampling",
        "Megapixels", "ImageSize"
    };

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
        var exifToolPath = _toolLocator.ResolveToolPath("exiftool");
        if (exifToolPath is null)
        {
            return [];
        }

        var args = ExifToolCommandBuilder.BuildInspectArgs(filePath);
        ProcessExecutionResult result;
        try
        {
            result = await _processRunner
                .RunAsync(exifToolPath, args, TimeSpan.FromSeconds(30), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }

        if (result.ExitCode != 0 || result.TimedOut || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return [];
        }

        return ParseJsonOutput(result.StandardOutput);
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

                if (group.Equals("System", StringComparison.OrdinalIgnoreCase) ||
                    IgnoredKeys.Contains(key))
                {
                    continue;
                }

                var value = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    _ => prop.Value.GetRawText()
                };

                if (string.IsNullOrWhiteSpace(value))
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
}
