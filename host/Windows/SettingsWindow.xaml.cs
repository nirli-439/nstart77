using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RaycastPersonal.Windows;

public partial class SettingsWindow : Window
{
    private readonly BridgeDispatcher _dispatcher;
    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private bool _isInitialized;
    private bool _webViewReady;
    private bool _needsReload;
    private string? _pendingTab;
    private readonly DispatcherTimer _loadingWatchdog = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly System.Diagnostics.Stopwatch _loadingTime = new();
    private readonly object _traceLock = new();

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public SettingsWindow(BridgeDispatcher dispatcher, DatabaseService db, CoreWebView2Environment env)
    {
        InitializeComponent();
        _dispatcher = dispatcher;
        _db = db;
        _env = env;
        _dispatcher.SettingsReady += RevealWebView;
        _dispatcher.SettingsLoading += ReportProgress;
        LoadingOverlay.BeginProgress("Opening Settings…");
        _loadingWatchdog.Tick += (_, _) =>
        {
            if (_webViewReady) return;
            LoadingOverlay.Status = "Still loading Settings. You can retry below.";
            RetrySettingsButton.Visibility = Visibility.Visible;
        };

        Loaded += OnLoaded;
        WebViewLifecycle.UnloadWhenIdle(this, UnloadWebView);
        Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
            _loadingWatchdog.Stop();
            MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: true);
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isInitialized) return;
        _isInitialized = true;
        ShowLoadingOverlay("Starting Settings browser…");
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
            ReportProgress(10, "Starting Settings browser…");
            // Give the native loader a frame before expensive browser setup begins.
            await Dispatcher.Yield(DispatcherPriority.Render);
            await WebView.EnsureCoreWebView2Async(_env);
            ReportProgress(35, "Browser ready. Loading Settings page…");
            MainWindow.ConfigureWebView(WebView.CoreWebView2, _db, _dispatcher);
            WebView.CoreWebView2.NavigationStarting += (_, _) =>
            {
                if (_webViewReady) ShowLoadingOverlay("Reloading Settings…");
                ReportProgress(40, "Loading Settings page…");
            };
            WebView.CoreWebView2.DOMContentLoaded += (_, _) => ReportProgress(60, "Loading Settings interface…");
            MainWindow.AttachWebViewRecovery(
            WebView.CoreWebView2,
            _db,
            "SettingsWindow",
            () => MainWindow.GetAppUrl($"/settings{(string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}")}"),
            onNavigationCompleted: ok =>
            {
                if (!ok) ShowLoadingOverlay("Retrying preferences...");
            },
            onProcessFailed: () =>
            {
                _needsReload = true;
                ShowLoadingOverlay("Recovering preferences...");
            },
            onReloaded: () => _needsReload = false,
            onBrowserExited: () =>
            {
                UnloadWebView();
                if (IsVisible) OnLoaded(this, new RoutedEventArgs());
            });
            var tabQuery = string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}";
            WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/settings{tabQuery}"));
        }
        catch (Exception ex)
        {
            _isInitialized = false;
            _loadingWatchdog.Stop();
            ReportProgress(LoadingOverlay.ProgressPercentage ?? 0, $"Could not start Settings: {ex.Message}");
            RetrySettingsButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Frees the page and its renderer; the next OpenTab (or the caller) loads it again.</summary>
    private void UnloadWebView()
    {
        if (!_isInitialized) return;
        _isInitialized = false;
        _webViewReady = false;
        _needsReload = false;
        _loadingWatchdog.Stop();
        WebView = WebViewLifecycle.Replace(WebView, new Microsoft.Web.WebView2.Wpf.WebView2CompositionControl());
    }

    private void ShowLoadingOverlay(string text)
    {
        _webViewReady = false;
        _loadingTime.Restart();
        MainWindow.ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
        LoadingOverlay.BeginProgress(text);
        RetrySettingsButton.Visibility = Visibility.Collapsed;
        _loadingWatchdog.Start();
    }

    private void ReportProgress(int percent, string stage)
    {
        if (_webViewReady) return;
        if (percent < (LoadingOverlay.ProgressPercentage ?? 0)) return;
        LoadingOverlay.SetProgress(percent, stage);
        if (!Environment.GetCommandLineArgs().Contains("--debug-startup")) return;
        var line = $"[{DateTimeOffset.Now:O}] {_loadingTime.ElapsedMilliseconds} ms | {LoadingOverlay.ProgressPercentage}% | {stage}{Environment.NewLine}";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (_traceLock) System.IO.File.AppendAllText(System.IO.Path.Combine(_db.DataDirectory, "settings-startup.log"), line);
            }
            catch { }
        });
    }

    private void RevealWebView()
    {
        if (_webViewReady) return;
        // The frontend signals after saved settings are rendered. NavigationCompleted
        // can happen before its lazy-loaded route has even finished downloading.
        ReportProgress(100, "Settings ready");
        _webViewReady = true;
        _loadingWatchdog.Stop();
        RetrySettingsButton.Visibility = Visibility.Collapsed;
        WebView.Visibility = Visibility.Visible;
        LoadingOverlay.FadeOut();
    }

    public void OpenTab(string? tab = null)
    {
        _pendingTab = tab;
        if (_webViewReady && !IsVisible)
        {
            ShowLoadingOverlay("Restoring Settings…");
            ReportProgress(90, "Restoring Settings…");
        }
        if (!_webViewReady) _loadingWatchdog.Start();
        MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        if (!_isInitialized && IsLoaded) OnLoaded(this, new RoutedEventArgs()); // unloaded while hidden
        if (WebView.CoreWebView2 != null)
        {
            var src = WebView.CoreWebView2.Source ?? "";
            if (_needsReload || string.IsNullOrEmpty(src) || src == "about:blank")
            {
                _needsReload = false;
                ShowLoadingOverlay("Loading preferences...");
                var q = string.IsNullOrEmpty(tab) ? "" : $"?tab={Uri.EscapeDataString(tab)}";
                WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/settings{q}"));
            }
            else if (!string.IsNullOrEmpty(tab))
            {
                SendEvent("settings:tab", new { tab });
            }
            SendEvent("settings:resume", new { });
            WebView.InvalidateVisual();
        }
    }

    private void RetrySettings_Click(object sender, RoutedEventArgs e)
    {
        if (WebView.CoreWebView2 == null)
        {
            _isInitialized = false;
            OnLoaded(this, new RoutedEventArgs());
            return;
        }
        ShowLoadingOverlay("Retrying Settings…");
        var q = string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}";
        WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/settings{q}"));
    }

    public void SendEvent(string eventName, object? payload)
    {
        if (WebView.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }
}
