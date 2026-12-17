using RaycastPersonal.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace RaycastPersonal.Windows;

/// <summary>
/// Lightweight branded splash shown while WebView2 initialises (launcher + settings windows).
/// Only WPF render-thread animations (opacity/scale/translate) — no images, no timers —
/// and every loop is stopped once the overlay is hidden, so it costs nothing afterwards.
/// It never gates startup: callers hide it as soon as the web UI has painted.
/// </summary>
public partial class SplashOverlay : UserControl
{
    private SplashAppearance _look = SplashThemeResolver.Default;
    private bool _introPlayed;
    private bool _loopsRunning;
    private bool _hiding;
    private int? _progress;
    public int? ProgressPercentage => _progress;

    public void BeginProgress(string status, int initialPercent = 0)
    {
        _progress = 0;
        ShowSplash(status);
        SetProgress(initialPercent, status);
    }

    public void SetProgress(int percent, string status)
    {
        if (percent < (_progress ?? 0)) return;
        _progress = Math.Clamp(Math.Max(_progress ?? 0, percent), 0, 100);
        Status = status;
        // Settings loading is always visible, even when decorative splashes are off.
        SplashContent.Visibility = Visibility.Visible;
        TitleText.Visibility = Visibility.Visible;
        StatusText.Visibility = Visibility.Visible;
        Track.Visibility = Visibility.Collapsed;
        ProgressContent.Visibility = Visibility.Visible;
        DeterminateProgress.Value = _progress.Value;
        ProgressText.Text = $"{_progress.Value}%";
    }

    public SplashOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (Visibility == Visibility.Visible) StartAnimations(playIntro: !_introPlayed);
        };
    }

    /// <summary>Show the 1px outline (launcher window has no system frame).</summary>
    public bool ShowFrame
    {
        get => OuterFrame.BorderThickness.Left > 0;
        set => OuterFrame.BorderThickness = new Thickness(value ? 1 : 0);
    }

    public string Status
    {
        get => StatusText.Text;
        set
        {
            if (StatusText.Text == value) return;
            StatusText.Text = value;
            if (_loopsRunning && !_look.Minimal)
                StatusText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, Ms(160)));
        }
    }

    /// <summary>Overrides the title line (e.g. "nstart77 Settings").</summary>
    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public SplashAppearance Look => _look;

    public void ApplyAppearance(SplashAppearance look)
    {
        _look = look;
        var bg = look.Background;
        var fg = look.Foreground;
        var accent = look.Accent;

        Background = Freeze(new SolidColorBrush(bg));
        OuterFrame.BorderBrush = Freeze(new SolidColorBrush(WithAlpha(fg, look.IsLight ? (byte)0x22 : (byte)0x1A)));
        Badge.Background = Freeze(new SolidColorBrush(accent));
        GlowStop.Color = accent;
        TitleText.Foreground = Freeze(new SolidColorBrush(fg));
        StatusText.Foreground = Freeze(new SolidColorBrush(WithAlpha(fg, 0x8C)));
        Track.Background = Freeze(new SolidColorBrush(WithAlpha(fg, 0x1A)));
        DeterminateProgress.Foreground = Freeze(new SolidColorBrush(accent));
        ProgressText.Foreground = Freeze(new SolidColorBrush(fg));
        ProgressHint.Foreground = Freeze(new SolidColorBrush(WithAlpha(fg, 0x8C)));
        BarStop0.Color = WithAlpha(accent, 0);
        BarStop1.Color = accent;
        BarStop2.Color = WithAlpha(accent, 0);
        if (Glow.Fill is RadialGradientBrush rg && rg.GradientStops.Count > 1)
            rg.GradientStops[1].Color = WithAlpha(accent, 0);

        // Style: Off -> plain themed background; Minimal -> small mark + bar; Animated -> everything.
        SplashContent.Visibility = look.Enabled ? Visibility.Visible : Visibility.Collapsed;
        bool full = !look.Minimal;
        TitleText.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        Glow.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        Mark.Width = Mark.Height = full ? 56 : 40;
        Badge.CornerRadius = new CornerRadius(full ? 15 : 11);
        BadgeGlyph.FontSize = full ? 25 : 18;
        Track.Width = full ? 168 : 120;
        Bar.Width = Track.Width * 0.4;
        if (_progress.HasValue) SetProgress(_progress.Value, Status);
        if (_loopsRunning) { StopAnimations(); StartAnimations(playIntro: false); }
    }

    /// <summary>Make the splash visible (again) with a status line, e.g. on retry/crash recovery.</summary>
    public void ShowSplash(string status)
    {
        _hiding = false;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        Status = status;
        Visibility = Visibility.Visible;
        if (IsLoaded && !_loopsRunning) StartAnimations(playIntro: !_introPlayed);
    }

    /// <summary>Fade out quickly, then collapse and stop every animation.</summary>
    public void FadeOut()
    {
        if (Visibility != Visibility.Visible || _hiding) return;
        _hiding = true;
        var anim = new DoubleAnimation(Opacity, 0, Ms(_look.Enabled ? 180 : 90)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        anim.Completed += (_, _) =>
        {
            if (!_hiding) return;
            Visibility = Visibility.Collapsed;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            StopAnimations();
            _hiding = false;
        };
        BeginAnimation(OpacityProperty, anim);
    }

    private void StartAnimations(bool playIntro)
    {
        if (!_look.Enabled || _loopsRunning) return;
        _loopsRunning = true;
        bool reduceMotion = !SystemParameters.ClientAreaAnimation;

        if (playIntro && !reduceMotion)
        {
            _introPlayed = true;
            var ease = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
            BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1, Ms(420)) { EasingFunction = ease });
            BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1, Ms(420)) { EasingFunction = ease });
            Badge.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(260)));
            var textIn = new DoubleAnimation(0, 1, Ms(320)) { BeginTime = Ms(120) };
            TitleText.BeginAnimation(OpacityProperty, textIn);
            StatusText.BeginAnimation(OpacityProperty, textIn);
            Track.BeginAnimation(OpacityProperty, textIn);
        }
        _introPlayed = true;

        if (reduceMotion)
        {
            Glow.Opacity = 0.3;
            BarShift.X = Track.Width * 0.3;
            return;
        }

        // Glow: fade in, then a slow breathing pulse.
        if (!_look.Minimal)
        {
            var pulse = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            pulse.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.32, KeyTime.FromTimeSpan(Ms(500))));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.45, KeyTime.FromTimeSpan(Ms(1700)), new SineEase()));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.22, KeyTime.FromTimeSpan(Ms(2900)), new SineEase()));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0.32, KeyTime.FromTimeSpan(Ms(3500)), new SineEase()));
            Glow.BeginAnimation(OpacityProperty, pulse);
            var breathe = new DoubleAnimation(0.94, 1.04, Ms(1200))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            GlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
            GlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);
        }

        // Indeterminate shimmer sweeping across the track.
        var sweep = new DoubleAnimation(-Bar.Width, Track.Width, Ms(1250))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        BarShift.BeginAnimation(TranslateTransform.XProperty, sweep);
    }

    private void StopAnimations()
    {
        _loopsRunning = false;
        Glow.BeginAnimation(OpacityProperty, null);
        GlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        GlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        BarShift.BeginAnimation(TranslateTransform.XProperty, null);
        BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Badge.BeginAnimation(OpacityProperty, null);
        TitleText.BeginAnimation(OpacityProperty, null);
        StatusText.BeginAnimation(OpacityProperty, null);
        Track.BeginAnimation(OpacityProperty, null);
    }

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}
