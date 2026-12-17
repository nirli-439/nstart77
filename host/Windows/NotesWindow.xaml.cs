using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Models;
using RaycastPersonal.Services;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace RaycastPersonal.Windows;

public partial class NotesWindow : Window
{
    private readonly BridgeDispatcher _dispatcher;
    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private bool _isInitialized;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public NotesWindow(BridgeDispatcher dispatcher, DatabaseService db, CoreWebView2Environment env)
    {
        InitializeComponent();
        _dispatcher = dispatcher;
        _db = db;
        _env = env;

        Topmost = (_db.GetSetting("notesAlwaysOnTop") ?? "true") == "true";
        if (double.TryParse(_db.GetSetting("notesOpacity"), System.Globalization.CultureInfo.InvariantCulture, out var op))
            Opacity = Math.Clamp(op, 0.4, 1.0);

        Loaded += OnLoaded;
        WebViewLifecycle.UnloadWhenIdle(this, UnloadWebView);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_isInitialized && IsLoaded) OnLoaded(this, new RoutedEventArgs()); // unloaded while hidden
        };
        Closing += (s, e) =>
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
        MainWindow.AttachWebViewRecovery(WebView.CoreWebView2, _db, "NotesWindow", () => MainWindow.GetAppUrl("/notes"),
            onBrowserExited: () =>
            {
                UnloadWebView();
                if (IsVisible) OnLoaded(this, new RoutedEventArgs());
            });
        WebView.CoreWebView2.Navigate(MainWindow.GetAppUrl("/notes"));
    }

    private void UnloadWebView()
    {
        if (!_isInitialized) return;
        _isInitialized = false;
        WebView = WebViewLifecycle.Replace(WebView, new Microsoft.Web.WebView2.Wpf.WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x22)
        });
    }

    public void Toggle(long? noteId = null)
    {
        if (noteId.HasValue)
        {
            MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
            Show();
            Activate();
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
            SendEvent("notes:select", new { id = noteId.Value });
            return;
        }
        if (IsVisible)
        {
            Hide();
            MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: true);
        }
        else
        {
            MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: false);
            Show();
            Activate();
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.ApplyWindowDwmStyle(hwnd, dark: true);
        }
    }

    public void SendEvent(string eventName, object? payload)
    {
        if (WebView.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new BridgeEvent { Event = eventName, Payload = payload }, JsonOpts);
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        MainWindow.SetWebViewMemoryTarget(WebView.CoreWebView2, low: true);
    }
}
