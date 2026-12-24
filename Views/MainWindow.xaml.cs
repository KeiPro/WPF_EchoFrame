using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EchoFrame.Models;
using EchoFrame.Services;
using EchoFrame.ViewModels;
using Microsoft.Win32;

namespace EchoFrame.Views;

public partial class MainWindow : Window
{
    internal ViewerViewModel Viewer { get; private set; } = null!;

    public MainWindow() : this(BookmarkStore.DefaultPath) { }

    internal MainWindow(string bookmarkPath)
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Viewer = new ViewerViewModel(bookmarkPath);
            DataContext = Viewer;
        };
        Closed += (_, _) => Viewer?.Dispose();
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        if (!Viewer.HasFrame)
            return;
        // Snapshot before opening the modal dialog. Playback can continue while it is open.
        BitmapSource snapshot = Viewer.AdjustedImage.Clone();
        snapshot.Freeze();
        SaveSnapshot(snapshot, "보정 영상 저장", "EchoFrame-adjusted.png");
    }

    private void ExportComparisonClick(object sender, RoutedEventArgs e)
    {
        if (Viewer.DisplayedRequest is not RenderRequest displayed)
            return;
        var snapshot = CreateComparison(displayed);
        SaveSnapshot(snapshot, "비교 영상 저장", $"EchoFrame-{displayed.Sample}-{displayed.Frame + 1:000}.png");
    }

    internal BitmapSource CreateComparison(RenderRequest displayed) =>
        ComparisonImage.Create(Viewer.OriginalImage, Viewer.AdjustedImage, displayed);

    private void SaveSnapshot(BitmapSource snapshot, string title, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = "PNG 이미지 (*.png)|*.png",
            FileName = fileName
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            SavePng(snapshot, dialog.FileName);
            ExportStatus.Text = "PNG 저장 완료";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ExportStatus.Text = "PNG 저장 실패 · 경로를 확인하세요";
        }
    }

    internal void Capture(string path)
    {
        Surface.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(Surface.ActualWidth),
            (int)Math.Ceiling(Surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Surface);
        SavePng(bitmap, path);
    }

    internal static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
