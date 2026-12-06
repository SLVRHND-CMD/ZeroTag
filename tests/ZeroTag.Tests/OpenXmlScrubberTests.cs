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

    [Theory]
    [InlineData(".xlsx", "xl/comments1.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/_rels/sheet1.xml.rels", "../comments1.xml")]
    [InlineData(".pptx", "ppt/comments/comment1.xml", "ppt/slides/slide1.xml", "ppt/slides/_rels/slide1.xml.rels", "../comments/comment1.xml")]
    public async Task DeepClean_XlsxAndPptx_StripsAuthorsCommentsAndWatermarks_WhileKeepingContent(
        string ext,
        string commentPart,
        string contentPart,
        string relsPart,
        string commentTarget)
    {
        Directory.CreateDirectory(_tempDir);
        var src = Path.Combine(_tempDir, $"deck{ext}");
        var dst = Path.Combine(_tempDir, "Cleaned", $"deck{ext}");

        CreateOfficePackage(src, commentPart, contentPart, relsPart, commentTarget);

        var inspector = new OpenXmlInspector();
        var before = await inspector.InspectAsync(src);
        Assert.Contains(before, f => f.Key == "creator");
        Assert.Contains(before, f => f.Key == "Comment");
        Assert.Contains(before, f => f.Category == RiskCategory.UnicodeWatermark);

        await new OpenXmlScrubber().ScrubAsync(src, dst, deepClean: true);

        var after = await inspector.InspectAsync(dst);
        Assert.DoesNotContain(after, f => RiskClassifier.IsRiskCategory(f.Category));

        using var archive = ZipFile.OpenRead(dst);
        Assert.Null(archive.GetEntry(commentPart));
        Assert.Null(archive.GetEntry("docProps/custom.xml"));

        using var reader = new StreamReader(archive.GetEntry(contentPart)!.Open());
        var contentXml = await reader.ReadToEndAsync();
        Assert.Contains("Quarterly Revenue", contentXml, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200B", contentXml, StringComparison.Ordinal);
    }

    private static void CreateOfficePackage(
        string filePath,
        string commentPart,
        string contentPart,
        string relsPart,
        string commentTarget)
    {
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        WriteZip(zip, "[Content_Types].xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/{commentPart}" ContentType="application/xml"/>
            </Types>
            """);
        WriteZip(zip, "docProps/core.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/">
              <dc:creator>AI Assistant</dc:creator>
            </cp:coreProperties>
            """);
        WriteZip(zip, "docProps/app.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
              <Company>Secret Labs</Company>
            </Properties>
            """);
        WriteZip(zip, "docProps/custom.xml", "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\"/>");
        WriteZip(zip, commentPart, "<comments><comment author=\"AI Reviewer\">Internal note</comment></comments>");
        WriteZip(zip, relsPart, $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments" Target="{commentTarget}"/>
            </Relationships>
            """);
        WriteZip(zip, contentPart, "<root xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:t>Quarterly\u200B Revenue</a:t></root>");
    }

    private static void WriteZip(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content.TrimStart());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
