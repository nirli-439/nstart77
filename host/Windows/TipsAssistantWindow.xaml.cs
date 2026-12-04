using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace RaycastPersonal.Windows;

/// <summary>
/// "Nova", the nstart77 tips mascot: a small borderless, topmost, non-activating window that sits
/// above the taskbar at the bottom-right of the primary work area with a speech bubble tip.
/// </summary>
public partial class TipsAssistantWindow : Window
{
    private static readonly TimeSpan AutoHideAfter = TimeSpan.FromSeconds(15);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _blinkTimer;
    private readonly Random _rng = new();
    private bool _hovered;
    private bool _hiding;

    public event Action? TryItRequested;
    public event Action? NextRequested;
    public event Action? DismissRequested;
    public event Action? MascotClicked;
    public event Action<System.Windows.Point>? MascotRightClicked;

    /// <summary>When true, Nova stays on screen and only the speech bubble comes and goes.</summary>
    public bool Persistent { get; set; }

    /// <summary>True while a tip is on screen (not counting the fade-out).</summary>
    public bool IsShowingTip { get; private set; }

    public TipsAssistantWindow()
    {
        InitializeComponent();

        _autoHideTimer = new DispatcherTimer { Interval = AutoHideAfter };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            if (!_hovered) HideTip();
        };

        _blinkTimer = new DispatcherTimer();
        _blinkTimer.Tick += (_, _) => Blink();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        SizeChanged += (_, _) => PositionBottomRight();
        DpiChanged += (_, _) => PositionBottomRight();
    }

    /// <summary>Shows Nova idling (no speech bubble).</summary>
    public void ShowIdle()
    {
        if (IsShowingTip) return;
        BubbleHost.Visibility = Visibility.Collapsed;
        _hiding = false;
        if (!IsVisible) Show();
        UpdateLayout();
        PositionBottomRight();
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(260)));
        StartIdleAnimations();
    }

    public void ShowTip(string title, string text) => ShowBubble(title, text, "Try it", true);

    /// <summary>Shows a speech bubble with a custom primary button (e.g. "Open") and optional "Next tip".</summary>
    public void ShowBubble(string title, string text, string primaryLabel, bool showNext)
    {
        TitleText.Text = title;
        BodyText.Text = text;
        TryBtn.Content = primaryLabel;
        NextBtn.Visibility = showNext ? Visibility.Visible : Visibility.Collapsed;
        BubbleHost.Visibility = Visibility.Visible;

        var wasShowing = IsShowingTip && !_hiding;
        _hiding = false;
        IsShowingTip = true;

        if (!IsVisible) Show();
        UpdateLayout();
        PositionBottomRight();

        if (!wasShowing)
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            StartIdleAnimations();
        }
        Wave();
        RestartAutoHide();
    }

    /// <summary>Fades out, then hides the window.</summary>
    public void HideTip()
    {
        if (!IsVisible || _hiding) return;
        if (Persistent)
        {
            IsShowingTip = false;
            _autoHideTimer.Stop();
            BubbleHost.Visibility = Visibility.Collapsed;
            UpdateLayout();
            PositionBottomRight();
            return;
        }
        _hiding = true;
        IsShowingTip = false;
        _autoHideTimer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) =>
        {
            if (!_hiding) return; // a new tip arrived during the fade
            _hiding = false;
            StopIdleAnimations();
            Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Hides without animation (used when the assistant is turned off).</summary>
    public void HideImmediately()
    {
        _hiding = false;
        IsShowingTip = false;
        _autoHideTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        StopIdleAnimations();
        if (IsVisible) Hide();
    }

    private void RestartAutoHide()
    {
        _autoHideTimer.Stop();
        if (!_hovered) _autoHideTimer.Start();
    }

    private void PositionBottomRight()
    {
        if (!IsLoaded && !IsVisible) return;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 180;
        Left = wa.Right / scaleX - w - 10;
        Top = wa.Bottom / scaleY - h - 4;
    }

    // ---------- Mascot animation ----------

    private void StartIdleAnimations()
    {
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        BobTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -6, TimeSpan.FromSeconds(1.6))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        });
        var shadow = new DoubleAnimation(1, 0.8, TimeSpan.FromSeconds(1.6))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, shadow);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, shadow);

        var twinkle = new DoubleAnimation(1, 1.25, TimeSpan.FromSeconds(0.9))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        };
        StarScale.BeginAnimation(ScaleTransform.ScaleXProperty, twinkle);
        StarScale.BeginAnimation(ScaleTransform.ScaleYProperty, twinkle);

        ScheduleBlink();
    }

    private void StopIdleAnimations()
    {
        _blinkTimer.Stop();
        BobTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        StarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        StarScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        WaveRotate.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private void ScheduleBlink()
    {
        _blinkTimer.Stop();
        _blinkTimer.Interval = TimeSpan.FromMilliseconds(_rng.Next(2200, 5200));
        _blinkTimer.Start();
    }

    private void Blink()
    {
        var blink = new DoubleAnimationUsingKeyFrames();
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
        // Occasionally a double blink.
        if (_rng.Next(4) == 0)
        {
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340))));
        }
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
        ScheduleBlink();
    }

    private void Wave()
    {
        var wave = new DoubleAnimationUsingKeyFrames();
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        wave.KeyFrames.Add(new EasingDoubleKeyFrame(-25, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        for (int i = 0; i < 3; i++)
        {
            wave.KeyFrames.Add(new EasingDoubleKeyFrame(-70, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180 + i * 360)), ease));
            wave.KeyFrames.Add(new EasingDoubleKeyFrame(-35, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360 + i * 360)), ease));
        }
        wave.KeyFrames.Add(new EasingDoubleKeyFrame(-25, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1260)), ease));
        WaveRotate.BeginAnimation(RotateTransform.AngleProperty, wave);
    }

    // ---------- Input ----------

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = true;
        _autoHideTimer.Stop();
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        _hovered = false;
        if (IsShowingTip) RestartAutoHide();
    }

    private void Mascot_Click(object sender, MouseButtonEventArgs e)
    {
        Wave();
        MascotClicked?.Invoke();
    }

    private void Mascot_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        MascotRightClicked?.Invoke(PointToScreen(e.GetPosition(this)));
    }

    private void TryIt_Click(object sender, RoutedEventArgs e) => TryItRequested?.Invoke();

    private void Next_Click(object sender, RoutedEventArgs e) => NextRequested?.Invoke();

    private void Dismiss_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke();
}
