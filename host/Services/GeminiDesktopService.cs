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

    // ---------------------------------------------------------------------------------------------
    // Voice assistant (dictation)
    //
    // Research notes (Gemini Desktop for Windows 1.21.x, Electron app hosting gemini.google.com/app):
    //  - No URL protocol / app execution alias is registered, and gemini.google.com has no URL that
    //    starts voice or Live. Gemini Live is not available in the Windows app or on the web.
    //  - The app's "Speak to Window" dictation (stcShortcut, --start-dictation) is gated behind the
    //    GEMINI_ENABLE_SPEAK_TO_WINDOW=true env var inside Gemini.exe, so it's not usable by us.
    //  - The prompt bar exposes a microphone toggle button via UI Automation, named
    //    "Dictate (Ctrl+Shift+D)" (Hebrew UI: "הכתבה (^⇧D)"), with TogglePattern and a readable
    //    ToggleState. Its in-page shortcut is Ctrl+Shift+D.
    // Strategy: surface the Gemini window -> UIA-toggle the mic button (focus-independent, verifiable
    // via ToggleState) -> fall back to sending Ctrl+Shift+D -> fall back to Windows voice typing (Win+H)
    // in the Gemini prompt box.
    // ---------------------------------------------------------------------------------------------

    private static readonly SemaphoreSlim VoiceGate = new(1, 1);

    public async Task<(bool Ok, string Message)> StartVoiceAsync(Action hideLauncher)
    {
        if (!await VoiceGate.WaitAsync(0))
            return (true, "Gemini voice is already starting");
        try
        {
            var result = await StartVoiceCoreAsync(hideLauncher);
            if (!result.Ok)
                TipsAssistantService.Current?.Notify("Gemini voice", result.Message);
            return result;
        }
        catch (Exception ex)
        {
            var msg = $"Couldn't start Gemini voice: {ex.Message}";
            TipsAssistantService.Current?.Notify("Gemini voice", msg);
            return (false, msg);
        }
        finally
        {
            VoiceGate.Release();
        }
    }

    private async Task<(bool Ok, string Message)> StartVoiceCoreAsync(Action hideLauncher)
    {
        // The global hotkey (e.g. Alt+H) is usually still physically held; injected keys would combine
        // with it, and a late Alt release could open the Electron menu bar. Wait until modifiers are up.
        await WaitForModifiersReleasedAsync(1500);

        var status = GetStatus();
        if (!status.Installed || string.IsNullOrWhiteSpace(status.ExecutablePath))
        {
            System.Windows.Application.Current.Dispatcher.Invoke(hideLauncher);
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "https://gemini.google.com/app", UseShellExecute = true });
            }
            catch (Exception ex)
            {
                return (false, $"Gemini Desktop isn't installed and Gemini Web couldn't open: {ex.Message}");
            }
            TipsAssistantService.Current?.Notify("Gemini voice",
                "Gemini Desktop isn't installed, so Gemini Web was opened. Click the microphone to talk.");
            return (true, "Opened Gemini Web (click the mic to talk)");
        }

        // 1. Bring up the Gemini window (don't send its toggle shortcut if it's already showing: that would hide it).
        var hwnd = FindGeminiMainWindow();
        if (hwnd != 0)
        {
            System.Windows.Application.Current.Dispatcher.Invoke(hideLauncher);
            await Task.Delay(80);
            Win32Native.ForceForeground(hwnd);
        }
        else
        {
            var (opened, openMsg) = await AskAsync(null, null, hideLauncher);
            if (!opened) return (false, openMsg);
            hwnd = FindGeminiMainWindow();
        }

        if (hwnd == 0)
            return (false, "Gemini Desktop didn't show a window. Open it once and sign in, then try again.");

        // 2. Locate the dictation (mic) button; the page may still be loading, so poll briefly.
        var button = await FindDictationButtonAsync(hwnd, TimeSpan.FromSeconds(4));
        if (button != null)
        {
            var before = await Task.Run(() => ReadToggleState(button));

            // 2a. UI Automation toggle (works without keyboard focus and is verifiable).
            var toggled = await Task.Run(() => TryToggle(button));
            if (toggled && !before.HasValue)
                return (true, "Toggled Gemini's microphone"); // no readable state; don't risk a double toggle
            await Task.Delay(700);
            var after = await Task.Run(() => ReadToggleState(button));
            if (before.HasValue && after.HasValue && after != before)
                return (true, after == System.Windows.Automation.ToggleState.On
                    ? "Gemini is listening. Speak now"
                    : "Stopped Gemini dictation");

            // 2b. The app's own in-page shortcut (Ctrl+Shift+D), sent after re-activating its window.
            Win32Native.ForceForeground(hwnd);
            await Task.Delay(150);
            await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LCONTROL, Win32Native.VK_LSHIFT }, 0x44); // D
            await Task.Delay(800);
            var afterKey = await Task.Run(() => ReadToggleState(button));
            if (before.HasValue && afterKey.HasValue && afterKey != before)
                return (true, afterKey == System.Windows.Automation.ToggleState.On
                    ? "Gemini is listening. Speak now"
                    : "Stopped Gemini dictation");
        }
        else
        {
            // No mic button exposed: try the shortcut blind, then check whether a listening button appeared.
            Win32Native.ForceForeground(hwnd);
            await Task.Delay(150);
            await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LCONTROL, Win32Native.VK_LSHIFT }, 0x44); // D
            await Task.Delay(900);
            var late = await FindDictationButtonAsync(hwnd, TimeSpan.FromMilliseconds(600));
            if (late != null && await Task.Run(() => ReadToggleState(late)) == System.Windows.Automation.ToggleState.On)
                return (true, "Gemini is listening. Speak now");
        }

        // 3. Final fallback: focus Gemini's prompt and start Windows voice typing (Win+H).
        Win32Native.ForceForeground(hwnd);
        await Task.Delay(150);
        await Task.Run(() => TryFocusPromptInput(hwnd));
        await Task.Delay(200);
        await Win32Native.SendKeyComboReliableAsync(new[] { Win32Native.VK_LWIN }, 0x48); // H
        TipsAssistantService.Current?.Notify("Gemini voice",
            "Couldn't start Gemini's own mic, so Windows voice typing was started in the Gemini prompt. Speak, then press Enter.");
        return (true, "Started Windows voice typing in Gemini");
    }

    private static async Task WaitForModifiersReleasedAsync(int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            bool held = (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;
            if (!held) return;
            await Task.Delay(25);
        }
    }

    /// <summary>The main Gemini window (title "Gemini"), ignoring overlay/pill windows.</summary>
    private static nint FindGeminiMainWindow()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("Gemini"))
            {
                using (p)
                {
                    var h = p.MainWindowHandle;
                    if (h != 0 && Win32Native.IsWindowVisible(h) && !string.IsNullOrWhiteSpace(p.MainWindowTitle))
                        return h;
                }
            }
        }
        catch { }
        return Win32Native.FindVisibleWindowByProcessName("Gemini");
    }

    private static async Task<System.Windows.Automation.AutomationElement?> FindDictationButtonAsync(nint hwnd, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            var el = await Task.Run(() => FindDictationButton(hwnd));
            if (el != null) return el;
            await Task.Delay(250);
        } while (sw.Elapsed < timeout);
        return null;
    }

    private static System.Windows.Automation.AutomationElement? FindDictationButton(nint hwnd)
    {
        try
        {
            var root = System.Windows.Automation.AutomationElement.FromHandle(hwnd);
            if (root == null) return null;
            var btnCond = new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.ControlTypeProperty,
                System.Windows.Automation.ControlType.Button);
            var buttons = root.FindAll(System.Windows.Automation.TreeScope.Descendants, btnCond);
            System.Windows.Automation.AutomationElement? byName = null;
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                try
                {
                    if (b.Current.IsOffscreen) continue;
                    var name = (b.Current.Name ?? "").Trim();
                    // Locale-independent: the tooltip/name carries the shortcut, e.g. "(^⇧D)" or "(Ctrl+Shift+D)".
                    if (name.Contains("⇧D", StringComparison.Ordinal) ||
                        name.Contains("Ctrl+Shift+D", StringComparison.OrdinalIgnoreCase))
                        return b;
                    if (byName == null &&
                        (name.StartsWith("Dictat", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("הכתבה", StringComparison.Ordinal) ||
                         name.Contains("microphone", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("מיקרופון", StringComparison.Ordinal)))
                        byName = b;
                }
                catch { }
            }
            return byName;
        }
        catch
        {
            return null;
        }
    }

    private static System.Windows.Automation.ToggleState? ReadToggleState(System.Windows.Automation.AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out var pat) &&
                pat is System.Windows.Automation.TogglePattern toggle)
                return toggle.Current.ToggleState;
        }
        catch { }
        return null;
    }

    private static bool TryToggle(System.Windows.Automation.AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out var tp) &&
                tp is System.Windows.Automation.TogglePattern toggle)
            {
                toggle.Toggle();
                return true;
            }
            if (el.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out var ip) &&
                ip is System.Windows.Automation.InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch { }
        return false;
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
