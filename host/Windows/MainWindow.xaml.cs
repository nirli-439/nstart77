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
        try { await InitWebViewAsync(); }
        catch (Exception ex) { LogError("init", ex); RecreateWebView(); }
    }

    private void LogError(string what, Exception ex)
    {
        try { File.AppendAllText(Path.Combine(_db.DataDirectory, "error.log"), $"[{DateTime.Now:O}] MainWindow WebView2 {what} failed: {ex.Message}\n"); } catch { }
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
    private int _recoveries;

    /// <summary>The WebView2 browser process died: start over with a new control, or the launcher stays dead until restart.</summary>
    private async void RecreateWebView()
    {
        if (_recreating) return;
        _recreating = true;
        try
        {
            ShowLoadingOverlay("Recovering interface...");
            // Back off when recovery keeps failing, instead of spinning.
            await Task.Delay(Math.Min(30_000, 500 * (1 << Math.Min(6, _recoveries++))));
            WebView = WebViewLifecycle.Replace(WebView, new Microsoft.Web.WebView2.Wpf.WebView2());
            ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
            _needsReload = false;
            await InitWebViewAsync();
        }
        catch (Exception ex)
        {
            LogError("recovery", ex);
            _recreating = false;
            if (_recoveries < 8) RecreateWebView();
            return;
        }
        _recreating = false;
    }

    private void ShowLoadingOverlay(string text)
    {
        _webViewReady = false;
        // The WebView is a native child window drawn above all WPF content: hide it so the splash shows instead of an empty frame.
        WebView.Visibility = Visibility.Hidden;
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
        _recoveries = 0;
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

    public async void CompletePrewarm()
    {
        IsPrewarmed = true;
        if (!_isPrewarming) return;
        // Hide only after the page has really been drawn once. Hiding earlier left the first paint (and the GPU
        // surface setup) to the first time the launcher opens, which then stalled for ~0.7 s.
        try
        {
            for (int i = 0; i < 60 && !_webViewReady && _isPrewarming; i++) await Task.Delay(50);
            if (_isPrewarming && WebView.CoreWebView2 != null)
                await WebView.CoreWebView2.ExecuteScriptAsync("new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(r, 0))))");
            await Task.Delay(120);
        }
        catch { }
        if (!_isPrewarming) return; // opened in the meantime: ShowLauncher took over
        _isPrewarming = false;
        Hide();
        Opacity = 1;
        ShowActivated = true;
    }

    /// <summary>
    /// The UI is served from virtual hosts ending in .local, which Chromium first tries to resolve on the network
    /// (about 2 s per page load). ~NOTFOUND fails that lookup at once, exactly like the slow lookup eventually did,
    /// and WebView2 answers the requests from disk. (Mapping them to 127.0.0.1 instead let Chromium open real
    /// connections to the local machine, which could stall the first load for ~20 s.)
    /// The names stay as they are because saved web data (search history, recent emojis) belongs to them.
    /// </summary>
    internal static CoreWebView2EnvironmentOptions CreateWebViewOptions() => new(
        "--host-resolver-rules=\"MAP app.local ~NOTFOUND, MAP icons.local ~NOTFOUND, MAP clipboard.local ~NOTFOUND, MAP captures.local ~NOTFOUND\"");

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
        // The UI itself must map, or nothing can load. The data folders are best effort: a folder that cannot be
        // created (or vanished) only costs its images, never the whole window.
        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Directory.CreateDirectory(wwwroot);
        core.SetVirtualHostNameToFolderMapping("app.local", wwwroot, CoreWebView2HostResourceAccessKind.Allow);
        foreach (var (host, dir) in new[]
        {
            ("icons.local", db.IconsDirectory),
            ("clipboard.local", db.ClipboardDirectory),
            ("captures.local", Path.Combine(db.DataDirectory, "captures")),
        })
        {
            try
            {
                Directory.CreateDirectory(dir);
                core.SetVirtualHostNameToFolderMapping(host, dir, CoreWebView2HostResourceAccessKind.Allow);
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(db.DataDirectory, "error.log"), $"[{DateTime.Now:O}] Mapping {host} failed: {ex.Message}\n"); } catch { }
            }
        }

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

    /// <summary>Bottom edge (DIPs) the launcher keeps when opened from Start, so growing results stay above the taskbar.</summary>
    private double? _startAnchorBottom;
    private double _startAnchorTop;

    public void ShowLauncher(string? route = null, bool atStart = false)
    {
        _openAtStart = atStart;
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
        if (App.IsIsolated)
        {
            // Test instance: render off-screen and never take focus from the person at the keyboard.
            ShowActivated = false;
            Left = Top = -32000;
            Show();
            SendEvent("window:shown", new { route });
            _ = CheckHealthAfterShowAsync();
            return;
        }
        PositionOnMonitor(atStart);
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        Win32Native.ForceForeground(hwnd);
        WebView.Focus();
        SendEvent("window:shown", new { route });
        _ = CheckHealthAfterShowAsync();
    }

    private bool _checkingHealth;

    private static async Task<bool> KillRendererAsync(CoreWebView2 core)
    {
        try
        {
            foreach (var info in await core.Environment.GetProcessExtendedInfosAsync())
            {
                if (info.ProcessInfo.Kind != CoreWebView2ProcessKind.Renderer) continue;
                if (!info.AssociatedFrameInfos.Any(f => f.FrameId == core.FrameId)) continue;
                using var renderer = System.Diagnostics.Process.GetProcessById(info.ProcessInfo.ProcessId);
                renderer.Kill();
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Every time the launcher opens: if the page does not answer, or has nothing in it, reload it (and rebuild the
    /// WebView if reloading does not help) instead of leaving an empty frame on screen.
    /// </summary>
    private async Task CheckHealthAfterShowAsync()
    {
        if (_checkingHealth || _recreating) return;
        _checkingHealth = true;
        try
        {
            await Task.Delay(1500);
            if (!IsVisible || _recreating) return;
            if (!_webViewReady)
            {
                if (WebView.CoreWebView2 == null || (DateTime.UtcNow - _lastShownUtc).TotalSeconds < 1) return;
                // Still loading after the launcher has been open for 1.5 s: give it 8 s more, then start over.
                await Task.Delay(8000);
                if (IsVisible && !_webViewReady && !_recreating) { LogError("load (stuck)", new TimeoutException("page never painted")); RecreateWebView(); }
                return;
            }
            var core = WebView.CoreWebView2;
            if (core == null) { RecreateWebView(); return; }
            var probe = core.ExecuteScriptAsync("document.getElementById('root')?.childElementCount ?? 0");
            var done = await Task.WhenAny(probe, Task.Delay(3000));
            bool healthy = done == probe && probe.Status == TaskStatus.RanToCompletion && probe.Result.Trim('"') is not ("0" or "null");
            if (healthy || !IsVisible) return;
            LogError("health check", new InvalidOperationException(done == probe ? "empty page" : "page not responding"));
            ShowLoadingOverlay("Reloading interface...");
            if (done == probe) { core.Navigate(GetAppUrl("/")); return; }
            // A frozen page keeps its renderer busy, so navigating it never completes. End that renderer: WebView2
            // reports RenderProcessExited and the recovery handler loads the page again in a fresh one.
            if (!await KillRendererAsync(core)) RecreateWebView();
        }
        catch (Exception ex) { LogError("health check", ex); }
        finally { _checkingHealth = false; }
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
        {
            if (_startAnchorBottom is { } bottom)
            {
                // Start position: keep the search bar where it opened; only move up when results would reach the taskbar.
                var top = Math.Min(_startAnchorTop, bottom - clamped);
                if (clamped > Height) { Top = top; Height = clamped; }
                else { Height = clamped; Top = top; }
            }
            else Height = clamped;
        }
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

    private bool _openAtStart;

    private void PositionOnMonitor(bool atStart = false)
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

        _startAnchorBottom = null;
        if (atStart)
        {
            PositionAtStart(screen, scaleX, scaleY);
            return;
        }
        Left = waLeft + (waWidth - Width) / 2.0;
        Top = waTop + Math.Max(48, waHeight * 0.17);
    }

    /// <summary>Where the Windows Start menu opens: next to the taskbar, centered or at the start of it like the icons.</summary>
    private void PositionAtStart(Screen screen, double scaleX, double scaleY)
    {
        const double gap = 12, fullHeight = 475;
        var b = screen.Bounds;
        var wa = screen.WorkingArea;
        double waLeft = wa.Left * scaleX, waTop = wa.Top * scaleY, waRight = wa.Right * scaleX, waBottom = wa.Bottom * scaleY;
        bool centered = true;
        if (RaycastPersonal.Windows.StartButtonOverlay.LastStartButton is { } sb)
        {
            // Follow the real Start button: at the start of the taskbar (Windows 10 style, left-aligned) or centered.
            var sbScreen = Screen.FromPoint(new System.Drawing.Point(sb.Left + sb.Width / 2, sb.Top + sb.Height / 2)).Bounds;
            centered = sb.Left + sb.Width / 2 > sbScreen.Left + sbScreen.Width / 3;
        }
        else try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            centered = key?.GetValue("TaskbarAl") is not int al || al != 0;
        }
        catch { }

        // The taskbar is on whichever edge the working area gives up (auto-hide: assume the bottom).
        bool top = wa.Top > b.Top, left = wa.Left > b.Left, right = wa.Right < b.Right;
        if (left || right)
        {
            Left = left ? waLeft + gap : waRight - Width - gap;
            Top = waTop + gap;
            return;
        }
        Left = centered ? waLeft + (waRight - waLeft - Width) / 2.0 : waLeft + gap;
        if (top)
        {
            Top = waTop + gap;
            return;
        }
        // Bottom taskbar: reserve the full launcher height so the search bar stays put while results come and go.
        _startAnchorBottom = waBottom - gap;
        _startAnchorTop = Math.Max(waTop + gap, waBottom - gap - fullHeight);
        Top = Math.Min(_startAnchorTop, waBottom - gap - Height);
    }
}
