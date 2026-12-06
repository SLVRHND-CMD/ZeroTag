namespace ZeroTag.App.Services;

/// <summary>
/// Abstracts Windows file and folder picker dialogs for testability and clean MVVM separation.
/// </summary>
public interface IFileDialogService
{
    IReadOnlyList<string> PickFiles();

    IReadOnlyList<string> PickFolders();

    string? PickOutputFolder(string? initialDirectory = null);
}
