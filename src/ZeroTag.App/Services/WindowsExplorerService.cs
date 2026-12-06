using System.Diagnostics;
using System.IO;

namespace ZeroTag.App.Services;

/// <summary>
/// Safely launches Windows Explorer using UseShellExecute = false and ArgumentList.
/// </summary>
public sealed class WindowsExplorerService : IExplorerService
{
    public void OpenFolderOrSelectFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var fullPath = Path.GetFullPath(path);
        var startInfo = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = false
        };

        if (File.Exists(fullPath))
        {
            startInfo.ArgumentList.Add("/select,");
            startInfo.ArgumentList.Add(fullPath);
        }
        else if (Directory.Exists(fullPath))
        {
            startInfo.ArgumentList.Add(fullPath);
        }
        else
        {
            var parent = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            {
                return;
            }
            startInfo.ArgumentList.Add(parent);
        }

        try
        {
            Process.Start(startInfo);
        }
        catch (Exception)
        {
            // Do not crash UI if Explorer fails to launch.
        }
    }
}
