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
            NewChat = (_db.GetSetting("geminiNewChat") ?? "true") == "true",
            AutoSubmit = (_db.GetSetting("geminiAutoSubmit") ?? "true") == "true"
        };
    }

    public async Task<(bool Ok, string Message)> AskAsync(string? prompt, bool? autoSubmitOverride, Action hideLauncher)
    {
        var text = (prompt ?? "").Trim();
        bool shouldNewChat = (_db.GetSetting("geminiNewChat") ?? "true") == "true";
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
                await Win32Native.SendKeyComboReliableAsync(mods, vk);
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

        // Wait for Gemini Desktop window to surface & gain foreground
        nint geminiHwnd = 0;
        for (int i = 0; i < 60; i++)
        {
            await Task.Delay(80);
            geminiHwnd = GetForegroundGeminiWindow();
            if (geminiHwnd != 0)
                break;

            var hwnd = Win32Native.FindVisibleWindowByProcessName("Gemini");
            if (hwnd != 0)
                Win32Native.ForceForeground(hwnd);
        }

        if (geminiHwnd == 0)
            geminiHwnd = Win32Native.FindVisibleWindowByProcessName("Gemini");

        if (string.IsNullOrWhiteSpace(text))
            return (true, "Opened Gemini Desktop popup");

        // Give Electron/Chromium renderer time to settle after surfacing
        await Task.Delay(350);

        if (geminiHwnd != 0)
            Win32Native.ForceForeground(geminiHwnd);

        // Step A: Open a fresh New Chat if enabled
        if (shouldNewChat)
        {
            bool clickedNew = false;
            if (geminiHwnd != 0)
                clickedNew = await Task.Run(() => TryInvokeNewChatButton(geminiHwnd));

            if (!clickedNew)
                await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LCONTROL, Win32Native.VK_LSHIFT }, 0x4F); // Ctrl+Shift+O

            await Task.Delay(500);
            if (geminiHwnd != 0)
                Win32Native.ForceForeground(geminiHwnd);
        }

        // Step B: Focus Gemini's prompt editor reliably
        bool focusedInput = false;
        if (geminiHwnd != 0)
            focusedInput = await Task.Run(() => TryFocusPromptInput(geminiHwnd));

        if (!focusedInput)
            await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LSHIFT }, Win32Native.VK_ESCAPE); // Shift+Esc

        await Task.Delay(150);

        // Step C: Copy prompt to clipboard, paste cleanly, and submit
        System.Windows.Application.Current.Dispatcher.Invoke(() => _clipboard.CopyTextToClipboard(text));
        await Task.Delay(90);
        await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LCONTROL }, 0x56); // Ctrl+V

        if (shouldSubmit)
        {
            await Task.Delay(260);
            await Win32Native.SendKeyComboReliableAsync(Array.Empty<ushort>(), Win32Native.VK_RETURN);
        }

        return (true, shouldSubmit ? "Sent prompt to Gemini Desktop" : "Pasted prompt into Gemini Desktop");
    }

    private static nint GetForegroundGeminiWindow()
    {
        try
        {
            var fg = Win32Native.GetForegroundWindow();
            if (fg == 0) return 0;
            Win32Native.GetWindowThreadProcessId(fg, out var pid);
            if (pid == 0) return 0;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.Contains("Gemini", StringComparison.OrdinalIgnoreCase) ? fg : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static bool TryInvokeNewChatButton(nint hwnd)
    {
        try
        {
            var root = System.Windows.Automation.AutomationElement.FromHandle(hwnd);
            if (root == null) return false;

            var btnCond = new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.ControlTypeProperty,
                System.Windows.Automation.ControlType.Button);
            var buttons = root.FindAll(System.Windows.Automation.TreeScope.Descendants, btnCond);
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                try
                {
                    if (!b.Current.IsEnabled || b.Current.IsOffscreen) continue;
                    var name = b.Current.Name ?? "";
                    if (name.Contains("New chat", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("שיחה חדשה", StringComparison.OrdinalIgnoreCase))
                    {
                        if (b.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out var pat) &&
                            pat is System.Windows.Automation.InvokePattern invoke)
                        {
                            invoke.Invoke();
                            return true;
                        }
                        var rect = b.Current.BoundingRectangle;
                        if (!rect.IsEmpty && rect.Width > 4 && rect.Height > 4)
                        {
                            Win32Native.ClickScreenPointAndRestore(
                                (int)(rect.Left + rect.Width / 2),
                                (int)(rect.Top + rect.Height / 2));
                            return true;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        return false;
    }

    private static bool TryFocusPromptInput(nint hwnd)
    {
        try
        {
            var root = System.Windows.Automation.AutomationElement.FromHandle(hwnd);
            if (root == null) return false;

            var cond = new System.Windows.Automation.OrCondition(
                new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.ControlTypeProperty,
                    System.Windows.Automation.ControlType.Edit),
                new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.ControlTypeProperty,
                    System.Windows.Automation.ControlType.Document));

            var matches = root.FindAll(System.Windows.Automation.TreeScope.Descendants, cond);
            System.Windows.Automation.AutomationElement? bestNamed = null;
            System.Windows.Automation.AutomationElement? widestEdit = null;
            double widestWidth = 0;

            for (int i = 0; i < matches.Count; i++)
            {
                var el = matches[i];
                try
                {
                    if (!el.Current.IsEnabled || el.Current.IsOffscreen) continue;
                    var rect = el.Current.BoundingRectangle;
                    if (rect.IsEmpty || rect.Width < 120 || rect.Height < 18) continue;

                    var name = el.Current.Name ?? "";
                    if (name.Contains("Ask Gemini", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Enter a prompt", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("prompt", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("שאל", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("הזן", StringComparison.OrdinalIgnoreCase))
                    {
                        bestNamed = el;
                        break;
                    }

                    if (el.Current.ControlType == System.Windows.Automation.ControlType.Edit && rect.Width > widestWidth)
                    {
                        widestWidth = rect.Width;
                        widestEdit = el;
                    }
                }
                catch { }
            }

            var target = bestNamed ?? widestEdit;
            if (target == null) return false;

            try { target.SetFocus(); } catch { }
            var tRect = target.Current.BoundingRectangle;
            if (!tRect.IsEmpty && tRect.Width > 10 && tRect.Height > 10)
            {
                Win32Native.ClickScreenPointAndRestore(
                    (int)(tRect.Left + tRect.Width / 2),
                    (int)(tRect.Top + tRect.Height / 2));
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
