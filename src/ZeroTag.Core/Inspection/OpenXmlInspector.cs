using System.IO.Compression;
using System.Xml.Linq;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Inspects Office OpenXML (.docx, .xlsx, .pptx) packages for author properties, comments,
/// tracked changes, revision IDs (rsid), custom properties, thumbnails, and invisible Unicode watermarks.
/// </summary>
public sealed class OpenXmlInspector
{
    private static readonly XNamespace WordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public Task<IReadOnlyList<MetadataField>> InspectAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        return Task.Run<IReadOnlyList<MetadataField>>(() =>
        {
            var fields = new List<MetadataField>();

            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

                var commentEntryCount = 0;
                var hasPeopleXml = false;
                var hasCustomProps = false;
                var hasThumbnail = false;
                var trackedChangesCount = 0;
                var rsidCount = 0;
                var watermarkTexts = new List<string>();

                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var normPath = entry.FullName.Replace('\\', '/');

                    if (normPath.Equals("docProps/core.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        InspectCoreOrAppXml(entry, "OpenXML:Core", fields);
                        continue;
                    }

                    if (normPath.Equals("docProps/app.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        InspectCoreOrAppXml(entry, "OpenXML:App", fields);
                        continue;
                    }

                    if (normPath.Equals("docProps/custom.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        hasCustomProps = true;
                        continue;
                    }

                    if (normPath.StartsWith("docProps/thumbnail.", StringComparison.OrdinalIgnoreCase))
                    {
                        hasThumbnail = true;
                        continue;
                    }

                    if (normPath.Equals("word/people.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPeopleXml = true;
                        continue;
                    }

                    if (IsCommentPart(normPath))
                    {
                        commentEntryCount++;
                        continue;
                    }

                    if (normPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                        (normPath.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                         normPath.StartsWith("xl/", StringComparison.OrdinalIgnoreCase) ||
                         normPath.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase)))
                    {
                        InspectXmlPart(entry, ref trackedChangesCount, ref rsidCount, watermarkTexts);
                    }
                }

                if (hasCustomProps)
                {
                    fields.Add(new MetadataField("OpenXML", "CustomProperty", "docProps/custom.xml present", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (hasThumbnail)
                {
                    fields.Add(new MetadataField("OpenXML", "Thumbnail", "Embedded preview thumbnail present", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (hasPeopleXml)
                {
                    fields.Add(new MetadataField("OpenXML", "People", "Author identity list (word/people.xml) present", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (commentEntryCount > 0)
                {
                    fields.Add(new MetadataField("OpenXML", "Comment", $"{commentEntryCount} comment part(s) present", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (trackedChangesCount > 0)
                {
                    fields.Add(new MetadataField("OpenXML", "TrackedChange", $"{trackedChangesCount} tracked revision node(s) (w:ins / w:del / *PrChange)", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (rsidCount > 0)
                {
                    fields.Add(new MetadataField("OpenXML", "RevisionId:rsid", $"{rsidCount} edit session rsid attribute(s)", RiskCategory.HiddenRevisions, "OpenXmlNative"));
                }

                if (watermarkTexts.Count > 0)
                {
                    var combined = string.Concat(watermarkTexts);
                    fields.AddRange(UnicodeWatermarkInspector.InspectText(combined, "OpenXmlNative"));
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

            return fields;
        }, cancellationToken);
    }

    private static bool IsCommentPart(string normPath) =>
        normPath.Equals("word/comments.xml", StringComparison.OrdinalIgnoreCase) ||
        normPath.Equals("word/commentsExtended.xml", StringComparison.OrdinalIgnoreCase) ||
        normPath.Equals("word/commentsIds.xml", StringComparison.OrdinalIgnoreCase) ||
        normPath.Equals("word/commentsExtensible.xml", StringComparison.OrdinalIgnoreCase) ||
        (normPath.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase) && normPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) ||
        normPath.StartsWith("xl/threadedComments/", StringComparison.OrdinalIgnoreCase) ||
        normPath.StartsWith("ppt/comments/", StringComparison.OrdinalIgnoreCase);

    private static void InspectCoreOrAppXml(ZipArchiveEntry entry, string groupName, ICollection<MetadataField> fields)
    {
        try
        {
            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            if (doc.Root is null)
            {
                return;
            }

            foreach (var elem in doc.Root.Elements())
            {
                var value = elem.Value.Trim();
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                var key = elem.Name.LocalName;
                if (key is "Pages" or "Words" or "Characters" or "Lines" or "Paragraphs" or "CharactersWithSpaces" or "ScaleCrop" or "LinksUpToDate" or "SharedDoc" or "AppVersion")
                {
                    continue;
                }

                RiskCategory category;
                if (key is "lastModifiedBy" or "revision" or "TotalTime" or "Template")
                {
                    category = RiskCategory.HiddenRevisions;
                }
                else
                {
                    category = RiskClassifier.Classify(groupName, key, value);
                    if (category == RiskCategory.GeneralMetadata)
                    {
                        category = RiskCategory.GpsExif;
                    }
                }

                fields.Add(new MetadataField(groupName, key, value, category, "OpenXmlNative"));
            }
        }
        catch (Exception)
        {
            // Ignore malformed metadata XML during inspection.
        }
    }

    private static void InspectXmlPart(
        ZipArchiveEntry entry,
        ref int trackedChangesCount,
        ref int rsidCount,
        ICollection<string> watermarkTexts)
    {
        try
        {
            using var stream = entry.Open();
            var doc = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            if (doc.Root is null)
            {
                return;
            }

            foreach (var element in doc.Descendants())
            {
                var localName = element.Name.LocalName;

                if (element.Name.Namespace == WordNs &&
                    (localName is "ins" or "del" || localName.EndsWith("PrChange", StringComparison.Ordinal)))
                {
                    trackedChangesCount++;
                }

                foreach (var attr in element.Attributes())
                {
                    if (attr.Name.LocalName.StartsWith("rsid", StringComparison.OrdinalIgnoreCase))
                    {
                        rsidCount++;
                    }
                }

                if (localName == "t" && !element.HasElements && !string.IsNullOrEmpty(element.Value))
                {
                    if (UnicodeWatermarkInspector.FindWatermarks(element.Value).Count > 0)
                    {
                        watermarkTexts.Add(element.Value);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Ignore malformed part XML during inspection.
        }
    }
}
