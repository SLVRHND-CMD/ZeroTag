using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZeroTag.App.Services;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Routing;
using ZeroTag.Core.Sanitization;
using ZeroTag.Core.Tools;

namespace ZeroTag.App.ViewModels;

/// <summary>
/// Main application view-model coordinating drag-and-drop discovery, tool probing,
/// cleaning mode selection, output destination persistence, and async batch sanitization.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly FileDiscoveryService _discoveryService;
    private readonly IMetadataInspector _inspector;
    private readonly ISanitizationPipeline _pipeline;
    private readonly IExternalToolLocator _toolLocator;
    private readonly JsonSettingsStore _settingsStore;
    private readonly IFileDialogService _fileDialogService;
    private readonly IExplorerService _explorerService;
    private bool _settingsInitialized;

    public MainViewModel(
        FileDiscoveryService discoveryService,
        IMetadataInspector inspector,
        ISanitizationPipeline pipeline,
        IExternalToolLocator toolLocator,
        JsonSettingsStore settingsStore,
        IFileDialogService fileDialogService,
        IExplorerService explorerService,
        InspectorViewModel inspectorViewModel)
    {
        _discoveryService = discoveryService;
        _inspector = inspector;
        _pipeline = pipeline;
        _toolLocator = toolLocator;
        _settingsStore = settingsStore;
        _fileDialogService = fileDialogService;
        _explorerService = explorerService;
        Inspector = inspectorViewModel;

        QueuedFiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasQueuedFiles));
            OnPropertyChanged(nameof(CleanButtonLabel));
            CleanAllCommand.NotifyCanExecuteChanged();
            RescanAllCommand.NotifyCanExecuteChanged();
            RefreshFilteredQueue();
        };
    }

    public InspectorViewModel Inspector { get; }

    public ObservableCollection<QueuedFileViewModel> QueuedFiles { get; } = [];

    public ObservableCollection<QueuedFileViewModel> FilteredFiles { get; } = [];

    public ObservableCollection<ToolAvailabilityStatus> ToolStatuses { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNuclearMode))]
    private CleaningMode _selectedMode = CleaningMode.LosslessScrub;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomOutputMode))]
    [NotifyPropertyChangedFor(nameof(OutputDestinationPreview))]
    private OutputDestinationMode _outputDestinationMode = OutputDestinationMode.CleanedSubfolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputDestinationPreview))]
    private string _customOutputDirectory = string.Empty;

    [ObservableProperty]
    private bool _preserveFolderStructure = true;

    [ObservableProperty]
    private string _activeQueueFilter = "All";

    [ObservableProperty]
    private QueuedFileViewModel? _selectedFile;

    [ObservableProperty]
    private bool _isDragOver;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RescanAllCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private double _batchProgressPercent;

    [ObservableProperty]
    private string _statusSummary = "Drop files or folders to inspect and clean locally";

    [ObservableProperty]
    private string? _outputValidationMessage;

    [ObservableProperty]
    private bool _isAboutOpen;

    public bool IsNuclearMode => SelectedMode == CleaningMode.NuclearRebuild;

    public bool IsCustomOutputMode => OutputDestinationMode == OutputDestinationMode.CustomFolder;

    public bool HasQueuedFiles => QueuedFiles.Count > 0;

    public string CleanButtonLabel => QueuedFiles.Count == 0
        ? "Clean files"
        : $"Clean {QueuedFiles.Count} file{(QueuedFiles.Count == 1 ? "" : "s")}";

    public string OutputDestinationPreview => IsCustomOutputMode
        ? (string.IsNullOrWhiteSpace(CustomOutputDirectory) ? "Select a destination folder..." : CustomOutputDirectory)
        : "Cleaned/ next to each source file";

    public async Task InitializeAsync()
    {
        var settings = await _settingsStore.LoadAsync().ConfigureAwait(true);
        SelectedMode = settings.DefaultMode;
        OutputDestinationMode = settings.OutputMode;
        CustomOutputDirectory = settings.CustomOutputDirectory;
        PreserveFolderStructure = settings.PreserveFolderStructure;
        _settingsInitialized = true;

        await RefreshToolStatusAsync().ConfigureAwait(true);
    }

    public async Task RefreshToolStatusAsync()
    {
        var statuses = await _toolLocator.ProbeAllAsync().ConfigureAwait(true);
        ToolStatuses.Clear();
        foreach (var status in statuses)
        {
            ToolStatuses.Add(status);
        }
    }

    public async Task AddPathsAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var pathList = paths.Where(static p => !string.IsNullOrWhiteSpace(p)).ToArray();
        if (pathList.Length == 0)
        {
            return;
        }

        IsBusy = true;
        StatusSummary = "Discovering supported files...";
        try
        {
            var excludedOutput = IsCustomOutputMode && !string.IsNullOrWhiteSpace(CustomOutputDirectory)
                ? CustomOutputDirectory
                : null;

            var discovered = await _discoveryService
                .DiscoverAsync(pathList, excludedOutput, cancellationToken)
                .ConfigureAwait(true);

            var addedItems = new List<QueuedFileViewModel>();
            var existingPaths = new HashSet<string>(
                QueuedFiles.Select(static q => Path.GetFullPath(q.File.FullPath)),
                StringComparer.OrdinalIgnoreCase);

            foreach (var file in discovered)
            {
                var canonical = Path.GetFullPath(file.FullPath);
                if (!existingPaths.Add(canonical))
                {
                    continue;
                }

                var item = new QueuedFileViewModel(file);
                QueuedFiles.Add(item);
                addedItems.Add(item);
            }

            if (SelectedFile is null && QueuedFiles.Count > 0)
            {
                SelectedFile = QueuedFiles[0];
            }

            RefreshFilteredQueue();

            if (addedItems.Count == 0)
            {
                StatusSummary = QueuedFiles.Count == 0
                    ? "No supported files found in selection"
                    : $"{QueuedFiles.Count} file{(QueuedFiles.Count == 1 ? "" : "s")} in queue";
                return;
            }

            await ScanItemsAsync(addedItems, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedFileChanged(QueuedFileViewModel? value)
    {
        Inspector.SelectedFile = value;
    }

    partial void OnSelectedModeChanged(CleaningMode value) => PersistSettingsFireAndForget();

    partial void OnOutputDestinationModeChanged(OutputDestinationMode value)
    {
        OutputValidationMessage = null;
        PersistSettingsFireAndForget();
    }

    partial void OnCustomOutputDirectoryChanged(string value)
    {
        OutputValidationMessage = null;
        PersistSettingsFireAndForget();
    }

    partial void OnPreserveFolderStructureChanged(bool value) => PersistSettingsFireAndForget();

    partial void OnActiveQueueFilterChanged(string value) => RefreshFilteredQueue();

    [RelayCommand]
    private async Task BrowseFilesAsync()
    {
        var files = _fileDialogService.PickFiles();
        if (files.Count > 0)
        {
            await AddPathsAsync(files).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        var folders = _fileDialogService.PickFolders();
        if (folders.Count > 0)
        {
            await AddPathsAsync(folders).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void ChooseOutputFolder()
    {
        var selected = _fileDialogService.PickOutputFolder(CustomOutputDirectory);
        if (!string.IsNullOrWhiteSpace(selected))
        {
            CustomOutputDirectory = selected;
            OutputDestinationMode = OutputDestinationMode.CustomFolder;
            OutputValidationMessage = null;
        }
    }

    [RelayCommand]
    private void OpenCustomOutputFolder()
    {
        if (!string.IsNullOrWhiteSpace(CustomOutputDirectory) && Directory.Exists(CustomOutputDirectory))
        {
            _explorerService.OpenFolderOrSelectFile(CustomOutputDirectory);
        }
    }

    private bool CanRunBatch() => !IsBusy && QueuedFiles.Count > 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunBatch))]
    private async Task CleanAllAsync(CancellationToken cancellationToken)
    {
        if (OutputDestinationMode == OutputDestinationMode.CustomFolder &&
            string.IsNullOrWhiteSpace(CustomOutputDirectory))
        {
            OutputValidationMessage = "Choose a custom output folder or switch back to Cleaned/ subfolder.";
            return;
        }

        OutputValidationMessage = null;
        IsBusy = true;
        BatchProgressPercent = 0;

        var options = new SanitizationOptions(
            SelectedMode,
            OutputDestinationMode,
            CustomOutputDirectory,
            PreserveFolderStructure);

        var items = QueuedFiles.ToArray();
        var reservedOutputPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;
        var totalRemovedTraces = 0;

        try
        {
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                item.Status = FileProcessingStatus.Cleaning;
                item.StatusLabel = "Cleaning...";
                item.ProgressPercent = 10;
                StatusSummary = $"Cleaning {item.FileName} ({completed + 1} of {items.Length})...";

                var progress = new Progress<double>(pct => item.ProgressPercent = pct);
                var result = await _pipeline
                    .SanitizeFileAsync(item.File, options, reservedOutputPaths, progress, cancellationToken)
                    .ConfigureAwait(true);

                item.ApplySanitizationResult(result);
                if (ReferenceEquals(item, SelectedFile))
                {
                    Inspector.NotifySelectedFileCompletedCleaning();
                }

                totalRemovedTraces += result.Diff?.RemovedCount ?? 0;
                completed++;
                BatchProgressPercent = completed * 100.0 / items.Length;
                RefreshFilteredQueue();
            }

            var cleanCount = items.Count(static x => x.IsClean);
            StatusSummary = $"{cleanCount} of {items.Length} files verified clean · {totalRemovedTraces} traces removed";
        }
        catch (OperationCanceledException)
        {
            foreach (var item in items.Where(static i => i.IsProcessing))
            {
                item.Status = FileProcessingStatus.Ready;
                item.StatusLabel = "Cancelled";
                item.ProgressPercent = 0;
            }
            StatusSummary = $"Cancelled after {completed} of {items.Length} files";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunBatch))]
    private async Task RescanAllAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            await ScanItemsAsync(QueuedFiles.ToArray(), cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RemoveFile(QueuedFileViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        var idx = QueuedFiles.IndexOf(item);
        if (idx < 0)
        {
            return;
        }

        QueuedFiles.RemoveAt(idx);
        if (ReferenceEquals(SelectedFile, item))
        {
            SelectedFile = QueuedFiles.Count == 0
                ? null
                : QueuedFiles[Math.Min(idx, QueuedFiles.Count - 1)];
        }

        UpdateIdleSummary();
    }

    [RelayCommand]
    private void ClearQueue()
    {
        if (IsBusy)
        {
            return;
        }

        QueuedFiles.Clear();
        SelectedFile = null;
        BatchProgressPercent = 0;
        OutputValidationMessage = null;
        UpdateIdleSummary();
    }

    [RelayCommand]
    private void SetQueueFilter(string filter)
    {
        if (!string.IsNullOrWhiteSpace(filter))
        {
            ActiveQueueFilter = filter;
        }
    }

    [RelayCommand]
    private void ToggleAbout() => IsAboutOpen = !IsAboutOpen;

    [RelayCommand]
    private void CloseAbout() => IsAboutOpen = false;

    private async Task ScanItemsAsync(IReadOnlyList<QueuedFileViewModel> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        BatchProgressPercent = 0;
        var scanned = 0;

        try
        {
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                item.Status = FileProcessingStatus.Scanning;
                item.StatusLabel = "Scanning...";
                item.ProgressPercent = 35;
                StatusSummary = $"Inspecting {item.FileName} ({scanned + 1} of {items.Count})...";

                var inspection = await _inspector.InspectAsync(item.File.FullPath, cancellationToken).ConfigureAwait(true);
                item.ApplyInspection(inspection);

                scanned++;
                BatchProgressPercent = scanned * 100.0 / items.Count;
            }

            RefreshFilteredQueue();
            UpdateIdleSummary();
        }
        catch (OperationCanceledException)
        {
            StatusSummary = "Scan cancelled";
        }
    }

    private void RefreshFilteredQueue()
    {
        FilteredFiles.Clear();
        foreach (var item in QueuedFiles)
        {
            var include = ActiveQueueFilter switch
            {
                "AiTraces" => item.HasAiTraces,
                "Pending" => item.Status is FileProcessingStatus.Queued or FileProcessingStatus.Ready or FileProcessingStatus.Scanning,
                "Clean" => item.IsClean,
                _ => true
            };

            if (include)
            {
                FilteredFiles.Add(item);
            }
        }
    }

    private void UpdateIdleSummary()
    {
        if (QueuedFiles.Count == 0)
        {
            StatusSummary = "Drop files or folders to inspect and clean locally";
            return;
        }

        var totalTraces = QueuedFiles.Sum(static q => q.DetectedTraceCount);
        var cleanCount = QueuedFiles.Count(static q => q.IsClean);
        StatusSummary = cleanCount > 0
            ? $"{QueuedFiles.Count} files queued · {cleanCount} verified clean · {totalTraces} detected traces"
            : $"{QueuedFiles.Count} file{(QueuedFiles.Count == 1 ? "" : "s")} queued · {totalTraces} detected trace{(totalTraces == 1 ? "" : "s")}";
    }

    private void PersistSettingsFireAndForget()
    {
        if (!_settingsInitialized)
        {
            return;
        }

        var snapshot = new UserSettings(
            SelectedMode,
            OutputDestinationMode,
            CustomOutputDirectory,
            PreserveFolderStructure);

        _ = Task.Run(async () =>
        {
            try
            {
                await _settingsStore.SaveAsync(snapshot).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Ignore non-fatal settings write issues.
            }
        });
    }
}
