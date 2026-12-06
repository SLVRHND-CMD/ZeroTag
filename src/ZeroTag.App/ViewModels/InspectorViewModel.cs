using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZeroTag.App.Services;
using ZeroTag.Core.Models;

namespace ZeroTag.App.ViewModels;

/// <summary>
/// Manages the right-hand Metadata & Before/After Diff Inspector panel.
/// </summary>
public sealed partial class InspectorViewModel : ObservableObject
{
    private readonly IExplorerService _explorerService;

    public InspectorViewModel(IExplorerService explorerService)
    {
        _explorerService = explorerService ?? throw new ArgumentNullException(nameof(explorerService));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFile))]
    [NotifyPropertyChangedFor(nameof(HasOutputPath))]
    [NotifyPropertyChangedFor(nameof(HasDiff))]
    [NotifyPropertyChangedFor(nameof(IsVerifiedCleanBanner))]
    [NotifyPropertyChangedFor(nameof(HasResidualWarningBanner))]
    [NotifyPropertyChangedFor(nameof(HasErrorBanner))]
    [NotifyPropertyChangedFor(nameof(VerificationBannerTitle))]
    [NotifyPropertyChangedFor(nameof(VerificationBannerSubtitle))]
    [NotifyPropertyChangedFor(nameof(DetectedCount))]
    [NotifyPropertyChangedFor(nameof(DiffCount))]
    private QueuedFileViewModel? _selectedFile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetectedTab))]
    [NotifyPropertyChangedFor(nameof(IsDiffTab))]
    private string _activeTab = "Detected";

    [ObservableProperty]
    private string _filterText = string.Empty;

    public ObservableCollection<MetadataField> FilteredBeforeFields { get; } = [];

    public ObservableCollection<MetadataDiffEntry> FilteredDiffEntries { get; } = [];

    public ObservableCollection<string> ActionsPerformed { get; } = [];

    public bool HasSelectedFile => SelectedFile is not null;

    public bool HasOutputPath => !string.IsNullOrWhiteSpace(SelectedFile?.OutputPath);

    public bool HasDiff => SelectedFile?.DiffResult is not null;

    public bool IsDetectedTab => string.Equals(ActiveTab, "Detected", StringComparison.Ordinal);

    public bool IsDiffTab => string.Equals(ActiveTab, "BeforeAfterDiff", StringComparison.Ordinal);

    public int DetectedCount => SelectedFile?.BeforeMetadata?.Fields.Count ?? 0;

    public int DiffCount => SelectedFile?.DiffResult?.Entries.Count ?? 0;

    public bool IsVerifiedCleanBanner => SelectedFile?.Status == FileProcessingStatus.VerifiedClean;

    public bool HasResidualWarningBanner => SelectedFile?.Status == FileProcessingStatus.ResidualWarning;

    public bool HasErrorBanner => SelectedFile?.Status == FileProcessingStatus.Error;

    public string VerificationBannerTitle => SelectedFile?.Status switch
    {
        FileProcessingStatus.VerifiedClean => "Verified Clean",
        FileProcessingStatus.ResidualWarning => "Residual Metadata Detected",
        FileProcessingStatus.Error => "Sanitization Failed",
        FileProcessingStatus.Ready => SelectedFile.DetectedTraceCount > 0
            ? $"{SelectedFile.DetectedTraceCount} trace{(SelectedFile.DetectedTraceCount == 1 ? "" : "s")} detected"
            : "No metadata risks detected",
        FileProcessingStatus.Scanning => "Scanning metadata...",
        FileProcessingStatus.Cleaning => "Cleaning file...",
        _ => "Ready to inspect"
    };

    public string VerificationBannerSubtitle
    {
        get
        {
            if (SelectedFile is null)
            {
                return string.Empty;
            }

            if (SelectedFile.DiffResult is { } diff)
            {
                return $"{diff.RemovedCount} removed · {diff.PreservedCount} preserved · {diff.RemainingRiskCount} remaining";
            }

            if (SelectedFile.Status == FileProcessingStatus.Error && !string.IsNullOrWhiteSpace(SelectedFile.ErrorMessage))
            {
                return SelectedFile.ErrorMessage;
            }

            return SelectedFile.BeforeMetadata is { } before
                ? $"{before.Fields.Count} inspected field{(before.Fields.Count == 1 ? "" : "s")}"
                : "Original file remains untouched";
        }
    }

    partial void OnSelectedFileChanging(QueuedFileViewModel? value)
    {
        if (_selectedFile is not null)
        {
            _selectedFile.PropertyChanged -= OnSelectedFilePropertyChanged;
        }
    }

    partial void OnSelectedFileChanged(QueuedFileViewModel? value)
    {
        if (value is not null)
        {
            value.PropertyChanged += OnSelectedFilePropertyChanged;
            ActiveTab = value.DiffResult is not null ? "BeforeAfterDiff" : "Detected";
        }
        else
        {
            ActiveTab = "Detected";
        }

        RefreshLists();
    }

    partial void OnFilterTextChanged(string value) => RefreshLists();

    [RelayCommand]
    private void SelectTab(string tabName)
    {
        if (!string.IsNullOrWhiteSpace(tabName))
        {
            ActiveTab = tabName;
        }
    }

    [RelayCommand]
    private void OpenOutputLocation()
    {
        if (!string.IsNullOrWhiteSpace(SelectedFile?.OutputPath))
        {
            _explorerService.OpenFolderOrSelectFile(SelectedFile.OutputPath);
        }
    }

    public void NotifySelectedFileCompletedCleaning()
    {
        if (SelectedFile?.DiffResult is not null)
        {
            ActiveTab = "BeforeAfterDiff";
        }
        RefreshAllDerivedState();
    }

    private void OnSelectedFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QueuedFileViewModel.BeforeMetadata)
            or nameof(QueuedFileViewModel.DiffResult)
            or nameof(QueuedFileViewModel.Status)
            or nameof(QueuedFileViewModel.OutputPath)
            or nameof(QueuedFileViewModel.ErrorMessage))
        {
            if (e.PropertyName == nameof(QueuedFileViewModel.DiffResult) && SelectedFile?.DiffResult is not null)
            {
                ActiveTab = "BeforeAfterDiff";
            }

            RefreshAllDerivedState();
        }
    }

    private void RefreshAllDerivedState()
    {
        OnPropertyChanged(nameof(HasOutputPath));
        OnPropertyChanged(nameof(HasDiff));
        OnPropertyChanged(nameof(IsVerifiedCleanBanner));
        OnPropertyChanged(nameof(HasResidualWarningBanner));
        OnPropertyChanged(nameof(HasErrorBanner));
        OnPropertyChanged(nameof(VerificationBannerTitle));
        OnPropertyChanged(nameof(VerificationBannerSubtitle));
        OnPropertyChanged(nameof(DetectedCount));
        OnPropertyChanged(nameof(DiffCount));
        RefreshLists();
    }

    private void RefreshLists()
    {
        FilteredBeforeFields.Clear();
        FilteredDiffEntries.Clear();
        ActionsPerformed.Clear();

        if (SelectedFile is null)
        {
            return;
        }

        var query = FilterText.Trim();

        if (SelectedFile.BeforeMetadata is { } before)
        {
            foreach (var field in before.Fields)
            {
                if (MatchesQuery(query, field.Group, field.Key, field.Value))
                {
                    FilteredBeforeFields.Add(field);
                }
            }
        }

        if (SelectedFile.DiffResult is { } diff)
        {
            foreach (var entry in diff.Entries)
            {
                if (MatchesQuery(query, entry.Group, entry.Key, entry.BeforeValue, entry.AfterValue))
                {
                    FilteredDiffEntries.Add(entry);
                }
            }

            foreach (var action in diff.ActionsPerformed)
            {
                ActionsPerformed.Add(action);
            }
        }
    }

    private static bool MatchesQuery(string query, params string?[] candidates)
    {
        if (string.IsNullOrEmpty(query))
        {
            return true;
        }

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate) &&
                candidate.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
