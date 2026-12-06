namespace ZeroTag.App.Services;

/// <summary>
/// Opens local directories or highlights cleaned output files in Windows Explorer.
/// </summary>
public interface IExplorerService
{
    void OpenFolderOrSelectFile(string path);
}
