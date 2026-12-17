using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using RaycastPersonal.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace RaycastPersonal.Windows;

public partial class RegionCaptureOverlay : Window
{
    private Point _start;
    private bool _dragging;
    private bool _done;
    private bool _ocrMode;

    public event Action<int, int, int, int, bool>? RegionSelected;
    public event Action? FullScreenRequested;
    public event Action? ActiveWindowRequested;
    public event Action? Cancelled;

    public RegionCaptureOverlay(BitmapSource frozenDesktop, System.Drawing.Rectangle bounds, bool startInOcrMode = false)
    {
        InitializeComponent();
        _ocrMode = startInOcrMode;
        UpdateModeVisuals();

        Background = new ImageBrush(frozenDesktop) { Stretch = Stretch.Fill };
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        // Bounds are physical pixels, while WPF Left/Top are DIPs. Position the
        // actual HWND so negative monitor origins and display scaling stay exact.
        SourceInitialized += (_, _) => Win32Native.SetWindowPos(
            new WindowInteropHelper(this).Handle, Win32Native.HWND_TOPMOST,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, Win32Native.SWP_NOACTIVATE);

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, _) => Cancel();
        KeyDown += OnKey;
        Closed += (_, _) =>
        {
            if (!_done)
            {
                _done = true;
                Cancelled?.Invoke();
            }
        };
    }

    private void UpdateModeVisuals()
    {
        if (_ocrMode)
        {
            ModeLabel.Text = "📝 OCR Text Capture";
            ModeLabel.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129));
            SelectionBox.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129));
        }
        else
        {
            ModeLabel.Text = "✂ Area Capture";
            ModeLabel.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 99, 99));
            SelectionBox.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 99, 99));
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
        }
        else if (e.Key == Key.O && !_dragging)
        {
            _ocrMode = !_ocrMode;
            UpdateModeVisuals();
        }
        else if (e.Key == Key.F && !_dragging && !_done)
        {
            _done = true;
            Close();
            FullScreenRequested?.Invoke();
        }
        else if (e.Key == Key.W && !_dragging && !_done)
        {
            _done = true;
            Close();
            ActiveWindowRequested?.Invoke();
        }
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(this);
        _dragging = true;
        CaptureMouse();
        SelectionBox.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        HintPill.Visibility = Visibility.Collapsed;
        UpdateBox(_start);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateBox(e.GetPosition(this));
    }

    private void UpdateBox(Point cur)
    {
        double x = Math.Min(_start.X, cur.X);
        double y = Math.Min(_start.Y, cur.Y);
        double w = Math.Abs(cur.X - _start.X);
        double h = Math.Abs(cur.Y - _start.Y);
        Canvas.SetLeft(SelectionBox, x);
        Canvas.SetTop(SelectionBox, y);
        SelectionBox.Width = w;
        SelectionBox.Height = h;

        SizeText.Text = _ocrMode ? $"OCR · {(int)w} × {(int)h}" : $"{(int)w} × {(int)h}";
        Canvas.SetLeft(SizeBadge, x);
        Canvas.SetTop(SizeBadge, Math.Max(8, y - 28));
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging || _done) return;
        _dragging = false;
        _done = true;

        var cur = e.GetPosition(this);
        var startPixel = PointToScreen(_start);
        var endPixel = PointToScreen(cur);
        int x = (int)Math.Round(Math.Min(startPixel.X, endPixel.X));
        int y = (int)Math.Round(Math.Min(startPixel.Y, endPixel.Y));
        int w = (int)Math.Round(Math.Abs(endPixel.X - startPixel.X));
        int h = (int)Math.Round(Math.Abs(endPixel.Y - startPixel.Y));
        ReleaseMouseCapture();

        Close();
        if (w >= 6 && h >= 6)
            RegionSelected?.Invoke(x, y, w, h, _ocrMode);
        else
            Cancelled?.Invoke();
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
        Cancelled?.Invoke();
    }
}
