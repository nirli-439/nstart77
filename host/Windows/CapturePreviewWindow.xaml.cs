using RaycastPersonal.Services;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Clipboard = System.Windows.Clipboard;

namespace RaycastPersonal.Windows;

public partial class CapturePreviewWindow : Window
{
    private readonly string _imagePath;
    private readonly ClipboardMonitorService _clipboard;
    private bool _pinned;

    public CapturePreviewWindow(string imagePath, int width, int height, ClipboardMonitorService clipboard, string? statusBadge = null)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _clipboard = clipboard;

        var wa = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        Left = wa.Left + 24;
        Top = wa.Bottom - Height - 24;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(imagePath);
        bmp.EndInit();
        bmp.Freeze();
        PreviewImg.Source = bmp;

        MetaText.Text = statusBadge ?? $"Copied · {width}×{height}";
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        Topmost = _pinned;
        PinBtn.Opacity = _pinned ? 1.0 : 0.65;
        MetaText.Text = _pinned ? "Pinned on top" : "Unpinned";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewImg.Source is BitmapSource bs)
        {
            _clipboard.SuppressNextUpdate();
            Clipboard.SetImage(bs);
            CopyBtn.Content = "✓ Copied";
            MetaText.Text = "Image copied";
        }
    }

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        OcrBtn.IsEnabled = false;
        OcrBtn.Content = "Reading...";
        try
        {
            var text = await ScreenCaptureService.ExtractOcrTextAsync(_imagePath);
            if (!string.IsNullOrWhiteSpace(text))
            {
                Clipboard.SetText(text);
                OcrBtn.Content = "✓ Copied";
                MetaText.Text = $"OCR copied ({text.Length} chars)";
            }
            else
            {
                OcrBtn.Content = "No Text";
                MetaText.Text = "No text detected";
            }
        }
        catch
        {
            OcrBtn.Content = "OCR Failed";
        }
        finally
        {
            OcrBtn.IsEnabled = true;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(pics);
        var dst = Path.Combine(pics, Path.GetFileName(_imagePath));
        File.Copy(_imagePath, dst, overwrite: true);
        SaveBtn.Content = "✓ Saved";
        MetaText.Text = "Saved to Pictures\\Screenshots";
    }

    private void Mark_Click(object sender, RoutedEventArgs e)
    {
        var editor = new CaptureAnnotatorWindow(_imagePath, _clipboard);
        Close();
        editor.Show();
        editor.Activate();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _imagePath, UseShellExecute = true });
        }
        catch { }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PreviewImg.Source = null;
            if (File.Exists(_imagePath))
                File.Delete(_imagePath);
        }
        catch { }
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
