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
using RaycastPersonal.Services.Activity;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using Screen = System.Windows.Forms.Screen;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Size = System.Windows.Size;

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

        _celebTimer = new DispatcherTimer { Interval = CelebrationHold };
        _celebTimer.Tick += (_, _) =>
        {
            _celebTimer.Stop();
            if (_hovered) return; // hover holds it; leaving ends it
            EndCelebration();
        };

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
        CancelCelebration();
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

    /// <summary>A small hop: a new chat bubble arrived (ignored while asleep or celebrating).</summary>
    public void Nudge()
    {
        if (_celebrating || !IsVisible) return;
        if (_sleeping) Wake(hop: true, notify: false);
        else Bounce(small: true);
    }

    /// <summary>Nova's window on screen in physical pixels, or null while hidden.</summary>
    public System.Drawing.Rectangle? ScreenRect()
    {
        if (!IsVisible || Opacity < 0.05) return null;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !Win32Native.GetWindowRect(hwnd, out var r)) return null;
        // Only the mascot matters for anchoring (the speech bubble beside it comes and goes).
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var tl = MascotHost.TranslatePoint(new Point(0, 0), this);
            int x = r.Left + (int)Math.Round(tl.X * dpi.DpiScaleX);
            int y = r.Top + (int)Math.Round(tl.Y * dpi.DpiScaleY);
            int w = (int)Math.Round(MascotHost.ActualWidth * dpi.DpiScaleX);
            int h = (int)Math.Round(MascotHost.ActualHeight * dpi.DpiScaleY);
            if (w > 0 && h > 0) return new System.Drawing.Rectangle(x, y, w, h);
        }
        catch { }
        return new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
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
            FrameworkElement? side = BubbleHost.Visibility == Visibility.Visible ? BubbleHost
                : CloudHost.Visibility == Visibility.Visible ? CloudHost : null;
            if (side != null)
            {
                double mW = MascotHost.ActualWidth * scale;
                double mH = MascotHost.ActualHeight * scale;
                double bW = (side.ActualWidth > 0 ? side.ActualWidth : side == BubbleHost ? BubbleHost.Width : 300) * scale;
                double bH = (side.ActualHeight + 26) * scale;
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

        // The thought cloud mirrors the same way; its trailing dots always point back at Nova.
        Grid.SetColumn(CloudHost, h ? 1 : 0);
        CloudHost.HorizontalAlignment = h ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        CloudHost.VerticalAlignment = va;
        CloudHost.Margin = new Thickness(h ? -12 : 0, v ? 48 : 0, h ? 0 : -12, v ? 0 : 48);
        CloudHost.RenderTransformOrigin = new Point(h ? 0 : 1, v ? 0 : 1);
        Grid.SetRow(CloudBody, v ? 1 : 0);
        Grid.SetRow(CloudTail, v ? 0 : 1);
        CloudTail.HorizontalAlignment = h ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        CloudTail.Margin = v ? new Thickness(h ? 6 : 0, 0, h ? 0 : 6, -6) : new Thickness(h ? 6 : 0, -6, h ? 0 : 6, 0);
        CloudTailFlip.ScaleX = h ? -1 : 1;
        CloudTailFlip.ScaleY = v ? -1 : 1;
        // The badge goes in the hand away from the cloud (its tail points at Nova's other side).
        HoldArmFlip.ScaleX = BadgeLayerFlip.ScaleX = GlyphFlip.ScaleX = h ? -1 : 1;
        HoldArm.Fill = h ? LeftArm.Fill : WaveArm.Fill;
        HoldArm.Stroke = h ? HoldArmStrokeLeft : HoldArmStrokeRight;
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

    // ---------- App-activity celebration ("Done!" jump, held check badge, thought cloud) ----------

    /// <summary>What the celebration shows. <see cref="Items"/> (collapsed batch) replaces <see cref="Title"/> when set.</summary>
    public sealed record CelebrationSpec(
        ActivityKind Kind,
        string Headline,
        string Title,
        IReadOnlyList<(ActivityKind Kind, string Text)>? Items,
        string? Detail,
        string Subtitle,
        TimeSpan Hold);

    public static readonly TimeSpan CelebrationHold = TimeSpan.FromSeconds(6);

    /// <summary>The user clicked the cloud.</summary>
    public event Action? CelebrationClicked;
    /// <summary>The celebration finished its outro (not raised by <see cref="CancelCelebration"/>).</summary>
    public event Action? CelebrationEnded;

    public bool IsCelebrating => _celebrating;

    private readonly DispatcherTimer _celebTimer;
    private Storyboard? _celebSb, _outroSb;
    private bool _celebrating, _cloudPressed;

    private static readonly SolidColorBrush DoneAccent = Frozen("#4ADE80"), NeedsAccent = Frozen("#FBBF24"), FailAccent = Frozen("#F87171");
    private static readonly SolidColorBrush DoneStroke = Frozen("#9934D399"), NeedsStroke = Frozen("#99F59E0B"), FailStroke = Frozen("#99EF4444");

    private static readonly SolidColorBrush HoldArmStrokeRight = Frozen("#B026C9"), HoldArmStrokeLeft = Frozen("#6D3FD9");

    /// <summary>The arm on the side that holds the badge (it hides while the raised HoldArm shows).</summary>
    private UIElement HoldSideArm => _flipH ? LeftArm : WaveArm;

    private static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Plays the celebration: anticipation squash → jump while raising a badge (green check / amber "!" / red "x"),
    /// happy eyes, decaying landing bounces with sparkles, then a thought cloud with the task. Holds for
    /// <see cref="CelebrationSpec.Hold"/> (paused while hovered; hover-out ends it), then eases back to idle.
    /// Never activates the window.
    /// </summary>
    public void Celebrate(CelebrationSpec spec)
    {
        if (_celebrating) CancelCelebration();
        _celebrating = true;
        EndNamePrompt();
        if (_sleeping) Wake(hop: false, notify: false);
        if (BubbleHost.Visibility == Visibility.Visible)
        {
            IsShowingBubble = false;
            _autoHideTimer.Stop();
            BubbleHost.Visibility = Visibility.Collapsed;
        }
        SetHint(false);
        ApplyCelebrationLook(spec);
        CloudHost.Visibility = Visibility.Visible;

        if (!IsVisible || Opacity < 1)
        {
            if (!IsVisible) Show();
            BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(200)));
        }
        if (!_animating) StartIdleAnimations();
        UpdateLayout();
        Reposition();

        _celebSb = BuildCelebration(spec.Kind);
        _celebSb.Begin(this, true);

        _celebTimer.Stop();
        _celebTimer.Interval = spec.Hold + TimeSpan.FromSeconds(spec.Kind == ActivityKind.Done ? 1.2 : 0.7);
        if (!_hovered) _celebTimer.Start();
    }

    /// <summary>More events are waiting: shorten the current hold so the next one comes sooner.</summary>
    public void HurryCelebration()
    {
        if (!_celebrating || _outroSb != null || _hovered) return;
        _celebTimer.Stop();
        _celebTimer.Interval = TimeSpan.FromSeconds(2.8);
        _celebTimer.Start();
    }

    /// <summary>Eases back to the idle pose, then raises <see cref="CelebrationEnded"/>.</summary>
    public void EndCelebration()
    {
        if (!_celebrating || _outroSb != null) return;
        _celebTimer.Stop();
        var sb = new Storyboard();
        Timeline.SetDesiredFrameRate(sb, 60);
        var ms = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        void To(DependencyObject target, object prop, double value)
        {
            var a = new DoubleAnimation(value, ms) { EasingFunction = ease };
            Storyboard.SetTarget(a, target);
            Storyboard.SetTargetProperty(a, prop as PropertyPath ?? new PropertyPath((DependencyProperty)prop));
            sb.Children.Add(a);
        }
        To(CheckBadge, OpacityProperty, 0);
        To(CheckBadge, InGroup(0, ScaleTransform.ScaleXProperty), 0.5);
        To(CheckBadge, InGroup(0, ScaleTransform.ScaleYProperty), 0.5);
        To(CheckBadge, InGroup(1, RotateTransform.AngleProperty), 0);
        To(HoldArm, OpacityProperty, 0);
        To(HoldArm, Direct(RotateTransform.AngleProperty), -20);
        To(WaveArm, OpacityProperty, 1);
        To(LeftArm, OpacityProperty, 1);
        To(Eyes, OpacityProperty, 1);
        To(HappyEyes, OpacityProperty, 0);
        To(Smile, OpacityProperty, 1);
        To(HappyMouth, OpacityProperty, 0);
        To(Badge, OpacityProperty, 1);
        To(Body, InGroup(1, ScaleTransform.ScaleXProperty), 1);
        To(Body, InGroup(1, ScaleTransform.ScaleYProperty), 1);
        To(CheckBadge, InGroup(2, ScaleTransform.ScaleXProperty), 1);
        To(CheckBadge, InGroup(2, ScaleTransform.ScaleYProperty), 1);
        To(Body, InGroup(4, TranslateTransform.YProperty), 0);
        To(GroundShadow, InGroup(1, ScaleTransform.ScaleXProperty), 1);
        To(GroundShadow, InGroup(1, ScaleTransform.ScaleYProperty), 1);
        To(CloudHost, OpacityProperty, 0);
        To(CloudHost, Direct(ScaleTransform.ScaleXProperty), 0.92);
        To(CloudHost, Direct(ScaleTransform.ScaleYProperty), 0.92);
        sb.Completed += (_, _) =>
        {
            if (_outroSb != sb) return;
            FinishCelebration();
            CelebrationEnded?.Invoke();
        };
        _outroSb = sb;
        sb.Begin(this, HandoffBehavior.SnapshotAndReplace, true);
    }

    /// <summary>Stops at once (Nova hidden / turned off). No <see cref="CelebrationEnded"/>.</summary>
    public void CancelCelebration()
    {
        if (!_celebrating) return;
        FinishCelebration();
    }

    private void FinishCelebration()
    {
        _celebTimer.Stop();
        try { _outroSb?.Remove(this); } catch { }
        try { _celebSb?.Remove(this); } catch { }
        _outroSb = null;
        _celebSb = null;
        _celebrating = false;
        _cloudPressed = false;
        CloudHost.Visibility = Visibility.Collapsed;
        if (IsVisible) { UpdateLayout(); Reposition(); }
    }

    /// <summary>Freezes the celebration at <paramref name="t"/> (offscreen render checks / previews).</summary>
    public void DebugSeekCelebration(TimeSpan t)
    {
        if (_celebSb == null) return;
        _celebTimer.Stop();
        _celebSb.Pause(this);
        _celebSb.SeekAlignedToLastTick(this, t, TimeSeekOrigin.BeginTime);
    }

    private void ApplyCelebrationLook(CelebrationSpec s)
    {
        var (accent, stroke, c1, c2, glow) = s.Kind switch
        {
            ActivityKind.NeedsInput => (NeedsAccent, NeedsStroke, "#FCD34D", "#D97706", "#F59E0B"),
            ActivityKind.Failed => (FailAccent, FailStroke, "#F87171", "#DC2626", "#EF4444"),
            _ => (DoneAccent, DoneStroke, "#4ADE80", "#16A34A", "#22C55E"),
        };
        BadgeStop1.Color = (Color)ColorConverter.ConvertFromString(c1);
        BadgeStop2.Color = (Color)ColorConverter.ConvertFromString(c2);
        BadgeGlow.Color = (Color)ColorConverter.ConvertFromString(glow);
        GlyphCheck.Visibility = s.Kind == ActivityKind.Done ? Visibility.Visible : Visibility.Collapsed;
        GlyphBang.Visibility = s.Kind == ActivityKind.NeedsInput ? Visibility.Visible : Visibility.Collapsed;
        GlyphCross.Visibility = s.Kind == ActivityKind.Failed ? Visibility.Visible : Visibility.Collapsed;

        CloudShape.Stroke = stroke;
        foreach (var dot in new[] { CloudDot1, CloudDot2, CloudDot3 }) dot.Stroke = stroke;
        CloudHeadline.Foreground = accent;
        CloudHeadline.Text = s.Headline;

        var rtl = NovaPersonality.HasHebrew(s.Title);
        CloudTitle.FlowDirection = rtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        CloudItems.Children.Clear();
        if (s.Items is { Count: > 0 })
        {
            CloudTitle.Visibility = Visibility.Collapsed;
            CloudItems.Visibility = Visibility.Visible;
            foreach (var (kind, text) in s.Items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var mark = new TextBlock
                {
                    Text = kind switch { ActivityKind.Done => "✓", ActivityKind.NeedsInput => "!", ActivityKind.Failed => "✕", _ => "•" },
                    Foreground = kind switch { ActivityKind.NeedsInput => NeedsAccent, ActivityKind.Failed => FailAccent, _ => DoneAccent },
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    Width = 14,
                };
                DockPanel.SetDock(mark, Dock.Left);
                row.Children.Add(mark);
                row.Children.Add(new TextBlock
                {
                    Text = text,
                    Foreground = text.StartsWith('+') ? CloudSubtitle.Foreground : CloudTitle.Foreground,
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FlowDirection = NovaPersonality.HasHebrew(text) ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight,
                });
                CloudItems.Children.Add(row);
            }
        }
        else
        {
            CloudTitle.Visibility = Visibility.Visible;
            CloudItems.Visibility = Visibility.Collapsed;
            CloudTitle.Text = s.Title;
        }
        CloudDetail.Text = s.Detail ?? "";
        CloudDetail.Visibility = string.IsNullOrWhiteSpace(s.Detail) ? Visibility.Collapsed : Visibility.Visible;
        CloudSubtitle.Text = s.Subtitle;
        CloudHost.ToolTip = "Click to open";
    }

    // Keyframe helpers: K(ms, value[, easing])
    private static EasingDoubleKeyFrame K(double ms, double v, IEasingFunction? e = null) =>
        new(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), e);

    private static void Track(Storyboard sb, DependencyObject target, DependencyProperty prop, params EasingDoubleKeyFrame[] frames) =>
        Track(sb, target, new PropertyPath(prop), frames);

    /// <summary>The body's squash track, plus the inverse on the held badge so it follows the hand but stays round.</summary>
    private void Squash(Storyboard sb, DependencyProperty prop, params EasingDoubleKeyFrame[] frames)
    {
        Track(sb, Body, InGroup(1, prop), frames);
        Track(sb, CheckBadge, InGroup(2, prop), frames.Select(f => K(f.KeyTime.TimeSpan.TotalMilliseconds, 1 / f.Value, f.EasingFunction)).ToArray());
    }

    // Transforms are animated through their owning element (a storyboard can't target a Freezable directly).
    private static void Track(Storyboard sb, DependencyObject target, PropertyPath path, params EasingDoubleKeyFrame[] frames)
    {
        var a = new DoubleAnimationUsingKeyFrames();
        foreach (var f in frames) a.KeyFrames.Add(f);
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, path);
        sb.Children.Add(a);
    }

    /// <summary>RenderTransform.Children[index].prop (element's RenderTransform is a TransformGroup).</summary>
    private static PropertyPath InGroup(int index, DependencyProperty prop) =>
        new($"(0).(1)[{index}].(2)", UIElement.RenderTransformProperty, TransformGroup.ChildrenProperty, prop);

    /// <summary>RenderTransform.prop (element's RenderTransform is a single transform).</summary>
    private static PropertyPath Direct(DependencyProperty prop) => new("(0).(1)", UIElement.RenderTransformProperty, prop);

    private Storyboard BuildCelebration(ActivityKind kind)
    {
        var sb = new Storyboard();
        Timeline.SetDesiredFrameRate(sb, 60);
        var outQ = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var inQ = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        var outC = new CubicEase { EasingMode = EasingMode.EaseOut };
        var inOut = new SineEase { EasingMode = EasingMode.EaseInOut };
        var back = new BackEase { Amplitude = 0.55, EasingMode = EasingMode.EaseOut };
        var softBack = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut };
        var sx = ScaleTransform.ScaleXProperty;
        var sy = ScaleTransform.ScaleYProperty;

        if (kind == ActivityKind.Done)
        {
            // 1) anticipation squash, 2) jump, 3) apex hang, 4) land + 2–3 decaying bounces
            Track(sb, Body, InGroup(4, TranslateTransform.YProperty),
                K(0, 0), K(170, 0), K(330, -24, outQ), K(520, -34, outQ), K(640, -33, inOut), K(900, 0, inQ),
                K(1050, -11, outQ), K(1190, 0, inQ), K(1290, -4.5, outQ), K(1380, 0, inQ), K(1440, -1.4, outQ), K(1500, 0, inQ));
            Squash(sb, sy,
                K(0, 1), K(170, 0.8, outC), K(300, 1.14, outQ), K(480, 1, inOut), K(840, 1.05, inQ), K(920, 0.8, outQ),
                K(1050, 1.06, outQ), K(1190, 0.92, inQ), K(1290, 1.02, outQ), K(1380, 0.97, inQ), K(1500, 1, outQ));
            Squash(sb, sx,
                K(0, 1), K(170, 1.16, outC), K(300, 0.9, outQ), K(480, 1, inOut), K(840, 0.97, inQ), K(920, 1.16, outQ),
                K(1050, 0.97, outQ), K(1190, 1.06, inQ), K(1290, 0.99, outQ), K(1380, 1.02, inQ), K(1500, 1, outQ));
            foreach (var p in new[] { sx, sy })
                Track(sb, GroundShadow, InGroup(1, p),
                    K(0, 1), K(170, 1.1), K(520, 0.55, outQ), K(640, 0.56), K(900, 1.08, inQ), K(1050, 0.82, outQ),
                    K(1190, 1, inQ), K(1290, 0.94, outQ), K(1380, 1, inQ));

            // Happy face while airborne, and it stays happy until the outro.
            Track(sb, Eyes, OpacityProperty, K(0, 1), K(250, 1), K(320, 0));
            Track(sb, HappyEyes, OpacityProperty, K(0, 0), K(250, 0), K(320, 1));
            Track(sb, Smile, OpacityProperty, K(0, 1), K(250, 1), K(320, 0));
            Track(sb, HappyMouth, OpacityProperty, K(0, 0), K(250, 0), K(320, 1));

            // Raise the arm and pop the badge up into the air.
            Track(sb, HoldSideArm, OpacityProperty, K(0, 1), K(230, 1), K(290, 0));
            Track(sb, HoldArm, OpacityProperty, K(0, 0), K(230, 0), K(290, 1));
            Track(sb, HoldArm, Direct(RotateTransform.AngleProperty), K(0, -15), K(230, -15), K(420, -70, back), K(600, -58, inOut));
            Track(sb, Badge, OpacityProperty, K(0, 1), K(200, 1), K(250, 0));
            Track(sb, CheckBadge, OpacityProperty, K(0, 0), K(280, 0), K(340, 1));
            foreach (var p in new[] { sx, sy })
                Track(sb, CheckBadge, InGroup(0, p), K(0, 0), K(280, 0), K(470, 1.2, back), K(600, 1, inOut), K(920, 1.12, outQ), K(1100, 1, inOut));
            Track(sb, CheckBadge, InGroup(1, RotateTransform.AngleProperty),
                K(0, -30), K(280, -30), K(560, 9, outC), K(760, -5, inOut), K(980, 0, inOut),
                K(1700, 7, inOut), K(2150, -5, inOut), K(2600, 4, inOut), K(3000, 0, inOut));

            // Sparkles on landing.
            var sparks = new (UIElement El, int _)[] { (Spark1, 1), (Spark2, 2), (Spark3, 3), (Spark4, 4) };
            for (int i = 0; i < sparks.Length; i++)
            {
                double t0 = 900 + i * 70;
                Track(sb, sparks[i].El, OpacityProperty, K(0, 0), K(t0, 0), K(t0 + 90, 1), K(t0 + 420, 1), K(t0 + 640, 0, inQ));
                foreach (var p in new[] { sx, sy })
                    Track(sb, sparks[i].El, Direct(p), K(0, 0), K(t0, 0), K(t0 + 220, 1.25, back), K(t0 + 640, 0.4, inQ));
            }

            // The thought cloud floats in once Nova has landed.
            Track(sb, CloudHost, OpacityProperty, K(0, 0), K(860, 0), K(1060, 1, outQ));
            foreach (var p in new[] { sx, sy })
                Track(sb, CloudHost, Direct(p), K(0, 0.55), K(860, 0.55), K(1140, 1, softBack));
        }
        else
        {
            // Needs input / failed: a small, gentler hop with the amber "!" (or red "x").
            Track(sb, Body, InGroup(4, TranslateTransform.YProperty),
                K(0, 0), K(140, 0), K(310, -13, outQ), K(480, 0, inQ), K(560, -3, outQ), K(640, 0, inQ));
            Squash(sb, sy, K(0, 1), K(140, 0.9, outC), K(260, 1.06, outQ), K(420, 1, inOut), K(490, 0.93, outQ), K(640, 1, outQ));
            Squash(sb, sx, K(0, 1), K(140, 1.08, outC), K(260, 0.96, outQ), K(420, 1, inOut), K(490, 1.05, outQ), K(640, 1, outQ));
            foreach (var p in new[] { sx, sy })
                Track(sb, GroundShadow, InGroup(1, p), K(0, 1), K(310, 0.78, outQ), K(480, 1, inQ));
            Track(sb, HoldSideArm, OpacityProperty, K(0, 1), K(170, 1), K(230, 0));
            Track(sb, HoldArm, OpacityProperty, K(0, 0), K(170, 0), K(230, 1));
            Track(sb, HoldArm, Direct(RotateTransform.AngleProperty), K(0, -15), K(170, -15), K(360, -66, back), K(520, -58, inOut));
            Track(sb, Badge, OpacityProperty, K(0, 1), K(150, 1), K(200, 0));
            Track(sb, CheckBadge, OpacityProperty, K(0, 0), K(220, 0), K(280, 1));
            foreach (var p in new[] { sx, sy })
                Track(sb, CheckBadge, InGroup(0, p),
                    K(0, 0), K(220, 0), K(400, 1.12, back), K(520, 1, inOut),
                    K(1300, 1, inOut), K(1420, 1.12, outQ), K(1560, 1, inOut), K(1680, 1.1, outQ), K(1820, 1, inOut));
            Track(sb, CheckBadge, InGroup(1, RotateTransform.AngleProperty),
                K(0, -12), K(220, -12), K(480, 6, outC), K(700, 0, inOut), K(1420, -8, inOut), K(1560, 7, inOut), K(1700, -4, inOut), K(1840, 0, inOut));
            Track(sb, CloudHost, OpacityProperty, K(0, 0), K(420, 0), K(620, 1, outQ));
            foreach (var p in new[] { sx, sy })
                Track(sb, CloudHost, Direct(p), K(0, 0.6), K(420, 0.6), K(700, 1, softBack));
        }
        return sb;
    }

    // ---------- Cloud input + shape ----------

    private void Cloud_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _cloudPressed = true;
    }

    private void Cloud_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_cloudPressed) return;
        _cloudPressed = false;
        if (!_celebrating) return;
        CelebrationClicked?.Invoke();
        EndCelebration();
    }

    private void CloudBody_SizeChanged(object sender, SizeChangedEventArgs e) =>
        CloudShape.Data = BuildCloud(e.NewSize.Width, e.NewSize.Height);

    /// <summary>
    /// A puffy cloud outline filling <paramref name="w"/>×<paramref name="h"/>: bump circles on a rounded rectangle,
    /// joined by their outer arcs (so the stroke never crosses the inside). Built for the real size so the
    /// bumps stay round however long the task title is.
    /// </summary>
    internal static Geometry BuildCloud(double w, double h)
    {
        double r = Math.Clamp(h * 0.19, 9, 14);
        double inset = r * 1.12 + 1.5;
        var rect = new Rect(inset, inset, w - 2 * inset, h - 2 * inset);
        if (rect.Width <= 1 || rect.Height <= 1) return Geometry.Empty;
        double cr = Math.Min(Math.Min(rect.Width, rect.Height) / 2, r * 1.5);

        // Rounded-rect perimeter as a clockwise polyline (screen coordinates).
        var pts = new List<Point>();
        void Corner(double cx, double cy, double fromDeg)
        {
            for (int i = 0; i <= 8; i++)
            {
                double a = (fromDeg + i * 90.0 / 8) * Math.PI / 180;
                pts.Add(new Point(cx + cr * Math.Cos(a), cy + cr * Math.Sin(a)));
            }
        }
        Corner(rect.Right - cr, rect.Top + cr, -90);
        Corner(rect.Right - cr, rect.Bottom - cr, 0);
        Corner(rect.Left + cr, rect.Bottom - cr, 90);
        Corner(rect.Left + cr, rect.Top + cr, 180);
        pts.Add(pts[0]);
        var cum = new double[pts.Count];
        for (int i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + (pts[i] - pts[i - 1]).Length;
        double per = cum[^1];
        Point At(double d)
        {
            d %= per;
            int i = 1;
            while (i < cum.Length - 1 && cum[i] < d) i++;
            double seg = cum[i] - cum[i - 1];
            double t = seg > 0 ? (d - cum[i - 1]) / seg : 0;
            return pts[i - 1] + (pts[i] - pts[i - 1]) * t;
        }

        int n = Math.Max(8, (int)Math.Round(per / (r * 1.5)));
        var c = new Point[n];
        var rad = new double[n];
        double start = per * 0.07; // don't start exactly on a corner
        for (int i = 0; i < n; i++)
        {
            c[i] = At(start + i * per / n);
            rad[i] = r * (1 + 0.11 * Math.Sin(i * 2.4 + 0.6));
        }
        var center = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var ip = new Point[n]; // ip[i] = outer intersection of circle i and i+1
        for (int i = 0; i < n; i++) ip[i] = OuterIntersection(c[i], rad[i], c[(i + 1) % n], rad[(i + 1) % n], center);

        var fig = new PathFigure { StartPoint = ip[n - 1], IsClosed = true, IsFilled = true };
        for (int i = 0; i < n; i++)
        {
            var from = i == 0 ? ip[n - 1] : ip[i - 1];
            var to = ip[i];
            double a1 = Math.Atan2(from.Y - c[i].Y, from.X - c[i].X);
            double a2 = Math.Atan2(to.Y - c[i].Y, to.X - c[i].X);
            double sweep = a2 - a1;
            while (sweep < 0) sweep += 2 * Math.PI;
            fig.Segments.Add(new ArcSegment(to, new Size(rad[i], rad[i]), 0, sweep > Math.PI, SweepDirection.Clockwise, true));
        }
        var g = new PathGeometry(new[] { fig });
        g.Freeze();
        return g;
    }

    private static Point OuterIntersection(Point c0, double r0, Point c1, double r1, Point inside)
    {
        var d = c1 - c0;
        double dist = d.Length;
        if (dist < 1e-6 || dist > r0 + r1) return c0 + d / 2; // no overlap: fall back to the midpoint
        double a = (r0 * r0 - r1 * r1 + dist * dist) / (2 * dist);
        double hh = Math.Sqrt(Math.Max(0, r0 * r0 - a * a));
        var mid = c0 + d * (a / dist);
        var perp = new Vector(-d.Y / dist, d.X / dist);
        var p1 = mid + perp * hh;
        var p2 = mid - perp * hh;
        return (p1 - inside).LengthSquared >= (p2 - inside).LengthSquared ? p1 : p2;
    }

    // ---------- Input ----------

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        _hovered = true;
        _autoHideTimer.Stop();
        if (_celebrating) _celebTimer.Stop();
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        _hovered = false;
        if (IsShowingBubble) { _autoHideTimer.Stop(); _autoHideTimer.Start(); }
        if (_celebrating && _outroSb == null)
        {
            // Hover-out: the user has seen it; wind down shortly.
            _celebTimer.Stop();
            _celebTimer.Interval = TimeSpan.FromSeconds(1.4);
            _celebTimer.Start();
        }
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
