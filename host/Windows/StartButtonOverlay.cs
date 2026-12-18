using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RaycastPersonal.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;

namespace RaycastPersonal.Windows;

/// <summary>
/// Sits on top of the Windows Start button and shows the nstart77 icon, so it is clear the launcher has taken over
/// Start. Left-click opens the launcher; right-click keeps the Win+X menu. Nothing is injected into Explorer: the
/// button's position comes from UI Automation and is re-checked every second (taskbar moves, DPI or display changes,
/// Explorer restarts). Hidden while the taskbar is hidden or a full-screen app is in front.
/// </summary>
internal sealed class StartButtonOverlay : Window
{
    private readonly Action _onClick;
    private readonly DispatcherTimer _timer;
    private readonly Border _plate;
    private AutomationElement? _startButton;
    private nint _trayHwnd;
    private nint _hwnd;
    private Win32Native.RECT _lastRect;
    private bool _busy;

    /// <summary>Last known Start button rectangle (physical pixels); the launcher opens next to it.</summary>
    public static Win32Native.RECT? LastStartButton { get; private set; }

    public StartButtonOverlay(Action onClick)
    {
        _onClick = onClick;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = 1;
        Left = Top = -32000;
        ToolTip = "nstart77";

        var image = new Image { Source = LoadIcon(), Stretch = Stretch.Uniform, Margin = new Thickness(0) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _plate = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
            Child = new Viewbox { Child = image, Width = 24, Height = 24, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center },
        };
        Content = _plate;

        MouseEnter += (_, _) => _plate.Background = Lighten(_plate.Background, true);
        MouseLeave += (_, _) => _plate.Background = Lighten(_plate.Background, false);
        MouseLeftButtonUp += (_, e) => { e.Handled = true; _onClick(); };
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Win32Native.SendKeyCombo(new[] { Win32Native.VK_LWIN }, 0x58); // Win+X, as the real Start button does
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE);
            SetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE, ex | Win32Native.WS_EX_NOACTIVATE | Win32Native.WS_EX_TOOLWINDOW);
        };

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => _ = RefreshAsync();
    }

    public void Enable()
    {
        if (!IsLoaded) Show();
        _timer.Start();
        _ = RefreshAsync();
    }

    public void Disable()
    {
        _timer.Stop();
        Hide();
        _lastRect = default;
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            if (tray != _trayHwnd) { _trayHwnd = tray; _startButton = null; } // Explorer restarted
            if (tray == 0) { Conceal(); return; }

            var (ok, rect) = await Task.Run(() => ReadStartButton(tray));
            if (!ok || rect.Width < 8 || rect.Height < 8 || ForegroundIsFullScreen() || !TaskbarShown(tray, rect))
            {
                Conceal();
                return;
            }

            if (!IsVisible) Show();
            var color = SampleTaskbarColor(rect);
            if (color is { } c && _plate.Background is SolidColorBrush b && b.Color != c && !IsMouseOver)
                _plate.Background = new SolidColorBrush(c);

            // Physical pixels straight to the window; also re-asserts topmost over the taskbar every tick.
            const uint flags = Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW;
            Win32Native.SetWindowPos(_hwnd, Win32Native.HWND_TOPMOST, rect.Left, rect.Top, rect.Width, rect.Height, flags);
            _lastRect = rect;
            LastStartButton = rect;
        }
        catch { Conceal(); }
        finally { _busy = false; }
    }

    private void Conceal()
    {
        if (IsVisible) Hide();
    }

    private (bool, Win32Native.RECT) ReadStartButton(nint tray)
    {
        try
        {
            // Windows 11 taskbar: AutomationId "StartButton". Windows 10 style taskbar (also ExplorerPatcher): class "Start".
            _startButton ??= AutomationElement.FromHandle(tray).FindFirst(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton"),
                new PropertyCondition(AutomationElement.ClassNameProperty, "Start")));
            if (_startButton == null) return (false, default);
            var r = _startButton.Current.BoundingRectangle;
            if (r.IsEmpty) return (false, default);
            return (true, new Win32Native.RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Right, Bottom = (int)r.Bottom });
        }
        catch
        {
            _startButton = null; // stale element (Explorer restarted); look it up again next tick
            return (false, default);
        }
    }

    private static bool TaskbarShown(nint tray, Win32Native.RECT start)
    {
        // An auto-hidden taskbar slides almost entirely off its monitor; the button then sits outside the screen.
        if (!Win32Native.GetWindowRect(tray, out var tr)) return false;
        var screen = System.Windows.Forms.Screen.FromHandle(tray).Bounds;
        int visibleH = Math.Min(tr.Bottom, screen.Bottom) - Math.Max(tr.Top, screen.Top);
        int visibleW = Math.Min(tr.Right, screen.Right) - Math.Max(tr.Left, screen.Left);
        return visibleH > 8 && visibleW > 8 && start.Top >= screen.Top - 1 && start.Bottom <= screen.Bottom + 1;
    }

    private static bool ForegroundIsFullScreen()
    {
        var fg = Win32Native.GetForegroundWindow();
        if (fg == 0) return false;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(fg, cls, 64);
        if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        if (!Win32Native.GetWindowRect(fg, out var r)) return false;
        var mon = System.Windows.Forms.Screen.FromHandle(fg).Bounds;
        return r.Left <= mon.Left && r.Top <= mon.Top && r.Right >= mon.Right && r.Bottom >= mon.Bottom;
    }

    private static Color? SampleTaskbarColor(Win32Native.RECT start)
    {
        // Plain taskbar just left of the button (centered taskbar), otherwise the gap just right of it.
        int x = start.Left - 3 >= 0 ? start.Left - 3 : start.Right + 2;
        int y = start.Top + 2;
        var dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            uint px = GetPixel(dc, x, y);
            if (px == 0xFFFFFFFF) return null;
            return Color.FromRgb((byte)(px & 0xFF), (byte)((px >> 8) & 0xFF), (byte)((px >> 16) & 0xFF));
        }
        finally { ReleaseDC(0, dc); }
    }

    private static Brush Lighten(Brush current, bool hover)
    {
        if (current is not SolidColorBrush b) return current;
        var c = b.Color;
        int d = hover ? 24 : -24;
        byte f(byte v) => (byte)Math.Clamp(v + d, 0, 255);
        return new SolidColorBrush(Color.FromRgb(f(c.R), f(c.G), f(c.B)));
    }

    private static ImageSource? LoadIcon()
    {
        try
        {
            using var s = typeof(StartButtonOverlay).Assembly.GetManifestResourceStream("RaycastPersonal.app.ico");
            if (s == null) return null;
            var dec = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return dec.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 64)).First();
        }
        catch { return null; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint h, int i, nint v);
}
