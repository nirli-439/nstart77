using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace RaycastPersonal.Windows;

/// <summary>
/// Borderless desktop widget: not topmost, hidden from the taskbar / Alt+Tab, and pinned to the
/// bottom of the Z-order (it sits on the desktop, under normal app windows). Content is a WebView2
/// page at #/widget?wid=... (frontend/src/apps/WidgetApp.tsx).
/// </summary>
public sealed class DesktopWidgetWindow : Window
{
    private readonly DesktopWidgetManager _manager;
    private readonly DesktopWidgetRecord _rec;
    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private readonly BridgeDispatcher _dispatcher;
    private readonly WebView2 _webView;
    private readonly Border _frame;
    private readonly DispatcherTimer _saveTimer;
    private bool _allowClose;
    private bool _initialized;
    private nint _hwnd;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly nint HWND_BOTTOM = 1;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_APPWINDOW = 0x00040000;
    private const uint WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;
    private const int HTBOTTOMRIGHT = 17;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public nint hwnd;
        public nint hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hWnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hWnd, int idx);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hWnd, int idx, nint val);

    public DesktopWidgetWindow(DesktopWidgetManager manager, DesktopWidgetRecord rec, DatabaseService db, CoreWebView2Environment env, BridgeDispatcher dispatcher)
    {
        _manager = manager;
        _rec = rec;
        _db = db;
        _env = env;
        _dispatcher = dispatcher;

        Title = rec.Kind == "tasks" ? "nstart77 Tasks Widget" : "nstart77 Sticky Note";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = false;
        ShowActivated = false;
        MinWidth = 180;
        MinHeight = 140;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var wa = SystemParameters.WorkArea;
        Width = rec.W > 0 ? rec.W : 260;
        Height = rec.H > 0 ? rec.H : 240;
        // Keep the widget on-screen if the monitor layout changed since it was saved.
        var vLeft = SystemParameters.VirtualScreenLeft;
        var vTop = SystemParameters.VirtualScreenTop;
        var vRight = vLeft + SystemParameters.VirtualScreenWidth;
        var vBottom = vTop + SystemParameters.VirtualScreenHeight;
        Left = rec.X + 40 > vLeft && rec.X < vRight - 40 ? rec.X : wa.Left + 60;
        Top = rec.Y + 20 > vTop && rec.Y < vBottom - 40 ? rec.Y : wa.Top + 60;

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });

        _webView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 30, 30, 34) };
        // Padding leaves a thin native edge around the WebView so WindowChrome resize borders stay grabbable.
        _frame = new Border { Padding = new Thickness(4), Child = _webView };
        Content = _frame;
        ApplyColor(rec.Color);

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (WindowState == WindowState.Normal)
                _manager.UpdateBounds(_rec.Id, Left, Top, ActualWidth, ActualHeight);
        };
        LocationChanged += (_, _) => { _saveTimer.Stop(); _saveTimer.Start(); };
        SizeChanged += (_, _) => { _saveTimer.Stop(); _saveTimer.Start(); };

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Activated += (_, _) => SendToBottom();
        StateChanged += (_, _) => { if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; };
        Closing += (_, e) =>
        {
            // Alt+F4 etc.: just hide for this session; widget layout is untouched.
            if (_allowClose) return;
            e.Cancel = true;
            Hide();
        };
    }

    public void ApplyColor(string color)
    {
        var (r, g, b) = color switch
        {
            "pink" => (0xF9, 0xA8, 0xD4),
            "blue" => (0x93, 0xC5, 0xFD),
            "green" => (0x86, 0xEF, 0xAC),
            "purple" => (0xC4, 0xB5, 0xFD),
            "yellow" => (0xFD, 0xE0, 0x47),
            _ => (0x26, 0x26, 0x2B),
        };
        _frame.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)r, (byte)g, (byte)b));
        Background = _frame.Background;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)ex);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        SendToBottom();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && lParam != 0)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return 0;
    }

    public void SendToBottom()
    {
        if (_hwnd == 0) return;
        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void BeginNativeDrag(bool resize)
    {
        if (_hwnd == 0) return;
        ReleaseCapture();
        SendMessage(_hwnd, WM_NCLBUTTONDOWN, resize ? HTBOTTOMRIGHT : HTCAPTION, 0);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            await _webView.EnsureCoreWebView2Async(_env);
            MainWindow.ConfigureWebView(_webView.CoreWebView2, _db, _dispatcher);
            // Reload after a renderer crash (it can share a renderer with the launcher), instead of staying blank.
            MainWindow.AttachWebViewRecovery(_webView.CoreWebView2, _db, "DesktopWidget", () => MainWindow.GetAppUrl($"/widget?wid={Uri.EscapeDataString(_rec.Id)}"));
            _webView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/widget?wid={Uri.EscapeDataString(_rec.Id)}"));
        }
        catch { }
    }

    public void SendEvent(string eventName, object? payload)
    {
        try
        {
            if (_webView.CoreWebView2 == null) return;
            var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch { }
    }

    public void CloseForReal()
    {
        _allowClose = true;
        try { _saveTimer.Stop(); } catch { }
        try { _webView.Dispose(); } catch { }
        Close();
    }
}
