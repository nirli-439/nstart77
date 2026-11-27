using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class GeminiDesktopService
{
    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;

    public GeminiDesktopService(DatabaseService db, ClipboardMonitorService clipboard)
    {
        _db = db;
        _clipboard = clipboard;
    }

    public string? DetectExecutable()
    {
        var custom = (_db.GetSetting("geminiAppPath") ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return custom;

        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var mainExe = Path.Combine(localApp, "Google", "Gemini", "Gemini.exe");
        if (File.Exists(mainExe))
            return mainExe;

        var geminiRoot = Path.Combine(localApp, "Google", "Gemini");
        if (Directory.Exists(geminiRoot))
        {
            try
            {
                var versioned = Directory.GetDirectories(geminiRoot, "app-*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Select(d => Path.Combine(d, "Gemini.exe"))
                    .FirstOrDefault(File.Exists);
                if (!string.IsNullOrEmpty(versioned))
                    return versioned;
            }
            catch { }
        }

        var startMenuLnk = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Start Menu", "Programs", "Gemini.lnk");
        if (File.Exists(startMenuLnk))
            return startMenuLnk;

        return null;
    }

    private static (string? Shortcut, string? StcShortcut) ReadGeminiSettings()
    {
        try
        {
            var cfgPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Gemini", "settings.json");
            if (!File.Exists(cfgPath)) return (null, null);

            var raw = File.ReadAllText(cfgPath);
            using var doc = JsonDocument.Parse(raw);
            string? shortcut = doc.RootElement.TryGetProperty("shortcut", out var sEl) ? sEl.GetString() : null;
            string? stc = doc.RootElement.TryGetProperty("stcShortcut", out var stcEl) ? stcEl.GetString() : null;
            return (shortcut, stc);
        }
        catch
        {
            return (null, null);
        }
    }

    public GeminiDesktopStatusDto GetStatus()
    {
        var exe = DetectExecutable();
        bool running = false;
        try
        {
            running = Process.GetProcessesByName("Gemini").Length > 0;
        }
        catch { }

        var (shortcut, stc) = ReadGeminiSettings();
        var launcherHotkey = (_db.GetSetting("launcherHotkey") ?? "Alt+Space").Trim();
        bool conflict = !string.IsNullOrWhiteSpace(shortcut) &&
                        string.Equals(shortcut.Trim(), launcherHotkey, StringComparison.OrdinalIgnoreCase);

        return new GeminiDesktopStatusDto
        {
            Installed = !string.IsNullOrWhiteSpace(exe),
            Running = running,
            ExecutablePath = exe,
            DetectedShortcut = shortcut,
            DetectedStcShortcut = stc,
            ShortcutConflictsWithLauncher = conflict,
            TriggerMode = _db.GetSetting("geminiTriggerMode") ?? "auto",
            AutoSubmit = (_db.GetSetting("geminiAutoSubmit") ?? "true") == "true"
        };
    }

    public async Task<(bool Ok, string Message)> AskAsync(string? prompt, bool? autoSubmitOverride, Action hideLauncher)
    {
        var text = (prompt ?? "").Trim();
        bool shouldSubmit = autoSubmitOverride ?? ((_db.GetSetting("geminiAutoSubmit") ?? "true") == "true");

        System.Windows.Application.Current.Dispatcher.Invoke(hideLauncher);
        await Task.Delay(120);

        var status = GetStatus();
        if (!status.Installed || string.IsNullOrWhiteSpace(status.ExecutablePath))
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() => _clipboard.CopyTextToClipboard(text));
            }
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://gemini.google.com/app",
                    UseShellExecute = true
                });
                return (true, string.IsNullOrWhiteSpace(text)
                    ? "Opened Gemini Web"
                    : "Opened Gemini Web (prompt copied to clipboard)");
            }
            catch (Exception ex)
            {
                return (false, $"Failed to open Gemini: {ex.Message}");
            }
        }

        bool canUseShortcut = status.Running &&
                              !string.IsNullOrWhiteSpace(status.DetectedShortcut) &&
                              !status.ShortcutConflictsWithLauncher;

        bool triggered = false;
        if ((status.TriggerMode == "shortcut" && !string.IsNullOrWhiteSpace(status.DetectedShortcut)) ||
            (status.TriggerMode == "auto" && canUseShortcut))
        {
            if (WinKeyInterceptorService.TryParseShortcut(status.DetectedShortcut, out var mods, out var vk, out _))
            {
                Win32Native.SendKeyCombo(mods, vk);
                triggered = true;
            }
        }

        if (!triggered)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = status.ExecutablePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                return (false, $"Could not launch Gemini Desktop: {ex.Message}");
            }

            var existingHwnd = Win32Native.FindVisibleWindowByProcessName("Gemini");
            if (existingHwnd != 0)
                Win32Native.ForceForeground(existingHwnd);
        }

        // Wait for Gemini Desktop popup window to surface & gain focus
        bool focused = false;
        for (int i = 0; i < 55; i++)
        {
            await Task.Delay(80);
            if (IsGeminiForeground())
            {
                focused = true;
                break;
            }
            var hwnd = Win32Native.FindVisibleWindowByProcessName("Gemini");
            if (hwnd != 0)
                Win32Native.ForceForeground(hwnd);
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            await Task.Delay(focused ? 260 : 400);
            System.Windows.Application.Current.Dispatcher.Invoke(() => _clipboard.CopyTextToClipboard(text));
            await Task.Delay(70);
            Win32Native.SendKeyStroke(0x56, ctrl: true); // Ctrl+V

            if (shouldSubmit)
            {
                await Task.Delay(170);
                Win32Native.SendKeyStroke(Win32Native.VK_RETURN);
            }

            return (true, shouldSubmit ? "Sent prompt to Gemini Desktop" : "Pasted prompt into Gemini Desktop");
        }

        return (true, "Opened Gemini Desktop popup");
    }

    private static bool IsGeminiForeground()
    {
        try
        {
            var fg = Win32Native.GetForegroundWindow();
            if (fg == 0) return false;
            Win32Native.GetWindowThreadProcessId(fg, out var pid);
            if (pid == 0) return false;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.Contains("Gemini", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
