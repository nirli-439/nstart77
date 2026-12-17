using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;

namespace RaycastPersonal.Windows;

public partial class MainWindow : Window
{
    private readonly BridgeDispatcher _dispatcher;
    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private bool _isInitialized;
    private bool _webViewReady;
    private bool _needsReload;
    private bool _isPrewarming;
    private bool _suppressDeactivateHide;
    private DateTime _lastShownUtc = DateTime.MinValue;

    public bool IsPrewarmed { get; private set; }
    public bool IsPrewarming => _isPrewarming;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public MainWindow(BridgeDispatcher dispatcher, DatabaseService db, CoreWebView2Environment env)
    {
        InitializeComponent();
        _dispatcher = dispatcher;
        _db = db;
        _env = env;

        Loaded += OnLoaded;
        Deactivated += (_, _) =>
        {
            if (_isPrewarming || _suppressDeactivateHide || !IsVisible) return;
            if ((DateTime.UtcNow - _lastShownUtc).TotalMilliseconds < 600) return;
            HideLauncher();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isInitialized) return;
        _isInitialized = true;

        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
        await InitWebViewAsync();
    }

    private async Task InitWebViewAsync()
    {
        await WebView.EnsureCoreWebView2Async(_env);
        LoadingOverlay.Status = "Loading interface...";
        ConfigureWebView(WebView.CoreWebView2, _db, _dispatcher);
        AttachWebViewRecovery(
            WebView.CoreWebView2,
            _db,
            "MainWindow",
            () => GetAppUrl("/"),
            onNavigationCompleted: ok =>
            {
                if (ok) RevealWebView();
                else ShowLoadingOverlay("Retrying interface...");
            },
            onProcessFailed: () =>
            {
                _needsReload = true;
                ShowLoadingOverlay("Recovering interface...");
            },
            onReloaded: () => _needsReload = false,
            onBrowserExited: RecreateWebView);
        WebView.CoreWebView2.Navigate(GetAppUrl("/"));
    }

    private bool _recreating;

    /// <summary>The WebView2 browser process died: start over with a new control, or the launcher stays dead until restart.</summary>
    private async void RecreateWebView()
    {
        if (_recreating) return;
        _recreating = true;
        try
        {
            ShowLoadingOverlay("Recovering interface...");
            await Task.Delay(500);
            WebView = WebViewLifecycle.Replace(WebView, new Microsoft.Web.WebView2.Wpf.WebView2());
            ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
            _needsReload = false;
            await InitWebViewAsync();
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(Path.Combine(_db.DataDirectory, "error.log"), $"[{DateTime.Now:O}] MainWindow WebView2 recovery failed: {ex.Message}\n"); } catch { }
        }
        finally { _recreating = false; }
    }

    private void ShowLoadingOverlay(string text)
    {
        _webViewReady = false;
        ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
        LoadingOverlay.ShowSplash(text);
    }

    /// <summary>Theme the native splash + window/WebView2 background from saved settings (no WebView2 needed).</summary>
    internal static void ApplySplashAppearance(Window window, Microsoft.Web.WebView2.Wpf.IWebView2 webView, SplashOverlay overlay, DatabaseService db)
    {
        try
        {
            var look = SplashThemeResolver.Resolve(db);
            overlay.ApplyAppearance(look);
            window.Background = new System.Windows.Media.SolidColorBrush(look.Background);
            if (webView.CoreWebView2 == null)
                webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(look.Background.R, look.Background.G, look.Background.B);
        }
        catch { }
    }

    private async void RevealWebView()
    {
        if (_webViewReady) return;
        try
        {
            if (WebView.CoreWebView2 != null)
                await WebView.CoreWebView2.ExecuteScriptAsync("new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))");
            await Task.Delay(80);
        }
        catch { }
        if (_webViewReady) return;
        _webViewReady = true;
        WebView.Visibility = Visibility.Visible;
        LoadingOverlay.FadeOut();
        if (IsVisible && !_isPrewarming) WebView.Focus();
    }

    public void PrewarmOffscreen()
    {
        if (IsVisible || IsPrewarmed) return;
        _isPrewarming = true;
        ShowActivated = false;
        Opacity = 0;
        Left = -32000;
        Top = -32000;
        Show();
    }

    public void CompletePrewarm()
    {
        IsPrewarmed = true;
        if (!_isPrewarming) return;
        _isPrewarming = false;
        Hide();
        Opacity = 1;
        ShowActivated = true;
    }

    /// <summary>
    /// The UI is served from virtual hosts ending in .local, which Chromium first tries to resolve on the network
    /// (about 2 s per page load). Mapping them to loopback skips the lookup; requests are still answered from disk.
    /// The names stay as they are because saved web data (search history, recent emojis) belongs to them.
    /// </summary>
    internal static CoreWebView2EnvironmentOptions CreateWebViewOptions() => new(
        "--host-resolver-rules=\"MAP app.local 127.0.0.1, MAP icons.local 127.0.0.1, MAP clipboard.local 127.0.0.1, MAP captures.local 127.0.0.1\"");

    internal static void SetWebViewMemoryTarget(CoreWebView2? core, bool low)
    {
        if (core == null) return;
        try
        {
            // Keep Normal memory target so WebView2 never suspends its compositor surface into a blank gray box.
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch { }
    }

    public static string GetAppUrl(string hashRoute)
    {
        var indexPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html");
        var ver = File.Exists(indexPath) ? File.GetLastWriteTimeUtc(indexPath).Ticks.ToString() : "1";
        return $"https://app.local/index.html?v={ver}#{hashRoute}";
    }

    public static void ConfigureWebView(CoreWebView2 core, DatabaseService db, BridgeDispatcher dispatcher)
    {
        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Directory.CreateDirectory(wwwroot);

        core.SetVirtualHostNameToFolderMapping("app.local", wwwroot, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping("icons.local", db.IconsDirectory, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping("clipboard.local", db.ClipboardDirectory, CoreWebView2HostResourceAccessKind.Allow);
        var capturesDir = Path.Combine(db.DataDirectory, "captures");
        Directory.CreateDirectory(capturesDir);
        core.SetVirtualHostNameToFolderMapping("captures.local", capturesDir, CoreWebView2HostResourceAccessKind.Allow);

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        core.WebMessageReceived += async (_, args) =>
        {
            try
            {
                var resp = await dispatcher.HandleMessageAsync(args.WebMessageAsJson);
                core.PostWebMessageAsJson(resp);
            }
            catch (Exception ex)
            {
                try
                {
                    using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                    if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var errJson = JsonSerializer.Serialize(new { id = idEl.GetString(), error = new { message = ex.Message } });
                        core.PostWebMessageAsJson(errJson);
                    }
                }
                catch { }
            }
        };
    }

    internal static void AttachWebViewRecovery(
        CoreWebView2 core,
        DatabaseService db,
        string windowName,
        Func<string> getUrl,
        Action<bool>? onNavigationCompleted = null,
        Action? onProcessFailed = null,
        Action? onReloaded = null,
        Action? onBrowserExited = null)
    {
        core.NavigationCompleted += (_, args) =>
        {
            bool ok = args.IsSuccess || args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled;
            if (!ok)
            {
                try
                {
                    File.AppendAllText(Path.Combine(db.DataDirectory, "error.log"),
                        $"[{DateTime.Now:O}] {windowName} NavigationCompleted failed: {args.WebErrorStatus}\n");
                }
                catch { }
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
                {
                    await Task.Delay(500);
                    try
                    {
                        core.Navigate(getUrl());
                        onReloaded?.Invoke();
                    }
                    catch { }
                });
            }
            onNavigationCompleted?.Invoke(ok);
        };
        core.ProcessFailed += (_, args) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(db.DataDirectory, "error.log"),
                    $"[{DateTime.Now:O}] {windowName} WebView2 ProcessFailed: {args.ProcessFailedKind} ({args.Reason})\n");
            }
            catch { }
            if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                // This control is closed for good; navigating it again can never work.
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => onBrowserExited?.Invoke());
                return;
            }
            // GPU and utility processes restart by themselves: reloading would only flash the UI and lose its state.
            if (args.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                or CoreWebView2ProcessFailedKind.FrameRenderProcessExited)) return;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                onProcessFailed?.Invoke();
                await Task.Delay(250);
                try
                {
                    core.Navigate(getUrl());
                    onReloaded?.Invoke();
                }
                catch { }
            });
        };
    }

    public void ShowLauncher(string? route = null)
    {
        _isPrewarming = false;
        Opacity = 1;
        ShowActivated = true;
        _lastShownUtc = DateTime.UtcNow;
        SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
        if (WebView.CoreWebView2 != null)
        {
            var src = WebView.CoreWebView2.Source ?? "";
            if (_needsReload || string.IsNullOrEmpty(src) || src == "about:blank")
            {
                _needsReload = false;
                ShowLoadingOverlay("Reloading interface...");
                WebView.CoreWebView2.Navigate(GetAppUrl("/"));
            }
            WebView.InvalidateVisual();
        }
        PositionOnMonitor();
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        Win32Native.ForceForeground(hwnd);
        WebView.Focus();
        SendEvent("window:shown", new { route });
    }

    public void HideLauncher()
    {
        if (!IsVisible) return;
        Hide();
        SendEvent("window:hidden", null);
        SetWebViewMemoryTarget(WebView.CoreWebView2, low: true);
    }

    public void SetLauncherHeight(double height)
    {
        // Min is below the smallest compact bar (2px border + 50px search bar) so it is never padded.
        var clamped = Math.Clamp(height, 48, 620);
        if (Math.Abs(Height - clamped) > 0.5)
            Height = clamped;
    }

    public void SetSuppressDeactivate(bool suppress) => _suppressDeactivateHide = suppress;

    public void SendEvent(string eventName, object? payload)
    {
        try
        {
            if (WebView.CoreWebView2 == null) return;
            var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
            WebView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch { }
    }

    private void PositionOnMonitor()
    {
        var useActiveMonitor = (_db.GetSetting("showOnActiveMonitor") ?? "true") == "true";
        Screen screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        if (useActiveMonitor && Win32Native.GetCursorPos(out var pt))
        {
            screen = Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
        }

        // Convert physical pixels to WPF DIPs
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double waLeft = screen.WorkingArea.Left * scaleX;
        double waTop = screen.WorkingArea.Top * scaleY;
        double waWidth = screen.WorkingArea.Width * scaleX;
        double waHeight = screen.WorkingArea.Height * scaleY;

        Left = waLeft + (waWidth - Width) / 2.0;
        Top = waTop + Math.Max(48, waHeight * 0.17);
    }
}
