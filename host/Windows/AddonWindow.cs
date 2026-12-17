using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace RaycastPersonal.Windows;

/// <summary>
/// A standalone add-on app window (Task Manager, Clipboard Manager): the web UI at #/addon/&lt;id&gt; in its own
/// resizable window with its own taskbar identity (AppUserModelID + relaunch command), so it shows and pins as a
/// separate app even though it lives in nstart77.exe. Closing hides it; the WebView stays warm.
/// </summary>
public sealed class AddonWindow : Window
{
    private readonly BridgeDispatcher _dispatcher;
    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private WebView2 _web = new();
    private bool _initialized;
    private bool _popup;          // opened by a hotkey takeover: hide when it loses focus
    private readonly string _boundsKey;

    public string AddonId { get; }
    /// <summary>Hide on Escape / when focus is lost while in popup mode.</summary>
    public bool PopupWhenHotkey { get; init; }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public AddonWindow(string addonId, string title, double width, double height, BridgeDispatcher dispatcher, DatabaseService db, CoreWebView2Environment env)
    {
        AddonId = addonId;
        _dispatcher = dispatcher;
        _db = db;
        _env = env;
        _boundsKey = $"addon.{addonId}.bounds";

        Title = title;
        Width = width;
        Height = height;
        MinWidth = 420;
        MinHeight = 320;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x1E, 0x22));
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x22);
        Content = new System.Windows.Controls.Grid { Children = { _web } };
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (ico != null)
                    Icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
        }
        catch { }

        RestoreBounds();

        // Separate taskbar button / pin target for this add-on.
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        try
        {
            var exe = Environment.ProcessPath ?? "";
            TaskbarIdentity.Apply(hwnd, $"nstart77.addon.{addonId}", $"\"{exe}\" --addon {addonId}", exe + ",0", title);
        }
        catch { }

        Loaded += OnLoaded;
        // The clipboard window is a hotkey popup that has to appear instantly, so it stays warm.
        WebViewLifecycle.UnloadWhenIdle(this, () => { if (!PopupWhenHotkey) UnloadWebView(); });
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_initialized && IsLoaded) OnLoaded(this, new RoutedEventArgs()); // unloaded while hidden
        };
        Closing += (_, e) =>
        {
            e.Cancel = true;
            HideWindow();
        };
        Deactivated += (_, _) =>
        {
            if (_popup && IsVisible) HideWindow();
        };
        PreviewKeyDown += (_, e) =>
        {
            // The page handles Escape first (closing menus / clearing search) and asks us to hide via addon.hide.
            if (e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) { e.Handled = true; HideWindow(); }
        };
        LocationChanged += (_, _) => SaveBoundsSoon();
        SizeChanged += (_, _) => SaveBoundsSoon();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        Win32Native.ApplyWindowDwmStyle(new WindowInteropHelper(this).Handle, dark: true);
        await _web.EnsureCoreWebView2Async(_env);
        MainWindow.ConfigureWebView(_web.CoreWebView2, _db, _dispatcher);
        MainWindow.AttachWebViewRecovery(_web.CoreWebView2, _db, "AddonWindow:" + AddonId, () => MainWindow.GetAppUrl("/addon/" + AddonId),
            onBrowserExited: () =>
            {
                UnloadWebView();
                if (IsVisible) OnLoaded(this, new RoutedEventArgs());
            });
        _web.CoreWebView2.Navigate(MainWindow.GetAppUrl("/addon/" + AddonId));
    }

    private void UnloadWebView()
    {
        if (!_initialized) return;
        _initialized = false;
        _web = WebViewLifecycle.Replace(_web, new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x22) });
    }

    /// <summary>Shows and focuses the window. popup = opened by a hotkey takeover (hides again on focus loss).</summary>
    public void ShowWindow(bool popup = false)
    {
        _popup = popup && PopupWhenHotkey;
        MainWindow.SetWebViewMemoryTarget(_web.CoreWebView2, low: false);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ForceForeground(hwnd);
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        SendEvent("addon:shown", new { id = AddonId, popup = _popup });
    }

    public void Toggle(bool popup = false)
    {
        if (IsVisible && IsActive) HideWindow();
        else ShowWindow(popup);
    }

    public void HideWindow()
    {
        _popup = false;
        Hide();
        MainWindow.SetWebViewMemoryTarget(_web.CoreWebView2, low: true);
    }

    public void SendEvent(string eventName, object? payload)
    {
        if (_web.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
        try { _web.CoreWebView2.PostWebMessageAsJson(json); } catch { }
    }

    private System.Windows.Threading.DispatcherTimer? _saveTimer;

    private void SaveBoundsSoon()
    {
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        _saveTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Stop();
        _saveTimer.Tick -= SaveTick;
        _saveTimer.Tick += SaveTick;
        _saveTimer.Start();
    }

    private void SaveTick(object? s, EventArgs e)
    {
        _saveTimer?.Stop();
        try
        {
            var v = FormattableString.Invariant($"{Left:0},{Top:0},{Width:0},{Height:0}");
            _db.SetSetting(_boundsKey, v);
        }
        catch { }
    }

    private void RestoreBounds()
    {
        try
        {
            var raw = _db.GetSetting(_boundsKey);
            if (string.IsNullOrWhiteSpace(raw)) return;
            var parts = raw.Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (parts.Length != 4) return;
            var (l, t, w, h) = (parts[0], parts[1], parts[2], parts[3]);
            // Only restore when it is still on a visible screen.
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!vs.IntersectsWith(new Rect(l, t, Math.Max(w, 100), Math.Max(h, 100)))) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l; Top = t;
            Width = Math.Max(MinWidth, w); Height = Math.Max(MinHeight, h);
        }
        catch { }
    }
}

/// <summary>Per-window taskbar identity: its own button group, and pinning relaunches "nstart77.exe --addon id".</summary>
internal static class TaskbarIdentity
{
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint count);
        int GetAt(uint index, out PropertyKey key);
        int GetValue(ref PropertyKey key, out PropVariant value);
        int SetValue(ref PropertyKey key, ref PropVariant value);
        int Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
        public PropertyKey(Guid f, uint p) { FormatId = f; PropertyId = p; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public nint p;
        public nint p2;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint hwnd, ref Guid riid, out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    private static readonly Guid AppUserModelFmt = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    public static void Apply(nint hwnd, string appId, string relaunchCommand, string iconResource, string displayName)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return;
        try
        {
            Set(store, 2, relaunchCommand);   // PKEY_AppUserModel_RelaunchCommand
            Set(store, 3, iconResource);      // PKEY_AppUserModel_RelaunchIconResource
            Set(store, 4, displayName);       // PKEY_AppUserModel_RelaunchDisplayNameResource
            Set(store, 5, appId);             // PKEY_AppUserModel_ID (last)
            store.Commit();
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static void Set(IPropertyStore store, uint pid, string value)
    {
        var key = new PropertyKey(AppUserModelFmt, pid);
        var pv = new PropVariant { vt = 31 /* VT_LPWSTR */, p = Marshal.StringToCoTaskMemUni(value) };
        try { store.SetValue(ref key, ref pv); }
        finally { PropVariantClear(ref pv); }
    }
}
