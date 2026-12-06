namespace ZeroTag.Core.Models;

/// <summary>
/// Categorizes inspected metadata and tracking artifacts by privacy or provenance risk.
/// </summary>
public enum RiskCategory
{
    AiC2pa,
    AiPrompt,
    GpsExif,
    HiddenRevisions,
    UnicodeWatermark,
    NtfsAds,
    GeneralMetadata,
    PreservedProfile
}
