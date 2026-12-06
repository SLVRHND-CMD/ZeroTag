using System.Windows;
using ZeroTag.App.Services;
using ZeroTag.App.ViewModels;
using ZeroTag.App.Views;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Routing;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.App;

/// <summary>
/// Application composition root wiring Core services, platform adapters, and MVVM ViewModels.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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

        var pipeline = new SanitizationPipeline(
            inspector,
            new OutputPathResolver(),
            toolLocator,
            processRunner,
            new OpenXmlScrubber(),
            new PngNativeScrubber(),
            new UnicodeWatermarkScrubber(),
            new SkiaPixelRebuilder(),
            adsService);

        var explorerService = new WindowsExplorerService();
        var mainViewModel = new MainViewModel(
            new FileDiscoveryService(),
            inspector,
            pipeline,
            toolLocator,
            new JsonSettingsStore(),
            new WpfFileDialogService(),
            explorerService,
            new InspectorViewModel(explorerService));

        var window = new MainWindow
        {
            DataContext = mainViewModel
        };

        MainWindow = window;
        window.Show();
    }
}
