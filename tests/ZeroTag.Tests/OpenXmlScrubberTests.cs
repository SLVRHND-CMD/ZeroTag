using System.IO.Compression;
using System.Xml.Linq;
using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Sanitization;

namespace ZeroTag.Tests;

public sealed class OpenXmlScrubberTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ZeroTag_Docx_{Guid.NewGuid():N}");

    [Fact]
    public async Task DeepClean_StripsAuthorsCommentsTrackedChangesRsidsAndWatermarks_WhileKeepingAcceptedText()
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, "draft.docx");
        var dst = Path.Combine(_tempDir, "Cleaned", "draft.docx");

        TestDataFactory.CreateSyntheticDocx(src, includeWatermark: true);

        var inspector = new OpenXmlInspector();
        var beforeFields = await inspector.InspectAsync(src);

        Assert.Contains(beforeFields, f => f.Key == "creator" && f.Value == "Jane Doe");
        Assert.Contains(beforeFields, f => f.Key == "Company" && f.Value == "Acme Secret Corp");
        Assert.Contains(beforeFields, f => f.Key == "Comment");
        Assert.Contains(beforeFields, f => f.Key == "People");
        Assert.Contains(beforeFields, f => f.Key == "TrackedChange");
        Assert.Contains(beforeFields, f => f.Key == "RevisionId:rsid");
        Assert.Contains(beforeFields, f => f.Category == RiskCategory.UnicodeWatermark);

        var scrubber = new OpenXmlScrubber();
        await scrubber.ScrubAsync(src, dst, deepClean: true);

        var afterFields = await inspector.InspectAsync(dst);
        Assert.DoesNotContain(afterFields, f => RiskClassifier.IsRiskCategory(f.Category));

        using var archive = ZipFile.OpenRead(dst);
        Assert.Null(archive.GetEntry("docProps/custom.xml"));
        Assert.Null(archive.GetEntry("word/comments.xml"));
        Assert.Null(archive.GetEntry("word/people.xml"));

        var docEntry = archive.GetEntry("word/document.xml");
        Assert.NotNull(docEntry);
        using var stream = docEntry!.Open();
        var docXml = XDocument.Load(stream);
        var fullText = string.Concat(docXml.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));

        Assert.Contains("Hello World", fullText);
        Assert.Contains("Accepted Text", fullText);
        Assert.DoesNotContain("Deleted Secret", fullText);
        Assert.DoesNotContain("\u200B", fullText, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200C", fullText, StringComparison.Ordinal);

        // Ensure Content_Types and rels were cleaned of deleted parts
        var relsEntry = archive.GetEntry("word/_rels/document.xml.rels");
        Assert.NotNull(relsEntry);
        using var relsReader = new StreamReader(relsEntry!.Open());
        var relsText = await relsReader.ReadToEndAsync();
        Assert.DoesNotContain("comments.xml", relsText);
        Assert.DoesNotContain("people.xml", relsText);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
