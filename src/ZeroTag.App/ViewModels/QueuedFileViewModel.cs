using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;

namespace ZeroTag.App.ViewModels;

public enum FileProcessingStatus
{
    Queued,
    Scanning,
    Ready,
    Cleaning,
    VerifiedClean,
    ResidualWarning,
    Error
}

/// <summary>
/// Observable view-model representing a single queued source file and its scan/clean results.
/// </summary>
public sealed partial class QueuedFileViewModel : ObservableObject
{
    public QueuedFileViewModel(DiscoveredFile file)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
    }

    public DiscoveredFile File { get; }

    public string FileName => Path.GetFileName(File.FullPath);

    public FileCategory Category => File.Category;

    public long SizeBytes => File.SizeBytes;

    public string CategoryLabel => File.Category switch
    {
        FileCategory.Image => "Image",
        FileCategory.Pdf => "PDF",
        FileCategory.OfficeOpenXml => "Office",
        FileCategory.Video => "Video",
        FileCategory.Audio => "Audio",
        FileCategory.PlainText => "Text",
        _ => "File"
    };

    public string LocationSubtitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(File.SourceRootDirectory))
            {
                var rel = Path.GetRelativePath(File.SourceRootDirectory, File.FullPath);
                var relDir = Path.GetDirectoryName(rel);
                var rootName = Path.GetFileName(File.SourceRootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return string.IsNullOrEmpty(relDir) || relDir == "."
                    ? rootName
                    : Path.Combine(rootName, relDir);
            }

            return Path.GetFileName(Path.GetDirectoryName(File.FullPath) ?? string.Empty);
        }
    }

    public ObservableCollection<RiskCategory> RiskBadges { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProcessing))]
    [NotifyPropertyChangedFor(nameof(IsClean))]
    [NotifyPropertyChangedFor(nameof(HasResidualWarning))]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowProgressRing))]
    private FileProcessingStatus _status = FileProcessingStatus.Queued;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusLabel = "Queued";

    [ObservableProperty]
    private string? _outputPath;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetectedTraceCount))]
    private MetadataInspectionResult? _beforeMetadata;

    [ObservableProperty]
    private MetadataInspectionResult? _afterMetadata;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemovedTraceCount))]
    private MetadataDiffResult? _diffResult;

    public bool IsProcessing => Status is FileProcessingStatus.Scanning or FileProcessingStatus.Cleaning;

    public bool ShowProgressRing => IsProcessing;

    public bool IsClean => Status == FileProcessingStatus.VerifiedClean;

    public bool HasResidualWarning => Status == FileProcessingStatus.ResidualWarning;

    public bool HasError => Status == FileProcessingStatus.Error;

    public bool HasAiTraces => RiskBadges.Any(static r => r is RiskCategory.AiC2pa or RiskCategory.AiPrompt);

    public int DetectedTraceCount =>
        BeforeMetadata?.Fields.Count(static f => RiskClassifier.IsRiskCategory(f.Category)) ?? 0;

    public int RemovedTraceCount => DiffResult?.RemovedCount ?? 0;

    public void ApplyInspection(MetadataInspectionResult inspection)
    {
        BeforeMetadata = inspection;
        AfterMetadata = null;
        DiffResult = null;
        OutputPath = null;
        ErrorMessage = null;

        RiskBadges.Clear();
        foreach (var risk in inspection.DetectedRisks)
        {
            RiskBadges.Add(risk);
        }

        Status = FileProcessingStatus.Ready;
        ProgressPercent = 0;
        StatusLabel = inspection.DetectedRisks.Count > 0
            ? $"{DetectedTraceCount} trace{(DetectedTraceCount == 1 ? "" : "s")}"
            : "No risks";
        OnPropertyChanged(nameof(HasAiTraces));
    }

    public void ApplySanitizationResult(FileSanitizationResult result)
    {
        if (result.BeforeInspection is not null)
        {
            BeforeMetadata = result.BeforeInspection;
            RiskBadges.Clear();
            foreach (var risk in result.BeforeInspection.DetectedRisks)
            {
                RiskBadges.Add(risk);
            }
            OnPropertyChanged(nameof(HasAiTraces));
        }

        AfterMetadata = result.AfterInspection;
        DiffResult = result.Diff;
        OutputPath = result.OutputPath;
        ErrorMessage = result.ErrorMessage;
        ProgressPercent = 100;

        if (!result.Success)
        {
            Status = FileProcessingStatus.Error;
            StatusLabel = "Failed";
            return;
        }

        if (result.IsVerifiedClean)
        {
            Status = FileProcessingStatus.VerifiedClean;
            StatusLabel = "Verified Clean";
        }
        else
        {
            Status = FileProcessingStatus.ResidualWarning;
            StatusLabel = "Check Diff";
        }
    }
}
