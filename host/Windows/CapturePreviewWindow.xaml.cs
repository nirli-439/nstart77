using RaycastPersonal.Services;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Clipboard = System.Windows.Clipboard;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace RaycastPersonal.Windows;

/// <summary>
/// Compact screenshot HUD shown next to the taskbar clock. Auto-closes after
/// <see cref="AutoCloseSeconds"/> (paused while hovered or pinned); click the
/// thumbnail to open the annotator. Keys: Esc, Ctrl+C, Ctrl+S, E/Enter, T, O, P, Del.
/// </summary>
public partial class CapturePreviewWindow : Window
{
    private const double AutoCloseSeconds = 10;
    private const double ScreenMargin = 12;

    // Only one HUD at a time: a new capture replaces the previous preview.
    private static CapturePreviewWindow? _current;

    /// <summary>Settings reader, set by ScreenCaptureService (captureEffects / captureSound).</summary>
    public static Func<string, string?>? ReadSetting { get; set; }

    private readonly string _imagePath;
    private readonly ClipboardMonitorService _clipboard;
    private readonly DispatcherTimer _tick;
    private readonly Stopwatch _elapsed = new();
    private bool _pinned;
    private bool _hovered;
    private bool _closing;
    private Point? _pressPoint;
    private readonly System.Drawing.Rectangle? _sourceRect;
    private bool _ocrBusy;

    public CapturePreviewWindow(string imagePath, int width, int height, ClipboardMonitorService clipboard, string? statusBadge = null, System.Drawing.Rectangle? sourceRect = null)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _sourceRect = sourceRect;
        _clipboard = clipboard;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(imagePath);
        bmp.EndInit();
        bmp.Freeze();
        PreviewImg.Source = bmp;

        MetaText.Text = statusBadge ?? $"Copied · {width}×{height}";

        _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _tick.Tick += (_, _) => UpdateCountdown();

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _tick.Stop();
            if (_current == this) _current = null;
        };

        if (_current is { } previous) previous.Close();
        _current = this;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        PositionNearClock();
        UpdateCountdown();
        var effects = (ReadSetting?.Invoke("captureEffects") ?? "true") != "false";
        var sound = (ReadSetting?.Invoke("captureSound") ?? "true") != "false";
        if (sound) CaptureEffects.PlayShutter();

        if (effects && _sourceRect is { } src && PreviewImg.Source is BitmapSource bmp)
        {
            // Flash the captured area, then shrink the image from there into the thumbnail.
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var from = new Rect(src.X / dpi.DpiScaleX, src.Y / dpi.DpiScaleY, src.Width / dpi.DpiScaleX, src.Height / dpi.DpiScaleY);
            var to = ThumbImageRect(bmp);
            CaptureEffects.Flash(from);
            CaptureEffects.FlyTo(bmp, from, to, Reveal);
        }
        else
        {
            Reveal();
        }
    }

    /// <summary>Fades the HUD in and starts the countdown.</summary>
    private void Reveal()
    {
        if (_closing) return;
        _elapsed.Start();
        _tick.Start();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        Activate();
        Focus();
    }

    /// <summary>Where the image is drawn inside the thumbnail (uniform fit), in screen DIPs.</summary>
    private Rect ThumbImageRect(BitmapSource bmp)
    {
        var tw = Thumb.ActualWidth;
        var th = Thumb.ActualHeight;
        var topLeft = Thumb.TranslatePoint(new Point(0, 0), this);
        var originX = Left + topLeft.X;
        var originY = Top + topLeft.Y;
        var s = Math.Min(tw / Math.Max(1, bmp.Width), th / Math.Max(1, bmp.Height));
        var w = bmp.Width * s;
        var h = bmp.Height * s;
        return new Rect(originX + (tw - w) / 2, originY + (th - h) / 2, w, h);
    }

    /// <summary>
    /// Puts the HUD in the bottom-right corner of the primary screen's working area,
    /// just above (or beside) the taskbar clock. Converts screen pixels to WPF DIPs.
    /// </summary>
    private void PositionNearClock()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var dpi = VisualTreeHelper.GetDpi(this);
        var right = wa.Right / dpi.DpiScaleX;
        var bottom = wa.Bottom / dpi.DpiScaleY;
        Left = right - ActualWidth - ScreenMargin;
        Top = bottom - ActualHeight - ScreenMargin;
    }

    // ── Countdown ───────────────────────────────────────────────────────

    private void UpdateCountdown()
    {
        var remaining = Math.Max(0, AutoCloseSeconds - _elapsed.Elapsed.TotalSeconds);
        RingText.Text = Math.Ceiling(remaining).ToString("0");
        RingArc.Data = BuildArc(remaining / AutoCloseSeconds, 24, 1.5 + 1.25);
        if (remaining <= 0) FadeOutAndClose();
    }

    /// <summary>Clockwise arc from 12 o'clock covering <paramref name="fraction"/> of a circle.</summary>
    private static Geometry BuildArc(double fraction, double size, double inset)
    {
        fraction = Math.Clamp(fraction, 0, 0.9999);
        if (fraction <= 0) return Geometry.Empty;
        var r = size / 2 - inset;
        var c = size / 2;
        var angle = fraction * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new System.Windows.Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry(new[] { fig });
        geo.Freeze();
        return geo;
    }

    private void RefreshTimerState()
    {
        var paused = _pinned || _hovered;
        if (paused) _elapsed.Stop(); else _elapsed.Start();
        TimerRing.Visibility = _pinned ? Visibility.Collapsed : Visibility.Visible;
        RingArc.Stroke = _hovered ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xAA)) : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x60, 0xA5, 0xFA));
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = true;
        RefreshTimerState();
        EditHint.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _hovered = false;
        RefreshTimerState();
        EditHint.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
    }

    private void FadeOutAndClose()
    {
        if (_closing) return;
        _closing = true;
        _tick.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    // ── Keyboard ────────────────────────────────────────────────────────

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var none = Keyboard.Modifiers == ModifierKeys.None;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.C when ctrl: Copy_Click(this, e); break;
            case Key.S when ctrl: Save_Click(this, e); break;
            case Key.Enter or Key.E when none: Mark_Click(this, e); break;
            case Key.T when none: Ocr_Click(this, e); break;
            case Key.O when none: Open_Click(this, e); break;
            case Key.P when none: Pin_Click(this, e); break;
            case Key.Delete: Delete_Click(this, e); break;
            default: return;
        }
        e.Handled = true;
    }

    // ── Mouse: drag anywhere, click thumbnail to edit ───────────────────

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && !e.Handled) DragMove();
    }

    private void Thumb_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = e.GetPosition(this);
        Thumb.CaptureMouse();
        e.Handled = true;
    }

    private void Thumb_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressPoint is not { } p || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - p;
        if (Math.Abs(d.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(d.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _pressPoint = null;
            Thumb.ReleaseMouseCapture();
            DragMove();
        }
    }

    private void Thumb_MouseUp(object sender, MouseButtonEventArgs e)
    {
        var wasClick = _pressPoint is not null;
        _pressPoint = null;
        Thumb.ReleaseMouseCapture();
        if (wasClick) Mark_Click(this, e);
    }

    // ── Actions ─────────────────────────────────────────────────────────

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        MetaText.Text = _pinned ? "Pinned · won't auto-close" : "Unpinned";
        RefreshTimerState();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewImg.Source is BitmapSource bs)
        {
            _clipboard.SuppressNextUpdate();
            Clipboard.SetImage(bs);
            CopyLabel.Text = "✓ Copied";
            MetaText.Text = "Image copied";
        }
    }

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrBusy) return;
        _ocrBusy = true;
        MetaText.Text = "Reading text...";
        try
        {
            var text = await ScreenCaptureService.ExtractOcrTextAsync(_imagePath);
            if (!string.IsNullOrWhiteSpace(text))
            {
                Clipboard.SetText(text);
                MetaText.Text = $"Text copied ({text.Length} chars)";
            }
            else
            {
                MetaText.Text = "No text detected";
            }
        }
        catch
        {
            MetaText.Text = "OCR failed";
        }
        finally
        {
            _ocrBusy = false;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(pics);
        var dst = Path.Combine(pics, Path.GetFileName(_imagePath));
        File.Copy(_imagePath, dst, overwrite: true);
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
