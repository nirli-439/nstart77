using RaycastPersonal.Models;
using RaycastPersonal.Windows;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Forms;

namespace RaycastPersonal.Services;

public sealed class ScreenCaptureService
{
    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private readonly WindowManagerService _windowManager;
    public string CapturesDirectory { get; }

    public ScreenCaptureService(DatabaseService db, ClipboardMonitorService clipboard, WindowManagerService windowManager)
    {
        _db = db;
        _clipboard = clipboard;
        _windowManager = windowManager;
        CapturesDirectory = Path.Combine(_db.DataDirectory, "captures");
        Directory.CreateDirectory(CapturesDirectory);
    }

    public CaptureResultDto CaptureFullScreen()
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? SystemInformation.VirtualScreen;
        return CaptureRectAndShowPreview(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
    }

    public CaptureResultDto? CaptureActiveWindow()
    {
        var hwnd = _windowManager.LastTargetWindow;
        if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return CaptureFullScreen();
        if (!Win32Native.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
            return CaptureFullScreen();

        return CaptureRectAndShowPreview(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    public Task<CaptureResultDto?> CaptureAreaAsync()
    {
        var tcs = new TaskCompletionSource<CaptureResultDto?>();
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var overlay = new RegionCaptureOverlay();
            overlay.RegionSelected += (x, y, w, h) =>
            {
                var res = CaptureRectAndShowPreview(x, y, w, h);
                tcs.TrySetResult(res);
            };
            overlay.Cancelled += () => tcs.TrySetResult(null);
            overlay.Show();
            overlay.Activate();
        });
        return tcs.Task;
    }

    private CaptureResultDto CaptureRectAndShowPreview(int x, int y, int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        var fileName = $"shot_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var fullPath = Path.Combine(CapturesDirectory, fileName);

        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);
            bmp.Save(fullPath, ImageFormat.Png);
        }

        var dto = new CaptureResultDto
        {
            FileName = fileName,
            Path = fullPath,
            PreviewUrl = $"https://captures.local/{Uri.EscapeDataString(fileName)}",
            Width = w,
            Height = h,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        var showHud = (_db.GetSetting("captureShowHud") ?? "true") == "true";
        if (showHud)
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var hud = new CapturePreviewWindow(fullPath, w, h, _clipboard);
                hud.Show();
            });
        }
        else
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bi.StreamSource = stream;
                    bi.EndInit();
                    bi.Freeze();
                    System.Windows.Clipboard.SetImage(bi);
                }
                catch { }
            });
        }

        return dto;
    }

    public List<CaptureResultDto> ListCaptures()
    {
        var list = new List<CaptureResultDto>();
        if (Directory.Exists(CapturesDirectory))
        {
            foreach (var f in Directory.EnumerateFiles(CapturesDirectory, "*.png").OrderByDescending(File.GetLastWriteTimeUtc).Take(40))
            {
                var fi = new FileInfo(f);
                list.Add(new CaptureResultDto
                {
                    FileName = fi.Name,
                    Path = fi.FullName,
                    PreviewUrl = $"https://captures.local/{Uri.EscapeDataString(fi.Name)}",
                    CreatedAt = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                });
            }
        }
        return list;
    }
}
