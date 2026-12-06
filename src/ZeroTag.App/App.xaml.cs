using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;
using ZeroTag.App.Services;
using ZeroTag.App.ViewModels;
using ZeroTag.App.Views;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Routing;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.App;

/// <summary>
/// Application composition root wiring Core services, platform adapters, and MVVM ViewModels.
/// Supports --smoke-test for automated live verification on Windows.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var isSmokeTest = e.Args.Any(static a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        var smokeLogArg = e.Args.FirstOrDefault(static a => a.StartsWith("--smoke-test-log=", StringComparison.OrdinalIgnoreCase));
        var smokeLogPath = smokeLogArg is not null ? smokeLogArg["--smoke-test-log=".Length..] : null;

        string? tempSmokeRoot = null;
        string? smokeSettingsPath = null;
        if (isSmokeTest)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            tempSmokeRoot = Path.Combine(Path.GetTempPath(), $"ZeroTag_Smoke_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempSmokeRoot);
            smokeSettingsPath = Path.Combine(tempSmokeRoot, "settings.json");
        }

        var processRunner = new ProcessRunner();
        var toolLocator = new ExternalToolLocator(processRunner);
        var adsService = new Win32NtfsAdsService();

        var inspector = new CompositeMetadataInspector(
            new PngChunkInspector(),
            new JpegContainerInspector(),
            new WebpAvifMediaInspector(),
            new OpenXmlInspector(),
            new PdfNativeInspector(),
            new UnicodeWatermarkInspector(),
            new ExifToolInspector(toolLocator, processRunner),
            adsService);

        var pixelRebuilder = new SkiaPixelRebuilder();
        var pipeline = new SanitizationPipeline(
            inspector,
            new OutputPathResolver(),
            toolLocator,
            processRunner,
            new OpenXmlScrubber(),
            new PngNativeScrubber(),
            new UnicodeWatermarkScrubber(),
            pixelRebuilder,
            adsService);

        var explorerService = new WindowsExplorerService();
        var mainViewModel = new MainViewModel(
            new FileDiscoveryService(),
            inspector,
            pipeline,
            toolLocator,
            new JsonSettingsStore(smokeSettingsPath),
            new WpfFileDialogService(),
            explorerService,
            new InspectorViewModel(explorerService));

        var window = new MainWindow
        {
            DataContext = mainViewModel
        };

        MainWindow = window;

        if (isSmokeTest)
        {
            window.ShowActivated = false;
            window.WindowState = WindowState.Minimized;
            _ = RunWindowsSmokeTestAsync(mainViewModel, adsService, pixelRebuilder, window, tempSmokeRoot!, smokeLogPath);
            return;
        }

        window.Show();
    }

    private async Task RunWindowsSmokeTestAsync(
        MainViewModel viewModel,
        Win32NtfsAdsService adsService,
        SkiaPixelRebuilder pixelRebuilder,
        MainWindow window,
        string tempRoot,
        string? logPath)
    {
        var report = new StringBuilder();
        try
        {
            // Verify WPF theme resources resolve properly
            _ = FindResource("DiagonalHatchBrush") ?? throw new InvalidOperationException("DiagonalHatchBrush resource missing.");
            _ = FindResource("PrimaryCtaButtonStyle") ?? throw new InvalidOperationException("PrimaryCtaButtonStyle resource missing.");

            window.Show();
            window.UpdateLayout();

            await viewModel.InitializeAsync().ConfigureAwait(true);

            report.AppendLine($"Tools detected: {string.Join(", ", viewModel.ToolStatuses.Select(t => $"{t.ToolName}={(t.IsAvailable ? "OK" : "Missing")}"))}");

            var sourceDir = Path.Combine(tempRoot, "src");
            var customOutDir = Path.Combine(tempRoot, "out");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(customOutDir);

            // 1. Create PNG via SkiaSharp (proves libSkiaSharp native asset works in published binary) + inject AI prompt tEXt chunk
            var pngPath = Path.Combine(sourceDir, "sample.png");
            await File.WriteAllBytesAsync(pngPath, BuildSkiaPngWithPromptChunk()).ConfigureAwait(true);

            // 2. Create Markdown with invisible Unicode watermark + real Windows NTFS Zone.Identifier ADS
            var mdPath = Path.Combine(sourceDir, "note.md");
            await File.WriteAllTextAsync(mdPath, "ZeroTag\u200B smoke test note", new UTF8Encoding(false)).ConfigureAwait(true);
            if (OperatingSystem.IsWindows())
            {
                WriteWindowsZoneIdentifierAds(mdPath, "[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://example.com\r\n");
            }

            // 3. Exercise ViewModel discovery & inspection
            await viewModel.AddPathsAsync([sourceDir]).ConfigureAwait(true);
            if (viewModel.QueuedFiles.Count != 2)
            {
                throw new InvalidOperationException($"Expected 2 queued files, found {viewModel.QueuedFiles.Count}.");
            }

            var pngItem = viewModel.QueuedFiles.First(static q => q.FileName == "sample.png");
            var mdItem = viewModel.QueuedFiles.First(static q => q.FileName == "note.md");

            if (!pngItem.RiskBadges.Contains(RiskCategory.AiPrompt))
            {
                throw new InvalidOperationException("sample.png did not detect AiPrompt risk badge.");
            }
            if (!mdItem.RiskBadges.Contains(RiskCategory.UnicodeWatermark))
            {
                throw new InvalidOperationException("note.md did not detect UnicodeWatermark risk badge.");
            }
            if (OperatingSystem.IsWindows() && !mdItem.RiskBadges.Contains(RiskCategory.NtfsAds))
            {
                throw new InvalidOperationException("note.md did not detect real Windows NTFS Zone.Identifier ADS.");
            }

            // 4. Run StructuralDeepClean into CustomFolder with folder structure preserved
            viewModel.SelectedMode = CleaningMode.StructuralDeepClean;
            viewModel.OutputDestinationMode = OutputDestinationMode.CustomFolder;
            viewModel.CustomOutputDirectory = customOutDir;
            viewModel.PreserveFolderStructure = true;

            await viewModel.CleanAllCommand.ExecuteAsync(null).ConfigureAwait(true);

            foreach (var item in viewModel.QueuedFiles)
            {
                if (item.Status != FileProcessingStatus.VerifiedClean || string.IsNullOrEmpty(item.OutputPath) || !File.Exists(item.OutputPath))
                {
                    throw new InvalidOperationException($"File {item.FileName} did not finish VerifiedClean: {item.Status} ({item.ErrorMessage})");
                }
            }

            if (OperatingSystem.IsWindows())
            {
                var remainingStreams = adsService.EnumerateStreams(mdItem.OutputPath!);
                if (remainingStreams.Count != 0)
                {
                    throw new InvalidOperationException($"Expected 0 ADS streams on cleaned note.md, found {remainingStreams.Count}.");
                }
            }

            // 5. Verify NuclearRebuild via SkiaPixelRebuilder works in published Win-x64 exe
            var nuclearOut = Path.Combine(tempRoot, "nuclear.png");
            var nuclearResult = await pixelRebuilder.RebuildAsync(pngPath, nuclearOut).ConfigureAwait(true);
            if (!File.Exists(nuclearResult.OutputPath))
            {
                throw new InvalidOperationException("SkiaPixelRebuilder did not produce nuclear.png.");
            }

            // 6. Exercise WPF UI selection & About modal layout rendering
            viewModel.SelectedFile = pngItem;
            window.UpdateLayout();
            viewModel.SelectedFile = mdItem;
            window.UpdateLayout();
            viewModel.ToggleAboutCommand.Execute(null);
            if (!viewModel.IsAboutOpen)
            {
                throw new InvalidOperationException("About modal did not open.");
            }
            window.UpdateLayout();
            viewModel.CloseAboutCommand.Execute(null);
            if (viewModel.IsAboutOpen)
            {
                throw new InvalidOperationException("About modal did not close.");
            }

            report.AppendLine($"PASS: WPF UI, MVVM, SkiaSharp, CustomOutput, StructuralDeepClean, and {(OperatingSystem.IsWindows() ? "Win32 NTFS ADS" : "Platform")} smoke checks succeeded.");
            WriteSmokeReport(logPath, report.ToString(), isError: false);
            window.Close();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            report.AppendLine($"FAIL: {ex}");
            WriteSmokeReport(logPath, report.ToString(), isError: true);
            window.Close();
            Shutdown(1);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch (Exception)
            {
                // Ignore temp cleanup races on exit.
            }
        }
    }

    private static void WriteSmokeReport(string? logPath, string content, bool isError)
    {
        if (!string.IsNullOrWhiteSpace(logPath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(logPath));
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(logPath, content, new UTF8Encoding(false));
        }

        if (isError)
        {
            Console.Error.WriteLine(content);
        }
        else
        {
            Console.Out.WriteLine(content);
        }
    }

    private static byte[] BuildSkiaPngWithPromptChunk()
    {
        using var bitmap = new SKBitmap(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(32, 160, 220));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var basePng = data.ToArray();

        // Insert tEXt chunk before IEND (final 12 bytes)
        var iendOffset = basePng.Length - 12;
        var textPayload = Encoding.Latin1.GetBytes("parameters\0Steps: 20, Sampler: Euler a, Seed: 7");
        var typeBytes = "tEXt"u8.ToArray();

        using var ms = new MemoryStream(basePng.Length + textPayload.Length + 12);
        ms.Write(basePng, 0, iendOffset);

        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)textPayload.Length);
        ms.Write(lenBytes);
        ms.Write(typeBytes);
        ms.Write(textPayload);

        var crcData = new byte[4 + textPayload.Length];
        typeBytes.CopyTo(crcData, 0);
        textPayload.CopyTo(crcData, 4);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, ComputeCrc32(crcData));
        ms.Write(crcBytes);

        ms.Write(basePng, iendOffset, 12);
        return ms.ToArray();
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFU;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320U : crc >> 1;
            }
        }
        return crc ^ 0xFFFFFFFFU;
    }

    private static void WriteWindowsZoneIdentifierAds(string filePath, string content)
    {
        using var handle = CreateFileW(
            $"{filePath}:Zone.Identifier",
            dwDesiredAccess: 0x40000000, // GENERIC_WRITE
            dwShareMode: 0,
            IntPtr.Zero,
            dwCreationDisposition: 2, // CREATE_ALWAYS
            dwFlagsAndAttributes: 0x80,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            throw new IOException($"Failed to write Zone.Identifier ADS stream (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        using var fs = new FileStream(handle, FileAccess.Write);
        var bytes = Encoding.UTF8.GetBytes(content);
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);
}
