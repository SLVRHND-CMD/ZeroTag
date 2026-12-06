using System.IO.Compression;
using System.Xml.Linq;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Sanitizes Office OpenXML packages (.docx, .xlsx, .pptx) natively via ZipArchive and XML rewriting.
/// Never modifies the source archive.
/// </summary>
public sealed class OpenXmlScrubber
{
    private static readonly XNamespace WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace CorePropsNs = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace ExtendedPropsNs = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    private static readonly XNamespace ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace RelsNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    public Task<IReadOnlyList<string>> ScrubAsync(
        string sourcePath,
        string outputPath,
        bool deepClean,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return Task.Run<IReadOnlyList<string>>(() =>
        {
            var parentDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var actions = new List<string>();
            var omittedParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using var readStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sourceZip = new ZipArchive(readStream, ZipArchiveMode.Read, leaveOpen: false);

            foreach (var entry in sourceZip.Entries)
            {
                var norm = NormalizeEntryPath(entry.FullName);
                if (ShouldOmitPart(norm, deepClean))
                {
                    omittedParts.Add(norm);
                }
            }

            if (omittedParts.Count > 0)
            {
                actions.Add($"Removed OpenXML metadata/revision parts: {string.Join(", ", omittedParts)}");
            }

            var strippedTrackedChanges = 0;
            var strippedRsids = 0;
            var strippedWatermarks = 0;
            var scrubbedProperties = false;

            using var writeStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using var destZip = new ZipArchive(writeStream, ZipArchiveMode.Create, leaveOpen: false);

            foreach (var srcEntry in sourceZip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var norm = NormalizeEntryPath(srcEntry.FullName);
                if (omittedParts.Contains(norm))
                {
                    continue;
                }

                // Skip directory-only zip placeholders safely
                if (norm.EndsWith('/'))
                {
                    continue;
                }

                if (norm.Equals("docProps/core.xml", StringComparison.OrdinalIgnoreCase))
                {
                    WriteCleanCoreProps(destZip, srcEntry.FullName);
                    scrubbedProperties = true;
                    continue;
                }

                if (norm.Equals("docProps/app.xml", StringComparison.OrdinalIgnoreCase))
                {
                    WriteCleanAppProps(destZip, srcEntry.FullName);
                    scrubbedProperties = true;
                    continue;
                }

                if (norm.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase) && omittedParts.Count > 0)
                {
                    WriteCleanedContentTypes(srcEntry, destZip, omittedParts);
                    continue;
                }

                if (norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && omittedParts.Count > 0)
                {
                    WriteCleanedRelationships(srcEntry, destZip, norm, omittedParts);
                    continue;
                }

                if (deepClean && IsOfficeDocumentXmlPart(norm))
                {
                    WriteDeepCleanedDocumentXml(
                        srcEntry,
                        destZip,
                        ref strippedTrackedChanges,
                        ref strippedRsids,
                        ref strippedWatermarks);
                    continue;
                }

                CopyEntryVerbatim(srcEntry, destZip);
            }

            if (scrubbedProperties)
            {
                actions.Add("Cleared OpenXML core.xml and app.xml author/company/revision metadata");
            }
            if (strippedTrackedChanges > 0)
            {
                actions.Add($"Accepted/removed {strippedTrackedChanges} tracked change element(s)");
            }
            if (strippedRsids > 0)
            {
                actions.Add($"Stripped {strippedRsids} edit session rsid attribute(s)");
            }
            if (strippedWatermarks > 0)
            {
                actions.Add($"Stripped {strippedWatermarks} invisible Unicode watermark character(s)");
            }

            return actions;
        }, cancellationToken);
    }

    private static bool ShouldOmitPart(string normPath, bool deepClean)
    {
        if (normPath.Equals("docProps/custom.xml", StringComparison.OrdinalIgnoreCase) ||
            normPath.StartsWith("docProps/thumbnail.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!deepClean)
        {
            return false;
        }

        return normPath.Equals("word/people.xml", StringComparison.OrdinalIgnoreCase) ||
               normPath.Equals("word/comments.xml", StringComparison.OrdinalIgnoreCase) ||
               normPath.Equals("word/commentsExtended.xml", StringComparison.OrdinalIgnoreCase) ||
               normPath.Equals("word/commentsIds.xml", StringComparison.OrdinalIgnoreCase) ||
               normPath.Equals("word/commentsExtensible.xml", StringComparison.OrdinalIgnoreCase) ||
               (normPath.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase) && normPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) ||
               normPath.StartsWith("xl/threadedComments/", StringComparison.OrdinalIgnoreCase) ||
               normPath.StartsWith("ppt/comments/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOfficeDocumentXmlPart(string normPath) =>
        normPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
        (normPath.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
         normPath.StartsWith("xl/", StringComparison.OrdinalIgnoreCase) ||
         normPath.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase));

    private static void WriteCleanCoreProps(ZipArchive destZip, string entryName)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(CorePropsNs + "coreProperties",
                new XAttribute(XNamespace.Xmlns + "cp", CorePropsNs.NamespaceName)));

        var entry = destZip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        doc.Save(stream);
    }

    private static void WriteCleanAppProps(ZipArchive destZip, string entryName)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ExtendedPropsNs + "Properties"));

        var entry = destZip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        doc.Save(stream);
    }

    private static void WriteCleanedContentTypes(
        ZipArchiveEntry srcEntry,
        ZipArchive destZip,
        IReadOnlySet<string> omittedParts)
    {
        XDocument doc;
        using (var srcStream = srcEntry.Open())
        {
            doc = XDocument.Load(srcStream, LoadOptions.PreserveWhitespace);
        }

        if (doc.Root is not null)
        {
            var overridesToRemove = doc.Root.Elements(ContentTypesNs + "Override")
                .Where(e =>
                {
                    var partName = e.Attribute("PartName")?.Value.TrimStart('/');
                    return partName is not null && omittedParts.Contains(partName);
                })
                .ToList();

            foreach (var elem in overridesToRemove)
            {
                elem.Remove();
            }
        }

        var destEntry = destZip.CreateEntry(srcEntry.FullName, CompressionLevel.Optimal);
        using var outStream = destEntry.Open();
        doc.Save(outStream);
    }

    private static void WriteCleanedRelationships(
        ZipArchiveEntry srcEntry,
        ZipArchive destZip,
        string relsNormPath,
        IReadOnlySet<string> omittedParts)
    {
        XDocument doc;
        using (var srcStream = srcEntry.Open())
        {
            doc = XDocument.Load(srcStream, LoadOptions.PreserveWhitespace);
        }

        if (doc.Root is not null)
        {
            var basePartDir = ResolveRelsBaseDirectory(relsNormPath);
            var relsToRemove = doc.Root.Elements(RelsNs + "Relationship")
                .Where(rel =>
                {
                    var targetMode = rel.Attribute("TargetMode")?.Value;
                    if (string.Equals(targetMode, "External", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    var target = rel.Attribute("Target")?.Value;
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        return false;
                    }

                    var resolvedTarget = ResolveRelativeTarget(basePartDir, target);
                    return omittedParts.Contains(resolvedTarget);
                })
                .ToList();

            foreach (var rel in relsToRemove)
            {
                rel.Remove();
            }
        }

        var destEntry = destZip.CreateEntry(srcEntry.FullName, CompressionLevel.Optimal);
        using var outStream = destEntry.Open();
        doc.Save(outStream);
    }

    private static void WriteDeepCleanedDocumentXml(
        ZipArchiveEntry srcEntry,
        ZipArchive destZip,
        ref int strippedTrackedChanges,
        ref int strippedRsids,
        ref int strippedWatermarks)
    {
        XDocument doc;
        using (var srcStream = srcEntry.Open())
        {
            doc = XDocument.Load(srcStream, LoadOptions.PreserveWhitespace);
        }

        if (doc.Root is not null)
        {
            // Remove deleted revision subtrees, property change history, and comment anchor markers.
            var nodesToDelete = doc.Descendants()
                .Where(e => e.Name.Namespace == WordNs &&
                            (e.Name.LocalName is "del" or "moveFrom" or "commentRangeStart" or "commentRangeEnd" or "commentReference" or "proofErr" ||
                             e.Name.LocalName.EndsWith("PrChange", StringComparison.Ordinal)))
                .ToList();

            foreach (var node in nodesToDelete)
            {
                if (node.Parent is not null)
                {
                    node.Remove();
                    strippedTrackedChanges++;
                }
            }

            // Unwrap accepted insertions (w:ins / w:moveTo) so accepted document text stays intact.
            while (true)
            {
                var insertions = doc.Descendants()
                    .Where(e => e.Name.Namespace == WordNs && e.Name.LocalName is "ins" or "moveTo")
                    .ToList();
                if (insertions.Count == 0)
                {
                    break;
                }

                foreach (var ins in insertions)
                {
                    ins.ReplaceWith(ins.Nodes());
                    strippedTrackedChanges++;
                }
            }

            // Strip edit-session rsid* attributes and clean Unicode watermarks in text runs.
            foreach (var elem in doc.Descendants())
            {
                var rsidAttrs = elem.Attributes()
                    .Where(a => a.Name.LocalName.StartsWith("rsid", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var attr in rsidAttrs)
                {
                    attr.Remove();
                    strippedRsids++;
                }

                if (elem.Name.LocalName == "t" && !elem.HasElements && !string.IsNullOrEmpty(elem.Value))
                {
                    var (cleaned, removedCount) = UnicodeWatermarkScrubber.StripWatermarks(elem.Value);
                    if (removedCount > 0)
                    {
                        elem.Value = cleaned;
                        strippedWatermarks += removedCount;
                    }
                }
            }
        }

        var destEntry = destZip.CreateEntry(srcEntry.FullName, CompressionLevel.Optimal);
        using var outStream = destEntry.Open();
        doc.Save(outStream);
    }

    private static void CopyEntryVerbatim(ZipArchiveEntry srcEntry, ZipArchive destZip)
    {
        var destEntry = destZip.CreateEntry(srcEntry.FullName, CompressionLevel.Optimal);
        using var srcStream = srcEntry.Open();
        using var outStream = destEntry.Open();
        srcStream.CopyTo(outStream);
    }

    private static string NormalizeEntryPath(string path) =>
        path.Replace('\\', '/').TrimStart('/');

    private static string ResolveRelsBaseDirectory(string relsNormPath)
    {
        if (relsNormPath.Equals("_rels/.rels", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var idx = relsNormPath.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase);
        return idx > 0 ? relsNormPath[..idx] : string.Empty;
    }

    private static string ResolveRelativeTarget(string baseDir, string target)
    {
        var normTarget = target.Replace('\\', '/');
        if (normTarget.StartsWith('/'))
        {
            return normTarget.TrimStart('/');
        }

        var segments = new List<string>();
        if (!string.IsNullOrEmpty(baseDir))
        {
            segments.AddRange(baseDir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        foreach (var part in normTarget.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }
            if (part == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }
                continue;
            }
            segments.Add(part);
        }

        return string.Join('/', segments);
    }
}
