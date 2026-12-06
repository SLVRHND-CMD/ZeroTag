using System.Windows;
using ZeroTag.App.ViewModels;

namespace ZeroTag.App.Views;

/// <summary>
/// Interaction logic for MainWindow.xaml handling native WPF DragEnter, DragOver, DragLeave, and Drop events.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnWindowLoaded;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
        {
            await ViewModel.InitializeAsync();
        }
    }

    private void Window_PreviewDragEnter(object sender, DragEventArgs e)
    {
        if (TryAcceptFileDrop(e))
        {
            if (ViewModel is not null)
            {
                ViewModel.IsDragOver = true;
            }
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        TryAcceptFileDrop(e);
    }

    private void Window_PreviewDragLeave(object sender, DragEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.IsDragOver = false;
        }
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.IsDragOver = false;
        }

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths &&
            droppedPaths.Length > 0 &&
            ViewModel is not null)
        {
            e.Handled = true;
            await ViewModel.AddPathsAsync(droppedPaths);
        }
    }

    private static bool TryAcceptFileDrop(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            return true;
        }

        e.Effects = DragDropEffects.None;
        return false;
    }
}
