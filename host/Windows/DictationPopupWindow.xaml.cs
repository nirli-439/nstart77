using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RaycastPersonal.Services;
using Color = System.Windows.Media.Color;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace RaycastPersonal.Windows;

/// <summary>
/// The dictation HUD: a small dark pill at the bottom-center of the monitor that holds the text box being
/// dictated into. It never takes focus (WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, ShowActivated=false, buttons are
/// not focusable), so the target text box keeps the caret while the user talks. Shows a live waveform driven by
/// the mic level (~30 fps), a recording dot, an elapsed timer and the last ~2 lines of the live transcript.
/// </summary>
public partial class DictationPopupWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int MaxTranscriptChars = 120;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private const int BarCount = 31;
    private const double BarWidth = 3;
    private const double BarGap = 3.2;
    private const double MinBar = 3;

    private readonly Rectangle[] _bars = new Rectangle[BarCount];
    private readonly double[] _barHeights = new double[BarCount];
    private readonly double[] _history = new double[BarCount / 2 + 1];
    private readonly DispatcherTimer _frameTimer;
    private readonly Random _rng = new();
    private Func<float>? _levelSource;
    private Func<TimeSpan>? _elapsedSource;
    private double _smoothedLevel;
    private double _phase;
    private bool _transcribing;
    private bool _closingAnim;
    private nint _monitor;

    public event Action? DoneRequested;
    public event Action? CancelRequested;
    public event Action? LanguageRequested;

    public DictationPopupWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        SizeChanged += (_, _) => Reposition();

        var barBrush = new LinearGradientBrush(
            Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0xFF, 0xC7, 0xD2, 0xFE), 90);
        barBrush.Freeze();
        for (var i = 0; i < BarCount; i++)
        {
            var r = new Rectangle
            {
                Width = BarWidth,
                Height = MinBar,
                RadiusX = BarWidth / 2,
                RadiusY = BarWidth / 2,
                Fill = barBrush,
                Opacity = 0.55 + 0.45 * (1 - Math.Abs(i - BarCount / 2) / (double)(BarCount / 2)),
            };
            _bars[i] = r;
            WaveCanvas.Children.Add(r);
        }
        WaveCanvas.SizeChanged += (_, _) => LayoutBars();

        _frameTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _frameTimer.Tick += (_, _) => Frame();
    }

    // ---------- Public API ----------

    /// <summary>Shows the pill (animated) on the monitor of <paramref name="targetHwnd"/> in recording state.</summary>
    public void ShowRecording(nint targetHwnd, Func<float> levelSource, Func<TimeSpan> elapsedSource)
    {
        _levelSource = levelSource;
        _elapsedSource = elapsedSource;
        _transcribing = false;
        _closingAnim = false;
        _smoothedLevel = 0;
        Array.Clear(_history);
        Array.Clear(_barHeights);
        TimerText.Text = "0:00";
        TimerText.Visibility = Visibility.Visible;
        StatusText.Visibility = Visibility.Collapsed;
        WaveCanvas.Opacity = 1;
        TranscriptText.Text = "";
        TranscriptText.Visibility = Visibility.Collapsed;
        RecDot.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4D));
        RecGlow.Fill = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x4D, 0x4D));
        DoneButton.IsEnabled = true;
        CancelButton.IsEnabled = true;
        LanguageButton.IsEnabled = true;

        _monitor = PickMonitor(targetHwnd);
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
        PillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });

        var pulse = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(700))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        RecGlow.BeginAnimation(OpacityProperty, pulse);
        _frameTimer.Start();
    }

    /// <summary>Live transcript (committed + partial). Shows the last ~2 lines; RTL when it contains Hebrew.</summary>
    public void SetTranscript(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0)
        {
            TranscriptText.Visibility = Visibility.Collapsed;
            return;
        }
        if (text.Length > MaxTranscriptChars)
        {
            var cut = text[^MaxTranscriptChars..];
            var sp = cut.IndexOf(' ');
            if (sp > 0 && sp < 24) cut = cut[(sp + 1)..];
            text = "…" + cut;
        }
        var rtl = ContainsHebrew(text);
        TranscriptText.FlowDirection = rtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        TranscriptText.TextAlignment = TextAlignment.Left;
        TranscriptText.Text = text;
        TranscriptText.Visibility = Visibility.Visible;
    }

    /// <summary>Recording stopped: subtle "Transcribing…" state until the final pass is done.</summary>
    public void SetTranscribing()
    {
        _transcribing = true;
        TimerText.Visibility = Visibility.Collapsed;
        StatusText.Text = "Transcribing…";
        StatusText.Visibility = Visibility.Visible;
        WaveCanvas.Opacity = 0.35;
        RecDot.Fill = new SolidColorBrush(Color.FromRgb(0xA5, 0xB4, 0xFC));
        RecGlow.Fill = new SolidColorBrush(Color.FromArgb(0x55, 0xA5, 0xB4, 0xFC));
        DoneButton.IsEnabled = false;
        LanguageButton.IsEnabled = false;
    }

    /// <summary>Shows a short status line (e.g. "No speech detected") then hides.</summary>
    public void FlashMessageAndHide(string message, int ms = 1100)
    {
        _transcribing = true;
        TimerText.Visibility = Visibility.Collapsed;
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
        WaveCanvas.Opacity = 0.2;
        DoneButton.IsEnabled = false;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); HideAnimated(); };
        t.Start();
    }

    public void HideAnimated()
    {
        if (!IsVisible || _closingAnim) return;
        _closingAnim = true;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) =>
        {
            if (!_closingAnim) return; // re-shown meanwhile
            _closingAnim = false;
            _frameTimer.Stop();
            RecGlow.BeginAnimation(OpacityProperty, null);
            Hide();
        };
        PillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 10, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.94, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.94, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        BeginAnimation(OpacityProperty, fade);
    }

    // ---------- Rendering ----------

    private void LayoutBars()
    {
        var w = WaveCanvas.ActualWidth;
        var total = BarCount * BarWidth + (BarCount - 1) * BarGap;
        var x0 = Math.Max(0, (w - total) / 2);
        for (var i = 0; i < BarCount; i++)
            System.Windows.Controls.Canvas.SetLeft(_bars[i], x0 + i * (BarWidth + BarGap));
        ApplyBarHeights();
    }

    private void Frame()
    {
        if (_elapsedSource != null && !_transcribing)
        {
            var e = _elapsedSource();
            TimerText.Text = $"{(int)e.TotalMinutes}:{e.Seconds:00}";
        }

        double target;
        if (_transcribing)
        {
            // Gentle travelling wave while the final pass runs.
            _phase += 0.18;
            for (var d = 0; d < _history.Length; d++)
                _history[d] = 0.18 + 0.12 * Math.Sin(_phase - d * 0.55);
        }
        else
        {
            var raw = _levelSource?.Invoke() ?? 0f;
            // Map RMS to a perceptual 0..1 scale (-55 dBFS .. -10 dBFS).
            var db = 20 * Math.Log10(Math.Max(1e-6, raw));
            target = Math.Clamp((db + 55) / 45.0, 0, 1);
            // Fast attack, slower release.
            _smoothedLevel += (target - _smoothedLevel) * (target > _smoothedLevel ? 0.55 : 0.18);
            // Newest level at the center, older levels travel outward.
            for (var d = _history.Length - 1; d > 0; d--) _history[d] = _history[d - 1];
            _history[0] = _smoothedLevel;
        }

        var half = BarCount / 2;
        var h = Math.Max(10, WaveCanvas.ActualHeight);
        for (var i = 0; i < BarCount; i++)
        {
            var d = Math.Abs(i - half);
            var envelope = 1 - 0.45 * (d / (double)half);
            var jitter = _transcribing ? 1 : 0.82 + 0.36 * _rng.NextDouble();
            var v = Math.Clamp(_history[d] * envelope * jitter, 0, 1);
            var targetH = MinBar + v * (h - MinBar);
            _barHeights[i] += (targetH - _barHeights[i]) * 0.5;
        }
        ApplyBarHeights();
    }

    private void ApplyBarHeights()
    {
        var h = Math.Max(10, WaveCanvas.ActualHeight);
        for (var i = 0; i < BarCount; i++)
        {
            var bh = Math.Clamp(_barHeights[i], MinBar, h);
            _bars[i].Height = bh;
            System.Windows.Controls.Canvas.SetTop(_bars[i], (h - bh) / 2);
        }
    }

    // ---------- Placement ----------

    private static nint PickMonitor(nint targetHwnd)
    {
        nint mon = 0;
        if (targetHwnd != 0 && Win32Native.IsWindow(targetHwnd))
            mon = Win32Native.MonitorFromWindow(targetHwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        if (mon == 0 && Win32Native.GetCursorPos(out var pt))
            mon = Win32Native.MonitorFromPoint(pt, Win32Native.MONITOR_DEFAULTTONEAREST);
        return mon;
    }

    /// <summary>Bottom-center of the target monitor's work area, in physical pixels (mixed-DPI safe).</summary>
    private void Reposition()
    {
        if (!IsVisible || _monitor == 0) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
        if (!Win32Native.GetMonitorInfo(_monitor, ref mi)) return;
        double scale = 1;
        try
        {
            if (GetDpiForMonitor(_monitor, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0;
        }
        catch { }
        var wPx = (int)Math.Round(ActualWidth * scale);
        var hPx = (int)Math.Round(ActualHeight * scale);
        var wa = mi.rcWork;
        var x = wa.Left + (wa.Right - wa.Left - wPx) / 2;
        var y = wa.Bottom - hPx - (int)Math.Round(28 * scale);
        Win32Native.SetWindowPos(hwnd, Win32Native.HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private static bool ContainsHebrew(string s)
    {
        foreach (var c in s)
            if (c >= '֐' && c <= '׿') return true;
        return false;
    }

    /// <summary>Label of the language chip ("HE", "EN", "AUTO", or any other code).</summary>
    public void SetLanguage(string label)
    {
        LanguageText.Text = label;
        LanguageButton.ToolTip = $"Dictation language: {label} (click to switch HE / EN / AUTO)";
    }

    private void LanguageButton_Click(object sender, RoutedEventArgs e) => LanguageRequested?.Invoke();
    private void DoneButton_Click(object sender, RoutedEventArgs e) => DoneRequested?.Invoke();
    private void CancelButton_Click(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();
}
