using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RaycastPersonal.Services;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using Screen = System.Windows.Forms.Screen;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace RaycastPersonal.Windows;

/// <summary>
/// "Nova", the nstart77 assistant mascot: a small borderless, topmost, non-activating window. By default it
/// sits above the taskbar at the bottom-right of the primary work area; it can be dragged anywhere (the
/// position is stored per monitor as fractions of that monitor's work area). All placement math is done in
/// physical pixels with the target monitor's DPI, so mixed-DPI setups place it correctly.
/// </summary>
public partial class TipsAssistantWindow : Window
{
    public static readonly TimeSpan TipDuration = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan NoteDuration = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan SleepAfterIdle = TimeSpan.FromMinutes(10);
    private const double SmallScale = 0.75;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _blinkTimer;
    private readonly DispatcherTimer _eyeTimer;   // ~8 fps, only while visible and awake
    private readonly DispatcherTimer _idleTimer;  // every 20 s, decides when Nova naps
    private readonly Random _rng = new();
    private bool _hovered;        // anywhere over the window (pauses the bubble auto-hide)
    private bool _mascotHovered;
    private bool _animating;
    private bool _sleeping;
    private int _activeChecks;
    private Win32Native.POINT _lastCursor;
    private double _pupilX = 1, _pupilY = 1.2;

    // Placement
    private string? _savedDevice;
    private double _savedFx, _savedFy;
    private bool _hasSaved;
    private System.Drawing.Point? _anchorOverride; // while dragging
    private Screen? _overrideScreen;
    private bool _flipH, _flipV;
    private bool _positioning;

    // Drag / click
    private bool _pressed, _dragging, _suppressClick;
    private Win32Native.POINT _pressCursor;
    private System.Drawing.Point _pressAnchor;

    public event Action? TryItRequested;
    public event Action? NextRequested;
    public event Action? DismissRequested;
    public event Action? BubbleTimedOut;
    public event Action? MascotClicked;
    public event Action? BadgeClicked;
    public event Action<System.Drawing.Point>? MascotRightClicked;
    /// <summary>The user saved a name in the name prompt (raw text; the service sanitizes it).</summary>
    public event Action<string>? NameSubmitted;
    /// <summary>The user pressed Skip / Esc / ✕ in the name prompt.</summary>
    public event Action? NameSkipped;
    /// <summary>Nova woke up from a nap on its own (hover or the user being back); arg = how long it slept.</summary>
    public event Action<TimeSpan>? WokeUp;
    /// <summary>Raised after a drag (serialized position) or a reset (null).</summary>
    public event Action<string?>? PositionCommitted;

    /// <summary>True while the speech bubble is on screen.</summary>
    public bool IsShowingBubble { get; private set; }

    public bool HasCustomPosition => _hasSaved;

    public TipsAssistantWindow()
    {
        InitializeComponent();

        _autoHideTimer = new DispatcherTimer { Interval = TipDuration };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            // Never pull the name box away while the user is typing in it.
            if (_namePromptActive && NameBox.IsKeyboardFocused) { _autoHideTimer.Start(); return; }
            if (!_hovered) BubbleTimedOut?.Invoke();
        };

        _blinkTimer = new DispatcherTimer(DispatcherPriority.Background);
        _blinkTimer.Tick += (_, _) => Blink();

        _eyeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
        _eyeTimer.Tick += (_, _) => TrackCursor();

        _idleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _idleTimer.Tick += (_, _) => CheckIdle();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        SizeChanged += (_, _) => Reposition();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Loaded);
    }

    // ---------- Public API ----------

    /// <summary>Shows Nova idling (no speech bubble).</summary>
    public void ShowIdle()
    {
        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(260)));
        StartIdleAnimations();
    }

    /// <summary>Shows the speech bubble. <paramref name="counter"/> (e.g. "1/3") is shown as a small pill when set.</summary>
    /// <paramref name="primaryLabel"/> null hides the primary button (small talk); <paramref name="rtl"/> lays the text out right-to-left.
    public void ShowBubble(string title, string text, string? primaryLabel, bool showNext, string? counter, TimeSpan duration, bool attention, bool rtl = false)
    {
        EndNamePrompt();
        TitleText.Text = title;
        BodyText.Text = text;
        SetDirection(rtl);
        TryBtn.Content = primaryLabel ?? "";
        TryBtn.Visibility = primaryLabel == null ? Visibility.Collapsed : Visibility.Visible;
        NextBtn.Visibility = showNext ? Visibility.Visible : Visibility.Collapsed;
        ActionsRow.Visibility = primaryLabel == null && !showNext ? Visibility.Collapsed : Visibility.Visible;
        BodyText.Margin = ActionsRow.Visibility == Visibility.Visible ? new Thickness(0, 5, 0, 10) : new Thickness(0, 5, 0, 2);
        CounterPill.Visibility = string.IsNullOrEmpty(counter) ? Visibility.Collapsed : Visibility.Visible;
        CounterText.Text = counter ?? "";
        PresentBubble(duration, attention);
    }

    /// <summary>
    /// Shows the "What should I call you?" prompt with an inline text box. Nova drops its no-activate style
    /// for as long as the prompt is up (so clicking the box gives it keyboard focus); with
    /// <paramref name="activateNow"/> (user just interacted with Nova) it also takes focus right away.
    /// </summary>
    public void ShowNamePrompt(string title, string text, string? current, bool activateNow, TimeSpan duration)
    {
        TitleText.Text = title;
        BodyText.Text = text;
        SetDirection(false);
        BodyText.Margin = new Thickness(0, 5, 0, 8);
        ActionsRow.Visibility = Visibility.Collapsed;
        CounterPill.Visibility = Visibility.Collapsed;
        NamePanel.Visibility = Visibility.Visible;
        NameBox.Text = current ?? "";
        NameBox.SelectAll();
        UpdateNameBoxLook();
        _namePromptActive = true;
        SetActivatable(true);
        PresentBubble(duration, attention: false);
        if (activateNow) FocusNameBox();
    }

    public bool IsNamePromptActive => _namePromptActive;

    /// <summary>Leaves name-prompt mode and goes back to a non-activating window.</summary>
    public void EndNamePrompt()
    {
        if (!_namePromptActive) return;
        _namePromptActive = false;
        NamePanel.Visibility = Visibility.Collapsed;
        ActionsRow.Visibility = Visibility.Visible;
        Keyboard.ClearFocus();
        SetActivatable(false);
    }

    private bool _namePromptActive;

    private void SetActivatable(bool on)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == 0) return;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE);
            Focusable = on;
        }
        catch { }
    }

    private void FocusNameBox()
    {
        try
        {
            Activate();
            NameBox.Focus();
            Keyboard.Focus(NameBox);
        }
        catch { }
    }

    private void SetDirection(bool rtl)
    {
        var dir = rtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        BodyText.FlowDirection = dir;
        TitleText.FlowDirection = dir;
    }

    private void UpdateNameBoxLook()
    {
        var t = NameBox.Text ?? "";
        NamePlaceholder.Visibility = t.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        NameBox.FlowDirection = NovaPersonality.HasHebrew(t) ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
    }

    private void PresentBubble(TimeSpan duration, bool attention)
    {
        BubbleHost.Visibility = Visibility.Visible;
        IsShowingBubble = true;
        SetHint(false);
        if (_sleeping) Wake(hop: false, notify: false);

        if (!IsVisible || Opacity < 1 || !_animating)
        {
            if (!IsVisible) Show();
            BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            if (!_animating) StartIdleAnimations();
        }
        UpdateLayout();
        Reposition();

        if (attention) Bounce();
        else Wave();

        _autoHideTimer.Stop();
        _autoHideTimer.Interval = duration;
        if (!_hovered) _autoHideTimer.Start();
    }

    /// <summary>Hides only the speech bubble; Nova stays.</summary>
    public void HideBubble()
    {
        EndNamePrompt();
        IsShowingBubble = false;
        _autoHideTimer.Stop();
        if (BubbleHost.Visibility == Visibility.Collapsed) return;
        BubbleHost.Visibility = Visibility.Collapsed;
        if (!IsVisible) return;
        UpdateLayout();
        Reposition();
    }

    /// <summary>Hides without animation (assistant turned off, or a fullscreen app came to the front).</summary>
    public void HideImmediately()
    {
        EndNamePrompt();
        IsShowingBubble = false;
        _autoHideTimer.Stop();
        BubbleHost.Visibility = Visibility.Collapsed;
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        StopIdleAnimations();
        if (IsVisible) Hide();
    }

    public void SetBadge(int count)
    {
        Badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Badge.ToolTip = count == 1 ? "1 missed notification: click to view" : $"{count} missed notifications: click to view";
    }

    public void SetSmall(bool small)
    {
        var s = small ? SmallScale : 1.0;
        if (Math.Abs(SizeScale.ScaleX - s) < 0.001) return;
        SizeScale.ScaleX = s;
        SizeScale.ScaleY = s;
        if (IsVisible) { UpdateLayout(); Reposition(); }
    }

    /// <summary>Applies a stored position (JSON from <see cref="PositionCommitted"/>); null/empty means the default corner.</summary>
    public void SetSavedPosition(string? json)
    {
        _hasSaved = false;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                _savedDevice = root.GetProperty("device").GetString();
                _savedFx = Math.Clamp(root.GetProperty("fx").GetDouble(), 0, 1);
                _savedFy = Math.Clamp(root.GetProperty("fy").GetDouble(), 0, 1);
                _hasSaved = !string.IsNullOrEmpty(_savedDevice);
            }
            catch { _hasSaved = false; }
        }
        if (IsVisible) Reposition();
    }

    public void ResetPosition()
    {
        _hasSaved = false;
        _anchorOverride = null;
        Reposition();
        Bounce(small: true);
        PositionCommitted?.Invoke(null);
    }

    /// <summary>The monitor Nova currently lives on (for fullscreen checks).</summary>
    public nint CurrentMonitor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0 && IsVisible) return Win32Native.MonitorFromWindow(hwnd, 2);
        var anchor = ResolveAnchor(out _);
        return Win32Native.MonitorFromPoint(new Win32Native.POINT { X = anchor.X - 1, Y = anchor.Y - 1 }, 2);
    }

    // ---------- Placement (physical pixels) ----------

    private static double ScaleFor(Screen screen)
    {
        try
        {
            var b = screen.Bounds;
            var mon = Win32Native.MonitorFromPoint(new Win32Native.POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 }, 2);
            if (mon != 0 && GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out var dx, out _) == 0 && dx > 0)
                return dx / 96.0;
        }
        catch { }
        return 1.0;
    }

    /// <summary>Mascot bottom-right corner in physical screen pixels (unclamped), and the screen it belongs to.</summary>
    private System.Drawing.Point ResolveAnchor(out Screen screen)
    {
        if (_anchorOverride is { } o && _overrideScreen != null)
        {
            screen = _overrideScreen;
            return o;
        }
        if (_hasSaved)
        {
            var saved = Screen.AllScreens.FirstOrDefault(s => string.Equals(s.DeviceName, _savedDevice, StringComparison.OrdinalIgnoreCase));
            if (saved != null)
            {
                screen = saved;
                var wa = saved.WorkingArea;
                return new System.Drawing.Point(
                    wa.Left + (int)Math.Round(_savedFx * wa.Width),
                    wa.Top + (int)Math.Round(_savedFy * wa.Height));
            }
        }
        screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var area = screen.WorkingArea;
        var scale = ScaleFor(screen);
        return new System.Drawing.Point(area.Right - (int)Math.Round(10 * scale), area.Bottom - (int)Math.Round(4 * scale));
    }

    private System.Drawing.Point ClampAnchor(System.Drawing.Point a, Screen screen, double scale)
    {
        var wa = screen.WorkingArea;
        int mW = (int)Math.Ceiling(MascotHost.ActualWidth * scale);
        int mH = (int)Math.Ceiling(MascotHost.ActualHeight * scale);
        int x = Math.Clamp(a.X, wa.Left + mW, Math.Max(wa.Left + mW, wa.Right));
        int y = Math.Clamp(a.Y, wa.Top + mH, Math.Max(wa.Top + mH, wa.Bottom));
        return new System.Drawing.Point(x, y);
    }

    private void Reposition()
    {
        if (_positioning || !IsVisible) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        _positioning = true;
        try
        {
            var anchor = ResolveAnchor(out var screen);
            var scale = ScaleFor(screen);
            anchor = ClampAnchor(anchor, screen, scale);
            var wa = screen.WorkingArea;

            bool flipH = false, flipV = false;
            if (BubbleHost.Visibility == Visibility.Visible)
            {
                double mW = MascotHost.ActualWidth * scale;
                double mH = MascotHost.ActualHeight * scale;
                double bW = (BubbleHost.ActualWidth > 0 ? BubbleHost.ActualWidth : BubbleHost.Width) * scale;
                double bH = (BubbleHost.ActualHeight + 26) * scale;
                flipH = anchor.X - mW - bW - 6 * scale < wa.Left;
                flipV = anchor.Y - Math.Max(mH, bH) - 6 * scale < wa.Top;
            }
            if (ApplyFlip(flipH, flipV)) UpdateLayout();

            var corner = MascotHost.TranslatePoint(new Point(MascotHost.ActualWidth, MascotHost.ActualHeight), this);
            int x = anchor.X - (int)Math.Round(corner.X * scale);
            int y = anchor.Y - (int)Math.Round(corner.Y * scale);
            Win32Native.SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
        catch { }
        finally { _positioning = false; }
    }

    private bool ApplyFlip(bool h, bool v)
    {
        if (h == _flipH && v == _flipV) return false;
        _flipH = h;
        _flipV = v;
        Grid.SetColumn(BubbleHost, h ? 1 : 0);
        Grid.SetColumn(MascotHost, h ? 0 : 1);
        Bubble.Margin = h ? new Thickness(9, 0, 0, 0) : new Thickness(0, 0, 9, 0);
        BubbleTail.HorizontalAlignment = h ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        TailFlip.ScaleX = h ? -1 : 1;

        var va = v ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        BubbleHost.VerticalAlignment = va;
        MascotHost.VerticalAlignment = va;
        BubbleHost.Margin = v ? new Thickness(0, 34, 0, 0) : new Thickness(0, 0, 0, 26);
        BubbleTail.VerticalAlignment = va;
        BubbleTail.Margin = v ? new Thickness(0, 16, 0, 0) : new Thickness(0, 0, 0, 16);
        return true;
    }

    private string SerializePosition(System.Drawing.Point anchor, Screen screen)
    {
        var wa = screen.WorkingArea;
        double fx = wa.Width > 0 ? (anchor.X - wa.Left) / (double)wa.Width : 1;
        double fy = wa.Height > 0 ? (anchor.Y - wa.Top) / (double)wa.Height : 1;
        return JsonSerializer.Serialize(new
        {
            device = screen.DeviceName,
            fx = Math.Round(Math.Clamp(fx, 0, 1), 5),
            fy = Math.Round(Math.Clamp(fy, 0, 1), 5),
        });
    }

    // ---------- Mascot animation ----------

    private static T Capped<T>(T timeline, int fps) where T : Timeline
    {
        Timeline.SetDesiredFrameRate(timeline, fps);
        return timeline;
    }

    private void StartIdleAnimations()
    {
        _animating = true;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        double period = _sleeping ? 3.2 : 1.6;
        double lift = _sleeping ? -2.5 : -6;
        BobTranslate.BeginAnimation(TranslateTransform.YProperty, Capped(new DoubleAnimation(0, lift, TimeSpan.FromSeconds(period))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        }, _sleeping ? 15 : 30));
        var shadow = Capped(new DoubleAnimation(1, _sleeping ? 0.92 : 0.8, TimeSpan.FromSeconds(period))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease
        }, _sleeping ? 15 : 30);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, shadow);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, shadow);

        if (_sleeping)
        {
            StarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            StarScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            StarTip.Opacity = 0.55;
            _blinkTimer.Stop();
            _eyeTimer.Stop();
            StartZzz();
        }
        else
        {
            StarTip.Opacity = 1;
            var twinkle = Capped(new DoubleAnimation(1, 1.25, TimeSpan.FromSeconds(0.9))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = ease
            }, 30);
            StarScale.BeginAnimation(ScaleTransform.ScaleXProperty, twinkle);
            StarScale.BeginAnimation(ScaleTransform.ScaleYProperty, twinkle);
            ScheduleBlink();
            _eyeTimer.Start();
        }
        _idleTimer.Start();
    }

    private void StopIdleAnimations()
    {
        _animating = false;
        _blinkTimer.Stop();
        _eyeTimer.Stop();
        _idleTimer.Stop();
        BobTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        StarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        StarScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        WaveRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        PerkScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PerkScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        HintLabel.BeginAnimation(OpacityProperty, null);
        HintLabel.Opacity = 0;
        StopZzz();
        _mascotHovered = false;
        // Hidden Nova wakes up fresh next time.
        if (_sleeping) { _sleeping = false; EyesScale.ScaleY = 1; StarTip.Opacity = 1; }
    }

    private void ScheduleBlink()
    {
        _blinkTimer.Stop();
        _blinkTimer.Interval = TimeSpan.FromMilliseconds(_rng.Next(2200, 5200));
        _blinkTimer.Start();
    }

    private void Blink()
    {
        if (_sleeping) { _blinkTimer.Stop(); return; }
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

    /// <summary>A little hop to draw attention (new notification) or acknowledge (position reset).</summary>
    private void Bounce(bool small = false)
    {
        if (!IsVisible) return;
        double h1 = small ? -7 : -15, h2 = small ? -2 : -5;
        var up = new CubicEase { EasingMode = EasingMode.EaseOut };
        var down = new CubicEase { EasingMode = EasingMode.EaseIn };
        var hop = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        hop.KeyFrames.Add(new EasingDoubleKeyFrame(h1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170)), up));
        hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)), down));
        hop.KeyFrames.Add(new EasingDoubleKeyFrame(h2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(430)), up));
        hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), down));
        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, hop);
        if (!small) Wave();
    }

    private void Perk(bool up)
    {
        double target = up ? 1.07 : 1.0;
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(up ? 160 : 200))
        {
            EasingFunction = up ? new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        PerkScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        PerkScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void SetHint(bool show)
    {
        HintLabel.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 140 : 120)));
    }

    // ---------- Look-at-cursor ----------

    private void TrackCursor()
    {
        if (!IsVisible || _sleeping) { _eyeTimer.Stop(); return; }
        if (!Win32Native.GetCursorPos(out var cur)) return;
        bool moved = cur.X != _lastCursor.X || cur.Y != _lastCursor.Y;
        _lastCursor = cur;
        if (!moved && _settled) return;

        Point eye;
        try { eye = Body.PointToScreen(new Point(40.5, 52.5)); }
        catch { return; }
        double dx = cur.X - eye.X, dy = cur.Y - eye.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double tx = 0, ty = 0;
        if (dist > 1)
        {
            double reach = Math.Min(1, dist / 260.0);
            tx = dx / dist * 2.2 * reach;
            ty = dy / dist * 2.2 * reach;
        }
        double nx = _pupilX + (tx - _pupilX) * 0.5;
        double ny = _pupilY + (ty - _pupilY) * 0.5;
        _settled = Math.Abs(nx - tx) < 0.05 && Math.Abs(ny - ty) < 0.05;
        if (Math.Abs(nx - _pupilX) < 0.02 && Math.Abs(ny - _pupilY) < 0.02) return;
        _pupilX = nx;
        _pupilY = ny;
        PupilShift.X = nx;
        PupilShift.Y = ny;
    }

    private bool _settled;

    // ---------- Naps ----------

    private static TimeSpan UserIdleTime()
    {
        try
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref lii)) return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - lii.dwTime));
        }
        catch { }
        return TimeSpan.Zero;
    }

    private void CheckIdle()
    {
        if (!IsVisible) { _idleTimer.Stop(); return; }
        var idle = UserIdleTime();
        if (!_sleeping)
        {
            if (idle >= SleepAfterIdle && !IsShowingBubble && !_mascotHovered && !_pressed) FallAsleep();
            return;
        }
        // Asleep: hovering wakes Nova; so does a few minutes of the user being back at the keyboard.
        if (idle < TimeSpan.FromSeconds(25)) { if (++_activeChecks >= 9) Wake(hop: false); }
        else _activeChecks = 0;
    }

    private DateTime _sleptAt;

    private void FallAsleep()
    {
        _sleeping = true;
        _sleptAt = DateTime.Now;
        _activeChecks = 0;
        _eyeTimer.Stop();
        _blinkTimer.Stop();
        PupilShift.X = _pupilX = 0;
        PupilShift.Y = _pupilY = 1.5;
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.12, TimeSpan.FromMilliseconds(900))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
        StartIdleAnimations();
    }

    private void Wake(bool hop, bool notify = true)
    {
        if (!_sleeping) return;
        _sleeping = false;
        _activeChecks = 0;
        StopZzz();
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
        EyesScale.ScaleY = 1;
        _settled = false;
        if (_animating) StartIdleAnimations();
        if (hop) Bounce(small: true);
        if (notify) WokeUp?.Invoke(DateTime.Now - _sleptAt);
    }

    private void StartZzz()
    {
        var dur = TimeSpan.FromSeconds(2.6);
        var rise = Capped(new DoubleAnimation(0, -16, dur) { RepeatBehavior = RepeatBehavior.Forever }, 15);
        var drift = Capped(new DoubleAnimation(0, 6, dur) { RepeatBehavior = RepeatBehavior.Forever }, 15);
        var fade = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.6))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(dur)));
        Capped(fade, 15);
        ZzzShift.BeginAnimation(TranslateTransform.YProperty, rise);
        ZzzShift.BeginAnimation(TranslateTransform.XProperty, drift);
        Zzz.BeginAnimation(OpacityProperty, fade);
    }

    private void StopZzz()
    {
        ZzzShift.BeginAnimation(TranslateTransform.YProperty, null);
        ZzzShift.BeginAnimation(TranslateTransform.XProperty, null);
        Zzz.BeginAnimation(OpacityProperty, null);
        Zzz.Opacity = 0;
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
        if (IsShowingBubble) { _autoHideTimer.Stop(); _autoHideTimer.Start(); }
    }

    private void Mascot_MouseEnter(object sender, MouseEventArgs e)
    {
        _mascotHovered = true;
        if (_sleeping) Wake(hop: true);
        if (_dragging) return;
        Perk(true);
        if (!IsShowingBubble) SetHint(true);
    }

    private void Mascot_MouseLeave(object sender, MouseEventArgs e)
    {
        _mascotHovered = false;
        if (_pressed) return;
        Perk(false);
        SetHint(false);
    }

    private void Mascot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            // Double-click: back to the default corner.
            _suppressClick = true;
            ResetPosition();
            return;
        }
        if (!Win32Native.GetCursorPos(out _pressCursor)) return;
        var anchor = ResolveAnchor(out var screen);
        _pressAnchor = ClampAnchor(anchor, screen, ScaleFor(screen));
        _pressed = true;
        _dragging = false;
        Mascot.CaptureMouse();
    }

    private void Mascot_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || !Win32Native.GetCursorPos(out var cur)) return;
        int dx = cur.X - _pressCursor.X, dy = cur.Y - _pressCursor.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            _dragging = true;
            Mascot.Cursor = Cursors.SizeAll;
            SetHint(false);
        }
        _overrideScreen = Screen.FromPoint(new System.Drawing.Point(cur.X, cur.Y));
        _anchorOverride = new System.Drawing.Point(_pressAnchor.X + dx, _pressAnchor.Y + dy);
        Reposition();
    }

    private void Mascot_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var wasPressed = _pressed;
        _pressed = false;
        if (Mascot.IsMouseCaptured) Mascot.ReleaseMouseCapture();
        if (_suppressClick) { _suppressClick = false; return; }
        if (!wasPressed) return;
        if (_dragging) { EndDrag(); return; }
        Wave();
        MascotClicked?.Invoke();
    }

    private void Mascot_LostCapture(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        if (_dragging) EndDrag();
    }

    private void EndDrag()
    {
        _dragging = false;
        Mascot.Cursor = Cursors.Hand;
        if (_anchorOverride is { } o && _overrideScreen != null)
        {
            var screen = _overrideScreen;
            var clamped = ClampAnchor(o, screen, ScaleFor(screen));
            var json = SerializePosition(clamped, screen);
            _anchorOverride = null;
            _overrideScreen = null;
            SetSavedPosition(json);
            PositionCommitted?.Invoke(json);
        }
        if (!_mascotHovered) Perk(false);
    }

    private void Mascot_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_dragging) return;
        Win32Native.GetCursorPos(out var p);
        MascotRightClicked?.Invoke(new System.Drawing.Point(p.X, p.Y));
    }

    private void Badge_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void Badge_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        BadgeClicked?.Invoke();
    }

    private void TryIt_Click(object sender, RoutedEventArgs e) => TryItRequested?.Invoke();

    private void Next_Click(object sender, RoutedEventArgs e) => NextRequested?.Invoke();

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        if (_namePromptActive) { NameSkipped?.Invoke(); return; }
        DismissRequested?.Invoke();
    }

    // ---------- Name prompt input ----------

    private void NameBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Nova is normally no-activate; while the prompt is up a click on the box brings keyboard focus here.
        if (_namePromptActive && !NameBox.IsKeyboardFocused) FocusNameBox();
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateNameBoxLook();

    private void NameBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; NameSubmitted?.Invoke(NameBox.Text ?? ""); }
        else if (e.Key == Key.Escape) { e.Handled = true; NameSkipped?.Invoke(); }
    }

    private void NameSave_Click(object sender, RoutedEventArgs e) => NameSubmitted?.Invoke(NameBox.Text ?? "");

    private void NameSkip_Click(object sender, RoutedEventArgs e) => NameSkipped?.Invoke();
}
