using System.IO;
using Microsoft.Win32;
using ZeroTag.Core.Routing;

namespace ZeroTag.App.Services;

/// <summary>
/// Native WPF OpenFileDialog and OpenFolderDialog implementation.
/// </summary>
public sealed class WpfFileDialogService : IFileDialogService
{
    public IReadOnlyList<string> PickFiles()
    {
        var allExts = string.Join(";", FileTypeRouter.AllSupportedExtensions.Select(static e => $"*{e}"));
        var dialog = new OpenFileDialog
        {
            Title = "Select files to clean with ZeroTag",
            Multiselect = true,
            Filter = $"All Supported Files|{allExts}|Images|*.jpg;*.jpeg;*.png;*.webp;*.avif;*.tif;*.tiff;*.gif;*.bmp;*.heic;*.heif|PDF & Office|*.pdf;*.docx;*.xlsx;*.pptx|Audio & Video|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.m4v;*.mp3;*.wav;*.flac;*.m4a;*.ogg;*.aac;*.opus|Text & Markup|*.txt;*.md;*.csv;*.json;*.html;*.xml;*.rtf|All Files|*.*"
        };

        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public IReadOnlyList<string> PickFolders()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select folders to scan recursively",
            Multiselect = true
        };

        return dialog.ShowDialog() == true ? dialog.FolderNames : [];
    }

    public string? PickOutputFolder(string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose output folder for cleaned files",
            Multiselect = false
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
