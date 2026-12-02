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

        await WebView.EnsureCoreWebView2Async(_env);
        MainWindow.ConfigureWebView(WebView.CoreWebView2, _db, _dispatcher);
        WebView.CoreWebView2.NavigationCompleted += (_, _) => RevealWebView();
        var tabQuery = string.IsNullOrEmpty(_pendingTab) ? "" : $"?tab={Uri.EscapeDataString(_pendingTab)}";
        WebView.CoreWebView2.ProcessFailed += (_, _) =>
        {
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(250);
                try { WebView.CoreWebView2?.Navigate(MainWindow.GetAppUrl($"/settings{tabQuery}")); } catch { }
            });
        };
        WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl($"/settings{tabQuery}"));

        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            _ = Dispatcher.BeginInvoke(RevealWebView);
        });
    }

    private void RevealWebView()
    {
        if (_webViewReady) return;
        _webViewReady = true;
        WebView.Visibility = Visibility.Visible;
        LoadingOverlay.Visibility = Visibility.Collapsed;
    }

    public void OpenTab(string? tab = null)
    {
        _pendingTab = tab;
        MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        if (WebView.CoreWebView2 != null && !string.IsNullOrEmpty(tab))
        {
            SendEvent("settings:tab", new { tab });
        }
    }

    public void SendEvent(string eventName, object? payload)
    {
        if (WebView.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }
}
