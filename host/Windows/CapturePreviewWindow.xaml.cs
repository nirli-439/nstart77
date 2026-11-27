using RaycastPersonal.Services;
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

    public CapturePreviewWindow(string imagePath, int width, int height, ClipboardMonitorService clipboard)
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
        PreviewImg.Source = bmp;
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
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewImg.Source is BitmapSource bs)
        {
            _clipboard.SuppressNextUpdate();
            Clipboard.SetImage(bs);
            CopyBtn.Content = "Copied!";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(pics);
        var dst = Path.Combine(pics, Path.GetFileName(_imagePath));
        File.Copy(_imagePath, dst, overwrite: true);
        SaveBtn.Content = "Saved!";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
