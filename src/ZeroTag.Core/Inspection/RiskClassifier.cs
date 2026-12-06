using System.Text.RegularExpressions;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Classifies metadata group/key/value tuples into ZeroTag privacy and AI provenance risk categories.
/// </summary>
public static partial class RiskClassifier
{
    private static readonly string[] PreservedKeys =
    [
        "ICC_Profile", "ICCProfile", "ProfileDescription", "ProfileCMMType",
        "ProfileClass", "ColorSpaceData", "ColorSpace", "Orientation",
        "iCCP", "sRGB", "gAMA", "cHRM", "RenderingIntent"
    ];

    private static readonly string[] AiPromptKeys =
    [
        "parameters", "prompt", "workflow", "sd-metadata", "invokeai_metadata",
        "generation_data", "novelai", "comfy", "negative_prompt"
    ];

    private static readonly string[] AiPromptBodySignatures =
    [
        "negative prompt:", "steps:", "cfg scale:", "sampler:", "seed:", "\"class_type\":", "\"inputs\":"
    ];

    private static readonly string[] HiddenRevisionKeys =
    [
        "incrementalsave", "comment", "trackedchange", "revisionid", "rsid",
        "lastmodifiedby", "customproperty", "trailingbytes", "deletedrevision",
        "people", "revisions", "thumbnail"
    ];

    [GeneratedRegex(
        @"(?<![a-z0-9])(c2pa|jumbf|cabx|digitalsourcetype|trainedalgorithmicmedia|compositewithtrainedalgorithmicmedia|algorithmicmedia|claimgenerator|contentcredentials|openai|dall-e|dalle|chatgpt|midjourney|stability ai|stable diffusion|comfyui|automatic1111|invokeai|novelai|adobe firefly|firefly|imagen|flux|runway|sora|kling|suno|udio|elevenlabs|musicgen|riffusion|synthid)(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AiProvenanceMarkerRegex();

    public static RiskCategory Classify(string group, string key, string value)
    {
        var combined = $"{group}:{key}:{value}";
        var keyLower = key.ToLowerInvariant();
        var groupLower = group.ToLowerInvariant();
        var valueLower = value.ToLowerInvariant();

        if (groupLower is "ads" or "ntfs" ||
            keyLower.Contains("zone.identifier", StringComparison.Ordinal))
        {
            return RiskCategory.NtfsAds;
        }

        if (groupLower.Contains("unicode", StringComparison.Ordinal) ||
            keyLower.Contains("watermark", StringComparison.Ordinal))
        {
            return RiskCategory.UnicodeWatermark;
        }

        if (PreservedKeys.Any(k => key.Equals(k, StringComparison.OrdinalIgnoreCase) ||
                                   key.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                   group.Equals("ICC_Profile", StringComparison.OrdinalIgnoreCase)))
        {
            return RiskCategory.PreservedProfile;
        }

        if (AiPromptKeys.Any(k => keyLower.Contains(k, StringComparison.Ordinal)) ||
            AiPromptBodySignatures.Any(s => valueLower.Contains(s, StringComparison.Ordinal)))
        {
            return RiskCategory.AiPrompt;
        }

        if (AiProvenanceMarkerRegex().IsMatch(combined))
        {
            return RiskCategory.AiC2pa;
        }

        if (HiddenRevisionKeys.Any(k => keyLower.Contains(k, StringComparison.Ordinal)) ||
            groupLower.Contains("revision", StringComparison.Ordinal))
        {
            return RiskCategory.HiddenRevisions;
        }

        if (groupLower.Contains("gps", StringComparison.Ordinal) ||
            groupLower.Contains("exif", StringComparison.Ordinal) ||
            groupLower.Contains("xmp", StringComparison.Ordinal) ||
            groupLower.Contains("iptc", StringComparison.Ordinal) ||
            keyLower.Contains("gps", StringComparison.Ordinal) ||
            keyLower is "make" or "model" or "serialnumber" or "datetimeoriginal"
                or "createdate" or "modifydate" or "software" or "creatortool"
                or "artist" or "author" or "creator" or "producer" or "company")
        {
            return RiskCategory.GpsExif;
        }

        return RiskCategory.GeneralMetadata;
    }

    public static bool IsRiskCategory(RiskCategory category) =>
        category != RiskCategory.PreservedProfile;
}
