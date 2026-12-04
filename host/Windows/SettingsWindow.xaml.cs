using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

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

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public SettingsWindow(BridgeDispatcher dispatcher, DatabaseService db, CoreWebView2Environment env)
    {
        InitializeComponent();
        _dispatcher = dispatcher;
        _db = db;
        _env = env;

        Loaded += OnLoaded;
        Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
            MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: true);
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isInitialized) return;
        _isInitialized = true;

        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        MainWindow.ApplySplashAppearance(this, WebView, LoadingOverlay, _db);

        await WebView.EnsureCoreWebView2Async(_env);
        MainWindow.ConfigureWebView(WebView.CoreWebView2, _db, _dispatcher);
        var tabQuery = string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}";
        MainWindow.AttachWebViewRecovery(
            WebView.CoreWebView2,
            _db,
            "SettingsWindow",
            () => MainWindow.GetAppUrl($"/settings{(string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}")}"),
            onNavigationCompleted: ok =>
            {
                if (ok) RevealWebView();
                else ShowLoadingOverlay("Retrying preferences...");
            },
            onProcessFailed: () =>
            {
                _needsReload = true;
                ShowLoadingOverlay("Recovering preferences...");
            },
            onReloaded: () => _needsReload = false);
        WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/settings{tabQuery}"));
    }

    private void ShowLoadingOverlay(string text)
    {
        _webViewReady = false;
        MainWindow.ApplySplashAppearance(this, WebView, LoadingOverlay, _db);
        LoadingOverlay.ShowSplash(text);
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
    }

    public void OpenTab(string? tab = null)
    {
        _pendingTab = tab;
        MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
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
            WebView.InvalidateVisual();
        }
    }

    public void SendEvent(string eventName, object? payload)
    {
        if (WebView.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }
}
