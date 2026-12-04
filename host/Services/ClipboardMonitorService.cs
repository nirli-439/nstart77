using RaycastPersonal.Models;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Clipboard = System.Windows.Clipboard;

namespace RaycastPersonal.Services;

public sealed class ClipboardMonitorService : IDisposable
{
    private readonly DatabaseService _db;
    private readonly WindowManagerService _windowManager;
    private HwndSource? _sink;
    private volatile bool _suppressNext;
    private int _sequentialIndex;

    public event Action<ClipboardItemDto>? ItemCaptured;

    private static readonly Regex HexColorRegex = new(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly Regex FuncColorRegex = new(@"^(rgb|rgba|hsl|hsla)\([^)]+\)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public ClipboardMonitorService(DatabaseService db, WindowManagerService windowManager)
    {
        _db = db;
        _windowManager = windowManager;
    }

    public void Initialize()
    {
        var p = new HwndSourceParameters("RaycastPersonalClipboardSink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000)
        };
        _sink = new HwndSource(p);
        _sink.AddHook(WndProc);
        Win32Native.AddClipboardFormatListener(_sink.Handle);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Native.WM_CLIPBOARDUPDATE)
        {
            handled = true;
            if (_suppressNext)
            {
                _suppressNext = false;
                return 0;
            }
            CaptureCurrentClipboard();
        }
        return 0;
    }

    public void SuppressNextUpdate() => _suppressNext = true;
    public void ClearSuppression() => _suppressNext = false;

    private void CaptureCurrentClipboard()
    {
        try
        {
            // Respect the standard "don't record this" markers set by password managers
            // (nstart77's own vault copy, KeePassXC, 1Password, ...): never store secrets.
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") ||
                Clipboard.ContainsData("Clipboard Viewer Ignore"))
                return;

            var sourceApp = GetActiveProcessName();
            var excludedRaw = _db.GetSetting("clipboardExcludedApps") ?? "";
            if (!string.IsNullOrWhiteSpace(sourceApp))
            {
                var excluded = excludedRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (excluded.Any(e => sourceApp.Contains(e, StringComparison.OrdinalIgnoreCase)))
                    return;
            }

            int maxItems = int.TryParse(_db.GetSetting("clipboardMaxItems"), out var m) ? m : 500;

            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (string.IsNullOrEmpty(text)) return;

                var trimmed = text.Trim();
                string kind = "text";
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    kind = "link";
                else if (HexColorRegex.IsMatch(trimmed) || FuncColorRegex.IsMatch(trimmed))
                    kind = "color";

                var preview = trimmed.Length > 180 ? trimmed[..180] + "…" : trimmed;
                preview = preview.Replace("\r\n", " ").Replace('\n', ' ');
                var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                var hash = ComputeHash($"{kind}:{text}");

                var id = _db.UpsertClipboardItem(kind, text, preview, null, sourceApp, text.Length, words, null, null, hash, maxItems);
                _sequentialIndex = 0;
                var (item, _) = _db.GetClipboardItemById(id);
                if (item != null) ItemCaptured?.Invoke(item);
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count == 0) return;
                var paths = files.Cast<string>().ToArray();
                var joined = string.Join("\n", paths);
                var preview = paths.Length == 1
                    ? Path.GetFileName(paths[0])
                    : $"{paths.Length} files ({Path.GetFileName(paths[0])}, …)";
                var hash = ComputeHash("files:" + joined);

                var id = _db.UpsertClipboardItem("files", joined, preview, null, sourceApp, joined.Length, paths.Length, null, null, hash, maxItems);
                _sequentialIndex = 0;
                var (item, _) = _db.GetClipboardItemById(id);
                if (item != null) ItemCaptured?.Invoke(item);
            }
            else if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img == null) return;

                using var ms = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(img));
                encoder.Save(ms);
                var pngBytes = ms.ToArray();
                var hash = Convert.ToHexString(SHA256.HashData(pngBytes)).ToLowerInvariant();
                var imgFileName = $"clip_{hash[..16]}.png";
                var imgFullPath = Path.Combine(_db.ClipboardDirectory, imgFileName);
                if (!File.Exists(imgFullPath))
                    File.WriteAllBytes(imgFullPath, pngBytes);

                var preview = $"Image {img.PixelWidth}×{img.PixelHeight}";
                var id = _db.UpsertClipboardItem("image", preview, preview, imgFileName, sourceApp, 0, 0, img.PixelWidth, img.PixelHeight, hash, maxItems);
                _sequentialIndex = 0;
                var (item, _) = _db.GetClipboardItemById(id);
                if (item != null) ItemCaptured?.Invoke(item);

                // Run Windows built-in OCR asynchronously so image text becomes searchable
                if (string.IsNullOrWhiteSpace(item?.OcrText))
                    _ = ExtractOcrTextAsync(id, imgFullPath);
            }
        }
        catch { /* clipboard can be transiently locked by another process */ }
    }

    private async Task ExtractOcrTextAsync(long itemId, string imagePath)
    {
        try
        {
            var escaped = imagePath.Replace("'", "''");
            var ps = $$"""
                Add-Type -AssemblyName System.Runtime.WindowsRuntime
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
            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc == null) return;
            var text = (await proc.StandardOutput.ReadToEndAsync()).Trim();
            await proc.WaitForExitAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                _db.UpdateClipboardOcrText(itemId, text);
                var (updated, _) = _db.GetClipboardItemById(itemId);
                if (updated != null) ItemCaptured?.Invoke(updated);
            }
        }
        catch { }
    }

    public bool CopyItemToClipboard(long id)
    {
        var (item, imgFile) = _db.GetClipboardItemById(id);
        if (item == null) return false;

        try
        {
            _suppressNext = true;
            if (item.Kind == "image" && !string.IsNullOrEmpty(imgFile))
            {
                var full = Path.Combine(_db.ClipboardDirectory, imgFile);
                if (!File.Exists(full)) return false;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(full);
                bmp.EndInit();
                Clipboard.SetImage(bmp);
            }
            else if (item.Kind == "files")
            {
                var sc = new System.Collections.Specialized.StringCollection();
                foreach (var p in item.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    sc.Add(p);
                Clipboard.SetFileDropList(sc);
            }
            else
            {
                Clipboard.SetText(item.Content);
            }
            return true;
        }
        catch
        {
            _suppressNext = false;
            return false;
        }
    }

    public bool CopyTextToClipboard(string text)
    {
        try
        {
            _suppressNext = true;
            Clipboard.SetText(text);
            return true;
        }
        catch
        {
            _suppressNext = false;
            return false;
        }
    }

    public async Task<bool> PasteItemAsync(long id, Action hideLauncher)
    {
        if (!CopyItemToClipboard(id)) return false;
        hideLauncher();
        await Task.Delay(75);
        if (_windowManager.LastTargetWindow != 0)
            Win32Native.ForceForeground(_windowManager.LastTargetWindow);
        await Task.Delay(45);
        Win32Native.SendKeyStroke(Win32Native.VK_V, ctrl: true);
        return true;
    }

    public async Task<bool> PasteTextAsync(string text, Action hideLauncher)
    {
        if (!CopyTextToClipboard(text)) return false;
        hideLauncher();
        await Task.Delay(75);
        if (_windowManager.LastTargetWindow != 0)
            Win32Native.ForceForeground(_windowManager.LastTargetWindow);
        await Task.Delay(45);
        Win32Native.SendKeyStroke(Win32Native.VK_V, ctrl: true);
        return true;
    }

    public async Task<bool> PasteSequentialAsync(Action hideLauncher)
    {
        var items = _db.GetClipboardItems(limit: 50);
        if (items.Count == 0) return false;
        if (_sequentialIndex >= items.Count) _sequentialIndex = 0;
        var chosen = items[_sequentialIndex++];
        return await PasteItemAsync(chosen.Id, hideLauncher);
    }

    public void ResetPasteSequence() => _sequentialIndex = 0;

    private static string? GetActiveProcessName()
    {
        try
        {
            var fg = Win32Native.GetForegroundWindow();
            if (fg == 0) return null;
            Win32Native.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == 0) return null;
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_sink != null)
        {
            Win32Native.RemoveClipboardFormatListener(_sink.Handle);
            _sink.RemoveHook(WndProc);
            _sink.Dispose();
        }
    }
}
