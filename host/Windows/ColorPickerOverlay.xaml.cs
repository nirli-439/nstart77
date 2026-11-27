using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace RaycastPersonal.Windows;

public partial class ColorPickerOverlay : Window
{
    private readonly Bitmap _screenBmp;
    private readonly int _vLeft;
    private readonly int _vTop;
    private readonly int _vWidth;
    private readonly int _vHeight;
    private bool _finished;

    public event Action<byte, byte, byte>? ColorPicked;
    public event Action? Cancelled;

    public ColorPickerOverlay()
    {
        InitializeComponent();

        var bounds = SystemInformation.VirtualScreen;
        _vLeft = bounds.Left;
        _vTop = bounds.Top;
        _vWidth = bounds.Width;
        _vHeight = bounds.Height;

        _screenBmp = new Bitmap(_vWidth, _vHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(_screenBmp))
        {
            g.CopyFromScreen(_vLeft, _vTop, 0, 0, new System.Drawing.Size(_vWidth, _vHeight), CopyPixelOperation.SourceCopy);
        }

        Left = _vLeft;
        Top = _vTop;
        Width = _vWidth;
        Height = _vHeight;

        var hBmp = _screenBmp.GetHbitmap();
        try
        {
            ScreenImage.Source = Imaging.CreateBitmapSourceFromHBitmap(
                hBmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DeleteObject(hBmp);
        }

        MouseMove += OnMouseMove;
        MouseLeftButtonDown += OnLeftClick;
        MouseRightButtonDown += (_, _) => Cancel();
        KeyDown += OnKeyDown;
        Deactivated += (_, _) => Cancel();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Cancel();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        int px = Math.Clamp((int)Math.Round(pos.X), 0, _vWidth - 1);
        int py = Math.Clamp((int)Math.Round(pos.Y), 0, _vHeight - 1);

        var c = _screenBmp.GetPixel(px, py);
        HexLabel.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        SwatchBox.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));

        // Crop 11x11 region around cursor for zoomed loupe
        int half = 5;
        var crop = new Bitmap(11, 11, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.Clear(System.Drawing.Color.Black);
            int sx = Math.Max(0, px - half);
            int sy = Math.Max(0, py - half);
            int sw = Math.Min(11, _vWidth - sx);
            int sh = Math.Min(11, _vHeight - sy);
            g.DrawImage(_screenBmp, new Rectangle(sx - (px - half), sy - (py - half), sw, sh), new Rectangle(sx, sy, sw, sh), GraphicsUnit.Pixel);
        }
        var hCrop = crop.GetHbitmap();
        try
        {
            ZoomImage.Source = Imaging.CreateBitmapSourceFromHBitmap(
                hCrop, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DeleteObject(hCrop);
            crop.Dispose();
        }

        double lx = pos.X + 20;
        double ly = pos.Y + 20;
        if (lx + 130 > Width) lx = pos.X - 144;
        if (ly + 160 > Height) ly = pos.Y - 170;
        Canvas.SetLeft(LoupeBorder, lx);
        Canvas.SetTop(LoupeBorder, ly);
    }

    private void OnLeftClick(object sender, MouseButtonEventArgs e)
    {
        if (_finished) return;
        _finished = true;
        var pos = e.GetPosition(this);
        int px = Math.Clamp((int)Math.Round(pos.X), 0, _vWidth - 1);
        int py = Math.Clamp((int)Math.Round(pos.Y), 0, _vHeight - 1);
        var c = _screenBmp.GetPixel(px, py);
        Close();
        ColorPicked?.Invoke(c.R, c.G, c.B);
    }

    private void Cancel()
    {
        if (_finished) return;
        _finished = true;
        Close();
        Cancelled?.Invoke();
    }

    protected override void OnClosed(EventArgs e)
    {
        _screenBmp.Dispose();
        base.OnClosed(e);
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);
}
