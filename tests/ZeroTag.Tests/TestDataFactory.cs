using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace ZeroTag.Tests;

internal static class TestDataFactory
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public static byte[] CreateSamplePngWithChunks(
        int width = 24,
        int height = 16,
        bool includeIccProfile = true,
        bool includePromptChunk = true,
        bool includeC2paChunk = true,
        byte[]? trailingBytes = null)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(40, 120, 220));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var basePng = encoded.ToArray();

        // Find IEND chunk offset (last 12 bytes in standard encoded PNG)
        var iendOffset = FindPngChunkOffset(basePng, "IEND");
        if (iendOffset < 0)
        {
            throw new InvalidOperationException("Encoded base PNG did not contain IEND.");
        }

        using var ms = new MemoryStream();
        ms.Write(basePng, 0, iendOffset);

        if (includeIccProfile)
        {
            // iCCP chunk: profile name + \0 + compression method(0) + minimal zlib stream
            using var iccPayload = new MemoryStream();
            iccPayload.Write("Display P3\0"u8);
            iccPayload.WriteByte(0); // zlib deflate
            using (var zlib = new ZLibStream(iccPayload, CompressionMode.Compress, leaveOpen: true))
            {
                zlib.Write("FAKE_ICC_PROFILE_DATA_FOR_TEST"u8);
            }
            WritePngChunk(ms, "iCCP", iccPayload.ToArray());
        }

        if (includePromptChunk)
        {
            var promptPayload = Encoding.Latin1.GetBytes(
                "parameters\0a photorealistic cyberpunk studio\nNegative prompt: blurry\nSteps: 28, Sampler: DPM++ 2M, CFG scale: 7, Seed: 42");
            WritePngChunk(ms, "tEXt", promptPayload);

            // iTXt chunk with DigitalSourceType
            using var itxt = new MemoryStream();
            itxt.Write("XML:com.adobe.xmp\0"u8);
            itxt.WriteByte(0); // uncompressed
            itxt.WriteByte(0);
            itxt.Write("en\0\0"u8);
            itxt.Write("<x:xmpmeta><DigitalSourceType>trainedAlgorithmicMedia</DigitalSourceType></x:xmpmeta>"u8);
            WritePngChunk(ms, "iTXt", itxt.ToArray());
        }

        if (includeC2paChunk)
        {
            var c2paPayload = "jumb\0c2pa.claimGenerator=OpenAI DALL-E 3"u8.ToArray();
            WritePngChunk(ms, "caBX", c2paPayload);
        }

        // Write original IEND chunk
        ms.Write(basePng, iendOffset, basePng.Length - iendOffset);

        if (trailingBytes is { Length: > 0 })
        {
            ms.Write(trailingBytes);
        }

        return ms.ToArray();
    }

    public static byte[] CreateSampleJpegWithSegments(
        int width = 32,
        int height = 20,
        bool includeApp11C2pa = true,
        bool includeCommentPrompt = true,
        byte[]? trailingBytes = null)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(180, 90, 50));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        var baseJpeg = encoded.ToArray();

        using var ms = new MemoryStream();
        // Write SOI (FF D8)
        ms.Write(baseJpeg, 0, 2);

        if (includeApp11C2pa)
        {
            var jumbPayload = "c2pa.claimGenerator=Midjourney"u8.ToArray();
            using var app11 = new MemoryStream();
            app11.Write("JP"u8);
            Span<byte> xtAndBox = stackalloc byte[14];
            BinaryPrimitives.WriteUInt16BigEndian(xtAndBox[..2], 1); // En: box instance
            BinaryPrimitives.WriteUInt32BigEndian(xtAndBox.Slice(2, 4), 1); // Z: packet sequence
            BinaryPrimitives.WriteUInt32BigEndian(xtAndBox.Slice(6, 4), (uint)(8 + jumbPayload.Length)); // LBox
            "jumb"u8.CopyTo(xtAndBox.Slice(10, 4));
            app11.Write(xtAndBox);
            app11.Write(jumbPayload);
            WriteJpegSegment(ms, 0xEB, app11.ToArray());
        }

        if (includeCommentPrompt)
        {
            WriteJpegSegment(ms, 0xFE, "Steps: 20, Sampler: Euler a, CFG scale: 7, Seed: 1234"u8.ToArray());
        }

        // Write rest of JPEG image (up to EOI)
        ms.Write(baseJpeg, 2, baseJpeg.Length - 2);

        if (trailingBytes is { Length: > 0 })
        {
            ms.Write(trailingBytes);
        }

        return ms.ToArray();
    }

    public static void CreateSyntheticDocx(string filePath, bool includeWatermark = true)
    {
        var parent = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        WriteZipText(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
              <Override PartName="/word/comments.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml"/>
              <Override PartName="/word/people.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.people+xml"/>
              <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>
              <Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>
              <Override PartName="/docProps/custom.xml" ContentType="application/vnd.openxmlformats-officedocument.custom-properties+xml"/>
            </Types>
            """);

        WriteZipText(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
              <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/>
              <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/custom-properties" Target="docProps/custom.xml"/>
            </Relationships>
            """);

        WriteZipText(zip, "word/_rels/document.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments" Target="comments.xml"/>
              <Relationship Id="rId2" Type="http://schemas.microsoft.com/office/2011/relationships/people" Target="people.xml"/>
            </Relationships>
            """);

        WriteZipText(zip, "docProps/core.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
                               xmlns:dc="http://purl.org/dc/elements/1.1/">
              <dc:title>Secret AI Draft</dc:title>
              <dc:creator>Jane Doe</dc:creator>
              <cp:lastModifiedBy>John Reviewer</cp:lastModifiedBy>
              <cp:revision>9</cp:revision>
            </cp:coreProperties>
            """);

        WriteZipText(zip, "docProps/app.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
              <Application>Microsoft Office Word</Application>
              <Company>Acme Secret Corp</Company>
              <Manager>Alice Boss</Manager>
            </Properties>
            """);

        WriteZipText(zip, "docProps/custom.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/custom-properties"/>
            """);

        WriteZipText(zip, "word/comments.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:comments xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:comment w:id="1" w:author="Jane Doe"><w:p><w:r><w:t>Delete AI sentence before sending</w:t></w:r></w:p></w:comment>
            </w:comments>
            """);

        WriteZipText(zip, "word/people.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w15:people xmlns:w15="http://schemas.microsoft.com/office/word/2012/wordml">
              <w15:person w15:author="Jane Doe"/>
            </w15:people>
            """);

        var watermark = includeWatermark ? "\u200B\u200C" : string.Empty;
        WriteZipText(zip, "word/document.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p w:rsidR="00AA1234" w:rsidRDefault="00AA5678">
                  <w:r><w:t>Hello{watermark} World </w:t></w:r>
                  <w:ins w:id="1" w:author="Jane Doe"><w:r><w:t>Accepted Text</w:t></w:r></w:ins>
                  <w:del w:id="2" w:author="John Reviewer"><w:r><w:delText>Deleted Secret</w:delText></w:r></w:del>
                </w:p>
              </w:body>
            </w:document>
            """);
    }

    private static void WriteZipText(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content.TrimStart());
    }

    private static int FindPngChunkOffset(ReadOnlySpan<byte> png, string targetChunk)
    {
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(png.Slice(offset, 4));
            var type = Encoding.ASCII.GetString(png.Slice(offset + 4, 4));
            if (type == targetChunk)
            {
                return offset;
            }
            offset += 12 + len;
        }
        return -1;
    }

    private static void WritePngChunk(Stream dest, string chunkType, byte[] payload)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)payload.Length);
        dest.Write(lenBytes);

        var typeBytes = Encoding.ASCII.GetBytes(chunkType);
        dest.Write(typeBytes);
        dest.Write(payload);

        var crcInput = new byte[4 + payload.Length];
        typeBytes.CopyTo(crcInput, 0);
        payload.CopyTo(crcInput, 4);

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, ComputeCrc32(crcInput));
        dest.Write(crcBytes);
    }

    private static void WriteJpegSegment(Stream dest, byte marker, byte[] payload)
    {
        dest.WriteByte(0xFF);
        dest.WriteByte(marker);
        Span<byte> len = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)(payload.Length + 2));
        dest.Write(len);
        dest.Write(payload);
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320U ^ (c >> 1) : c >> 1;
            }
            table[i] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFU;
        foreach (var b in data)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFU;
    }
}
