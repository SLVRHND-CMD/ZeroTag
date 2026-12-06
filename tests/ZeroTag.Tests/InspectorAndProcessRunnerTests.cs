using System.Buffers.Binary;
using System.Text;
using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Tools;

namespace ZeroTag.Tests;

public sealed class InspectorAndProcessRunnerTests
{
    [Fact]
    public void PdfNativeInspector_DetectsInfoXmpAndIncrementalSaves()
    {
        const string pdf = """
            %PDF-1.5
            1 0 obj << /Author (Alice Writer) /Creator (Midjourney Export) >> endobj
            2 0 obj <x:xmpmeta><DigitalSourceType>trainedAlgorithmicMedia</DigitalSourceType></x:xmpmeta> endobj
            %%EOF
            3 0 obj << /Author (Bob Reviewer) >> endobj
            %%EOF
            """;

        var fields = PdfNativeInspector.InspectBytes(Encoding.Latin1.GetBytes(pdf));

        Assert.Contains(fields, f => f.Key == "IncrementalSave" && f.Category == RiskCategory.HiddenRevisions);
        Assert.Contains(fields, f => f.Key == "Author" && f.Value == "Bob Reviewer");
        Assert.Contains(fields, f => f.Group == "XMP" && f.Category == RiskCategory.AiC2pa);
    }

    [Fact]
    public void WebpAvifMediaInspector_DetectsWebpAndIsoBmffC2paAndIcc()
    {
        // Minimal WebP RIFF with EXIF, XMP, ICCP, and C2PA chunks
        using var webp = new MemoryStream();
        webp.Write("RIFF"u8);
        webp.Write(new byte[4]);
        webp.Write("WEBP"u8);
        WriteRiffChunk(webp, "ICCP", "sRGB"u8.ToArray());
        WriteRiffChunk(webp, "EXIF", [1, 2, 3, 4]);
        WriteRiffChunk(webp, "C2PA", "jumb"u8.ToArray());
        WriteRiffChunk(webp, "XMP ", "<x:xmpmeta>trainedAlgorithmicMedia</x:xmpmeta>"u8.ToArray());
        var webpBytes = webp.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(webpBytes.AsSpan(4, 4), (uint)(webpBytes.Length - 8));

        var webpFields = WebpAvifMediaInspector.InspectWebp(webpBytes);
        Assert.Contains(webpFields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "WebP:ICCP");
        Assert.Contains(webpFields, f => f.Category == RiskCategory.GpsExif && f.Key == "WebP:EXIF");
        Assert.Contains(webpFields, f => f.Category == RiskCategory.AiC2pa && f.Key == "WebP:C2PA");
        Assert.Contains(webpFields, f => f.Category == RiskCategory.AiC2pa && f.Key == "WebP:XMP");

        // Minimal ISOBMFF (AVIF/MP4) with ftyp + C2PA uuid + colr prof + udta/©ART
        using var iso = new MemoryStream();
        WriteIsoBox(iso, "ftyp", "avif\0\0\0\0"u8.ToArray());
        byte[] c2paUuid = [0xD8, 0xFE, 0xC3, 0xD6, 0x1B, 0x0E, 0x48, 0x3C, 0x92, 0x97, 0x58, 0x28, 0x87, 0x7E, 0xC4, 0x81, 0x01, 0x02];
        WriteIsoBox(iso, "uuid", c2paUuid);
        WriteIsoBox(iso, "colr", "profICC_DATA"u8.ToArray());
        using var artBox = new MemoryStream();
        WriteIsoBox(artBox, "©ART", "\0\0\0\0Suno AI"u8.ToArray());
        WriteIsoBox(iso, "udta", artBox.ToArray());

        var isoFields = WebpAvifMediaInspector.InspectIsoBmff(iso.ToArray());
        Assert.Contains(isoFields, f => f.Category == RiskCategory.AiC2pa && f.Key == "ISOBMFF:C2PA_UUID");
        Assert.Contains(isoFields, f => f.Category == RiskCategory.PreservedProfile && f.Key == "ISOBMFF:colr");
        Assert.Contains(isoFields, f => f.Category == RiskCategory.AiC2pa && f.Key == "Atom:©ART");
    }

    [Fact]
    public void ExifToolInspector_FiltersStructuralNoiseAndKeepsRealRisksAndProfiles()
    {
        const string json = """
            [{
              "SourceFile": "/tmp/sample.mp4",
              "ExifTool:ExifToolVersion": 12.76,
              "System:FileName": "sample.mp4",
              "File:MIMEType": "video/mp4",
              "File:ID3Size": 20,
              "JFIF:JFIFVersion": 1.01,
              "MPEG:AudioBitrate": "64 kbps",
              "QuickTime:MajorBrand": "MP4 Base Media v1",
              "QuickTime:CreateDate": "0000:00:00 00:00:00",
              "Track1:VideoFrameRate": 25,
              "Composite:Duration": "0.52 s",
              "Vorbis:Vendor": "ffmpeg",
              "IFD0:Orientation": "Rotate 90 CW",
              "ICC_Profile:ProfileDescription": "Display P3",
              "EXIF:Make": "Sony",
              "XMP:DigitalSourceType": "trainedAlgorithmicMedia",
              "PNG:Parameters": "Steps: 25, Sampler: Euler a"
            }]
            """;

        var fields = ExifToolInspector.ParseJsonOutput(json);

        Assert.Equal(5, fields.Count);
        Assert.Contains(fields, f => f.Key == "Orientation" && f.Category == RiskCategory.PreservedProfile);
        Assert.Contains(fields, f => f.Key == "ProfileDescription" && f.Category == RiskCategory.PreservedProfile);
        Assert.Contains(fields, f => f.Key == "Make" && f.Category == RiskCategory.GpsExif);
        Assert.Contains(fields, f => f.Key == "DigitalSourceType" && f.Category == RiskCategory.AiC2pa);
        Assert.Contains(fields, f => f.Key == "Parameters" && f.Category == RiskCategory.AiPrompt);
    }

    [Fact]
    public async Task ProcessRunner_CapturesOutput_TreatsArgumentsLiterally_AndHonorsCancellationAndTimeout()
    {
        var runner = new ProcessRunner();

        if (OperatingSystem.IsWindows())
        {
            var scriptPath = Path.Combine(Path.GetTempPath(), $"ZeroTag_ArgTest_{Guid.NewGuid():N}.ps1");
            await File.WriteAllTextAsync(scriptPath, "param($a, $b)\nWrite-Output \"$a $b\"\n");
            try
            {
                var literalResult = await runner.RunAsync(
                    "powershell.exe",
                    ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", scriptPath, "$(whoami)", "; rm -rf /tmp/fake"]);
                Assert.Equal(0, literalResult.ExitCode);
                Assert.False(literalResult.TimedOut);
                Assert.Equal("$(whoami) ; rm -rf /tmp/fake", literalResult.StandardOutput.Trim());
            }
            finally
            {
                if (File.Exists(scriptPath))
                {
                    File.Delete(scriptPath);
                }
            }

            var failResult = await runner.RunAsync("cmd.exe", ["/c", "exit", "7"]);
            Assert.Equal(7, failResult.ExitCode);

            var timeoutResult = await runner.RunAsync("ping.exe", ["-n", "6", "127.0.0.1"], timeout: TimeSpan.FromMilliseconds(250));
            Assert.True(timeoutResult.TimedOut);

            using var winCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => runner.RunAsync("ping.exe", ["-n", "6", "127.0.0.1"], cancellationToken: winCts.Token));
            return;
        }

        // 1. Shell-metacharacter literal preservation (never interpreted by /bin/sh)
        var linuxLiteral = await runner.RunAsync("/bin/echo", ["$(whoami)", "; rm -rf /tmp/fake"]);
        Assert.Equal(0, linuxLiteral.ExitCode);
        Assert.False(linuxLiteral.TimedOut);
        Assert.Equal("$(whoami) ; rm -rf /tmp/fake", linuxLiteral.StandardOutput.Trim());

        // 2. Non-zero exit code
        var linuxFail = await runner.RunAsync("/bin/false", []);
        Assert.NotEqual(0, linuxFail.ExitCode);

        // 3. Timeout kills process cleanly
        var linuxTimeout = await runner.RunAsync("/bin/sleep", ["5"], timeout: TimeSpan.FromMilliseconds(100));
        Assert.True(linuxTimeout.TimedOut);

        // 4. CancellationToken cancels promptly
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync("/bin/sleep", ["5"], cancellationToken: cts.Token));
    }

    private static void WriteRiffChunk(Stream stream, string fourCc, byte[] payload)
    {
        stream.Write(Encoding.ASCII.GetBytes(fourCc));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)payload.Length);
        stream.Write(size);
        stream.Write(payload);
        if ((payload.Length & 1) == 1)
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteIsoBox(Stream stream, string fourCc, byte[] payload)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)(8 + payload.Length));
        stream.Write(size);
        stream.Write(Encoding.Latin1.GetBytes(fourCc));
        stream.Write(payload);
    }
}
