using RaycastPersonal.Models;
using RaycastPersonal.Windows;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using Clipboard = System.Windows.Clipboard;

namespace RaycastPersonal.Services;

public sealed class ScreenCaptureService
{
    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private readonly WindowManagerService _windowManager;
    private Task<CaptureResultDto?>? _areaCaptureTask;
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
        return CaptureRectAndShowPreview(bounds.Left, bounds.Top, bounds.Width, bounds.Height, ocrOnly: false);
    }

    public CaptureResultDto? CaptureActiveWindow()
    {
        var hwnd = _windowManager.LastTargetWindow;
        if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return CaptureFullScreen();
        if (!Win32Native.GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
            return CaptureFullScreen();

        return CaptureRectAndShowPreview(rect.Left, rect.Top, rect.Width, rect.Height, ocrOnly: false);
    }

    public async Task<CaptureResultDto?> CaptureAreaAsync(bool startInOcrMode = false)
    {
        if (_areaCaptureTask != null) return await _areaCaptureTask;
        var task = CaptureFrozenAreaAsync(startInOcrMode);
        _areaCaptureTask = task;
        try { return await task; }
        finally { _areaCaptureTask = null; }
    }

    private async Task<CaptureResultDto?> CaptureFrozenAreaAsync(bool startInOcrMode)
    {
        // Capture before Show/Activate dismisses menus and popups. Every output
        // path crops this frame, never the desktop after the user finishes dragging.
        using var desktop = FrozenDesktop.Capture();
        var primaryBounds = Screen.PrimaryScreen?.Bounds ?? desktop.Bounds;
        var activeBounds = desktop.Bounds;
        var hwnd = Win32Native.GetForegroundWindow();
        if (hwnd != 0 && Win32Native.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
            activeBounds = new System.Drawing.Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);

        var tcs = new TaskCompletionSource<CaptureResultDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var overlay = new RegionCaptureOverlay(desktop.Image, desktop.Bounds, startInOcrMode);
            void Complete(System.Drawing.Rectangle region, bool ocrOnly)
            {
                try
                {
                    region = System.Drawing.Rectangle.Intersect(desktop.Bounds, region);
                    tcs.TrySetResult(CaptureRectAndShowPreview(region.X, region.Y, region.Width, region.Height, ocrOnly, desktop));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }
            overlay.RegionSelected += (x, y, w, h, ocrOnly) =>
            {
                Complete(new System.Drawing.Rectangle(x, y, w, h), ocrOnly);
            };
            overlay.FullScreenRequested += () => Complete(primaryBounds, false);
            overlay.ActiveWindowRequested += () => Complete(activeBounds, false);
            overlay.Cancelled += () => tcs.TrySetResult(null);
            overlay.Show();
            overlay.Activate();
        });
        return await tcs.Task;
    }

    private CaptureResultDto CaptureRectAndShowPreview(int x, int y, int w, int h, bool ocrOnly, FrozenDesktop? desktop = null)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        var fileName = $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fffffff}.png";
        var fullPath = Path.Combine(CapturesDirectory, fileName);

        using (var bmp = desktop?.Crop(new System.Drawing.Rectangle(x, y, w, h)) ?? new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            if (desktop == null)
            {
                using var g = Graphics.FromImage(bmp);
                g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);
            }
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

        if (ocrOnly)
        {
            _ = Task.Run(async () =>
            {
                var text = await ExtractOcrTextAsync(fullPath);
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
                {
                    if (!string.IsNullOrWhiteSpace(text))
                        Clipboard.SetText(text);
                    CapturePreviewWindow.ReadSetting = _db.GetSetting;
                    var hud = new CapturePreviewWindow(
                        fullPath, w, h, _clipboard,
                        string.IsNullOrWhiteSpace(text) ? "OCR: No text found" : $"OCR Copied ({text.Length} chars)",
                        new System.Drawing.Rectangle(x, y, w, h));
                    hud.Show();
                });
            });
            return dto;
        }

        // Auto-copy captured image to clipboard immediately (so Ctrl+V works right away like Snipping Tool)
        CopyImageToClipboard(fullPath);

        var showHud = (_db.GetSetting("captureShowHud") ?? "true") == "true";
        if (showHud)
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
            {
                CapturePreviewWindow.ReadSetting = _db.GetSetting;
                var hud = new CapturePreviewWindow(fullPath, w, h, _clipboard, null, new System.Drawing.Rectangle(x, y, w, h));
                hud.Show();
            });
        }

        return dto;
    }

    public bool OpenAnnotator(string fullPath)
    {
        if (!File.Exists(fullPath)) return false;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var editor = new CaptureAnnotatorWindow(fullPath, _clipboard);
            editor.Show();
            editor.Activate();
        });
        return true;
    }

    public bool CopyImageToClipboard(string fullPath)
    {
        if (!File.Exists(fullPath)) return false;
        try
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = stream;
                bi.EndInit();
                bi.Freeze();
                Clipboard.SetImage(bi);
            });
            return true;
        }
        catch { return false; }
    }

    public bool DeleteCapture(string fullPath)
    {
        try
        {
            var fullRoot = Path.GetFullPath(CapturesDirectory);
            var fullTarget = Path.GetFullPath(fullPath);
            if (!fullTarget.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(fullTarget))
            {
                File.Delete(fullTarget);
                return true;
            }
        }
        catch { }
        return false;
    }

    public static async Task<string> ExtractOcrTextAsync(string imagePath)
    {
        if (!File.Exists(imagePath)) return "";
        try
        {
            var escaped = imagePath.Replace("'", "''");
            var ps = $$"""
                $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
                $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType=WindowsRuntime]
                $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
                $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.IsGenericMethod })[0]
                function Wait-WinRT($op, $t) { $m = $asTask.MakeGenericMethod($t); $m.Invoke($null, @($op)).GetAwaiter().GetResult() }
                $file = Wait-WinRT ([Windows.Storage.StorageFile]::GetFileFromPathAsync('{{escaped}}')) ([Windows.Storage.StorageFile])
                $stream = Wait-WinRT ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
                $dec = Wait-WinRT ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
                $bmp = Wait-WinRT ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
                $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
                if ($engine) {
                    $res = Wait-WinRT ($engine.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
                    Write-Output $res.Text
                }
                """;

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc == null) return "";
            var text = (await proc.StandardOutput.ReadToEndAsync()).Trim();
            await proc.WaitForExitAsync();
            return text;
        }
        catch
        {
            return "";
        }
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
