using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Inspects files for embedded metadata, AI provenance tags, hidden revisions, and tracking streams.
/// </summary>
public interface IMetadataInspector
{
    Task<MetadataInspectionResult> InspectAsync(string filePath, CancellationToken cancellationToken = default);
}
