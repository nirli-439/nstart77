using RaycastPersonal.Models;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace RaycastPersonal.Services;

public sealed class WinKeyInterceptorService : IDisposable
{
    private readonly DatabaseService _db;
    private Win32Native.LowLevelKeyboardProc? _proc;
    private nint _hookId;
    private Dispatcher? _hookDispatcher;
    private Thread? _hookThread;
    private volatile bool _enabled = true;
    private volatile bool _altTabEnabled = true;
    private bool _snippingEnabled = true;
    private volatile bool _takeoverTaskMgr;   // Ctrl+Shift+Esc -> Task Manager add-on
    private volatile bool _takeoverClipboard; // Win+V -> Clipboard Manager add-on
    private bool _winDown;
    private uint _winVk;
    private bool _comboUsed;
    private volatile bool _altTabActive;

    // Hook watchdog: Windows silently removes a low-level hook whose callback is ever too slow (a long GC pause,
    // heavy load, resume from sleep), and the Win key then stops working until restart. Raw keyboard input keeps
    // arriving either way, so keystrokes the hook never saw mean it is gone and must be installed again.
    private System.Windows.Interop.HwndSource? _rawSink;
    private long _rawCount;
    private long _rawAtLastHook;
    private DateTime _lastReinstallUtc = DateTime.MinValue;

    private sealed record CompiledRemap(
        uint TriggerVk,
        bool NeedCtrl,
        bool NeedAlt,
        bool NeedShift,
        bool NeedWin,
        bool ExactModifierVk,
        string Action,
        ushort[] TargetMods,
        ushort TargetVk);

    private volatile List<CompiledRemap> _remaps = new();
    private volatile bool _remapsPaused;
    private volatile bool _capturing;
    private uint _capturePendingModVk;
    private readonly HashSet<uint> _swallowedVks = new();
    public void RestartHook()
    {
        ReloadRemaps();
        OnHookThread(() =>
        {
            if (_hookId != 0) Win32Native.UnhookWindowsHookEx(_hookId);
            _hookId = 0;
            _capturing = false;
            _remapsPaused = false;
            _winDown = false;
            _altTabActive = false;
            _swallowedVks.Clear();
            InstallHook();
        });
    }

    public bool IsEnabled => _enabled;
    public bool IsEnabledSetting => (_db.GetSetting("replaceStartMenu") ?? "true") == "true";
    public bool IsAltTabEnabled => _altTabEnabled;
    public bool IsAltTabActive => _altTabActive;

    public event Action? StartMenuTriggered;
    /// <summary>"Replace Start Menu" switched on or off (raised on the UI thread).</summary>
    public event Action<bool>? EnabledChanged;
    public event Action? SnippingTriggered;
    /// <summary>Add-on takeover: "task-manager" (Ctrl+Shift+Esc) or "clipboard-manager" (Win+V).</summary>
    public event Action<string>? AddonTakeoverTriggered;
    public event Action<bool>? AltTabTriggered;
    public event Action<int>? AltTabStepped;
    public event Action<int>? AltTabSelectIndex;
    public event Action? AltTabCommitted;
    public event Action? AltTabCancelled;
    public event Action<string>? RemapAppAction;
    public event Action<string, bool>? KeyCaptured;

    public WinKeyInterceptorService(DatabaseService db)
    {
        _db = db;
    }

    public void Start()
    {
        if (_hookThread != null) return;
        _enabled = (_db.GetSetting("replaceStartMenu") ?? "true") == "true";
        _altTabEnabled = (_db.GetSetting("replaceAltTab") ?? "true") == "true";
        _snippingEnabled = (_db.GetSetting("replaceSnippingTool") ?? "true") == "true";
        ReloadRemaps();
        _proc = HookCallback;
        // Windows delivers low-level hooks on the installing thread. WebView startup,
        // rendering and other UI work can exceed LowLevelHooksTimeout and silently
        // remove the hook, so give it a message loop that never waits on the UI.
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hookThread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                InstallHook();
                StartWatchdog();
                ready.SetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex) { ready.TrySetException(ex); }
            finally
            {
                try { _rawSink?.Dispose(); } catch { }
                _rawSink = null;
                if (_hookId != 0) Win32Native.UnhookWindowsHookEx(_hookId);
                _hookId = 0;
            }
        }) { IsBackground = true, Name = "KeyboardHook" };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();
        _hookDispatcher = ready.Task.GetAwaiter().GetResult();
    }

    private void InstallHook()
    {
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        _hookId = Win32Native.SetWindowsHookEx(
            Win32Native.WH_KEYBOARD_LL,
            _proc!,
            Win32Native.GetModuleHandle(curMod?.ModuleName),
            0);
        if (_hookId == 0)
        {
            int err = Marshal.GetLastWin32Error();
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(_db.DataDirectory, "error.log"),
                    $"[{DateTime.Now:O}] WinKeyInterceptorService SetWindowsHookEx failed: err={err}\n");
            }
            catch { }
            throw new System.ComponentModel.Win32Exception(err, "Could not install the keyboard hook");
        }
    }

    private void StartWatchdog()
    {
        try
        {
            _rawSink = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("nstart77KeyboardWatchdog")
            {
                ParentWindow = new nint(-3), // HWND_MESSAGE
                WindowStyle = 0,
            });
            _rawSink.AddHook(RawInputProc);
            var dev = new[] { new Win32Native.RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x06, dwFlags = Win32Native.RIDEV_INPUTSINK, hwndTarget = _rawSink.Handle } };
            if (!Win32Native.RegisterRawInputDevices(dev, 1, (uint)Marshal.SizeOf<Win32Native.RAWINPUTDEVICE>()))
                LogHook($"keyboard watchdog unavailable: err={Marshal.GetLastWin32Error()}");
        }
        catch (Exception ex) { LogHook("keyboard watchdog unavailable: " + ex.Message); }
    }

    private nint RawInputProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != Win32Native.WM_INPUT) return 0;
        _rawCount++;
        // The hook runs before raw input for every keystroke, so a few events with no hook call in between mean
        // Windows dropped the hook. (Throttled: when an elevated window has focus neither may see keys reliably.)
        if (_rawCount - _rawAtLastHook >= 4 && DateTime.UtcNow - _lastReinstallUtc > TimeSpan.FromSeconds(5))
        {
            _lastReinstallUtc = DateTime.UtcNow;
            _rawAtLastHook = _rawCount;
            try
            {
                if (_hookId != 0) Win32Native.UnhookWindowsHookEx(_hookId);
                _hookId = 0;
                _winDown = false;
                _comboUsed = false;
                _altTabActive = false;
                _swallowedVks.Clear();
                InstallHook();
                LogHook("keyboard hook was removed by Windows; reinstalled");
            }
            catch (Exception ex) { LogHook("keyboard hook reinstall failed: " + ex.Message); }
        }
        return 0;
    }

    private void LogHook(string message)
    {
        try { System.IO.File.AppendAllText(System.IO.Path.Combine(_db.DataDirectory, "error.log"), $"[{DateTime.Now:O}] WinKeyInterceptorService {message}\n"); }
        catch { }
    }

    private void OnHookThread(Action action)
    {
        var dispatcher = _hookDispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) action();
        else if (!dispatcher.HasShutdownStarted) dispatcher.Invoke(action);
    }

    public void SetEnabled(bool enabled)
    {
        OnHookThread(() =>
        {
            _enabled = enabled;
            _winDown = false;
            _comboUsed = false;
        });
        Application.Current?.Dispatcher.BeginInvoke(() => EnabledChanged?.Invoke(enabled));
    }

    public void SetAltTabEnabled(bool enabled)
    {
        OnHookThread(() =>
        {
            _altTabEnabled = enabled;
            _altTabActive = false;
        });
    }

    public void SetSnippingEnabled(bool enabled)
    {
        OnHookThread(() => _snippingEnabled = enabled);
    }

    public void SetAddonTakeovers(bool taskManager, bool clipboard)
    {
        _takeoverTaskMgr = taskManager;
        _takeoverClipboard = clipboard;
    }

    public void CancelAltTabSession()
    {
        OnHookThread(() => _altTabActive = false);
    }

    public void SetRemapsPaused(bool paused)
    {
        OnHookThread(() =>
        {
            _remapsPaused = paused;
            if (paused)
                _swallowedVks.Clear();
        });
    }

    public void SetCaptureMode(bool capturing)
    {
        OnHookThread(() =>
        {
            _capturing = capturing;
            _capturePendingModVk = 0;
            if (capturing)
                _swallowedVks.Clear();
        });
    }

    public void ReloadRemaps()
    {
        var compiled = new List<CompiledRemap>();
        try
        {
            var raw = _db.GetSetting("keyRemaps");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var rules = JsonSerializer.Deserialize<List<KeyRemapDto>>(raw, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (rules != null)
                {
                    foreach (var r in rules)
                    {
                        if (!r.Enabled || string.IsNullOrWhiteSpace(r.Trigger) || string.IsNullOrWhiteSpace(r.Action))
                            continue;
                        if (!TryParseShortcut(r.Trigger, out var trigMods, out var trigVk, out bool exactMod))
                            continue;

                        if (trigVk == Win32Native.VK_CAPITAL) continue;

                        ushort[] tgtMods = Array.Empty<ushort>();
                        ushort tgtVk = 0;
                        if (r.Action == "send-shortcut" && !TryParseShortcut(r.Target, out tgtMods, out tgtVk, out _))
                            continue;

                        if (tgtVk == Win32Native.VK_CAPITAL) continue;

                        compiled.Add(new CompiledRemap(
                            TriggerVk: trigVk,
                            NeedCtrl: trigMods.Contains(Win32Native.VK_LCONTROL),
                            NeedAlt: trigMods.Contains(Win32Native.VK_LMENU),
                            NeedShift: trigMods.Contains(Win32Native.VK_LSHIFT),
                            NeedWin: trigMods.Contains(Win32Native.VK_LWIN),
                            ExactModifierVk: exactMod,
                            Action: r.Action.Trim().ToLowerInvariant(),
                            TargetMods: tgtMods,
                            TargetVk: tgtVk));
                    }
                }
            }
        }
        catch { }
        _remaps = compiled;
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        _rawAtLastHook = _rawCount;
        try
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);
                // CapsLock belongs entirely to Windows, including legacy scan-code mappings.
                if (info.vkCode == Win32Native.VK_CAPITAL || info.scanCode == 0x3A)
                {
                    if (_winDown && (wParam == Win32Native.WM_KEYDOWN || wParam == Win32Native.WM_SYSKEYDOWN))
                        _comboUsed = true;
                    return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                int msg = wParam.ToInt32();
                bool isDown = msg == Win32Native.WM_KEYDOWN || msg == Win32Native.WM_SYSKEYDOWN;
                bool isUp = msg == Win32Native.WM_KEYUP || msg == Win32Native.WM_SYSKEYUP;

                if ((info.flags & Win32Native.LLKHF_INJECTED) != 0)
                    return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);

                // Swallow matching key-up for intercepted remap triggers.
                if (isUp && _swallowedVks.Remove(info.vkCode))
                    return (nint)1;

                // 0. Native key/combo capture for Settings RemapKeyInput
                if (_capturing)
                {
                    bool isMod = info.vkCode is Win32Native.VK_CONTROL or Win32Native.VK_LCONTROL or Win32Native.VK_RCONTROL
                        or Win32Native.VK_MENU or Win32Native.VK_LMENU or Win32Native.VK_RMENU
                        or Win32Native.VK_SHIFT or Win32Native.VK_LSHIFT or Win32Native.VK_RSHIFT
                        or Win32Native.VK_LWIN or Win32Native.VK_RWIN;

                    if (isDown)
                    {
                        if (isMod)
                        {
                            _capturePendingModVk = info.vkCode is Win32Native.VK_RMENU or Win32Native.VK_RCONTROL
                                ? info.vkCode
                                : 0;
                            return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
                        }

                        _capturePendingModVk = 0;
                        bool ctrlDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
                        bool altDown = (info.flags & Win32Native.LLKHF_ALTDOWN) != 0 ||
                                       (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
                        bool shiftDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                        bool winHeld = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                                       (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

                        if (info.vkCode == Win32Native.VK_ESCAPE && !ctrlDown && !altDown && !shiftDown && !winHeld)
                        {
                            _capturing = false;
                            _swallowedVks.Add(info.vkCode);
                            Application.Current?.Dispatcher.BeginInvoke(() => KeyCaptured?.Invoke("", true));
                            return (nint)1;
                        }

                        var keyName = FormatVkName(info.vkCode);
                        if (!string.IsNullOrEmpty(keyName))
                        {
                            var mods = new List<string>(4);
                            if (ctrlDown) mods.Add("Ctrl");
                            if (altDown) mods.Add("Alt");
                            if (shiftDown) mods.Add("Shift");
                            if (winHeld) mods.Add("Win");
                            var combo = mods.Count > 0 ? string.Join('+', mods) + "+" + keyName : keyName;

                            _capturing = false;
                            _swallowedVks.Add(info.vkCode);
                            Application.Current?.Dispatcher.BeginInvoke(() => KeyCaptured?.Invoke(combo, false));
                            return (nint)1;
                        }
                    }
                    else if (isUp && _capturePendingModVk != 0 && info.vkCode == _capturePendingModVk)
                    {
                        string solo = info.vkCode == Win32Native.VK_RMENU ? "RightAlt" : "RightCtrl";
                        _capturePendingModVk = 0;
                        _capturing = false;
                        Application.Current?.Dispatcher.BeginInvoke(() => KeyCaptured?.Invoke(solo, false));
                    }

                    return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                // 1. Replace Windows Alt+Tab Switcher
                if (_altTabEnabled)
                {
                    bool altDown = (info.flags & Win32Native.LLKHF_ALTDOWN) != 0 ||
                                   (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
                    bool ctrlDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
                    bool shiftDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                    bool winHeld = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                                   (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

                    if (info.vkCode == Win32Native.VK_TAB && isDown && altDown && !ctrlDown && !winHeld)
                    {
                        if (!_altTabActive)
                        {
                            _altTabActive = true;
                            Application.Current?.Dispatcher.BeginInvoke(() => AltTabTriggered?.Invoke(shiftDown));
                        }
                        else
                        {
                            int delta = shiftDown ? -1 : 1;
                            Application.Current?.Dispatcher.BeginInvoke(() => AltTabStepped?.Invoke(delta));
                        }
                        return (nint)1;
                    }

                    if (_altTabActive)
                    {
                        bool isAltKey = info.vkCode == Win32Native.VK_MENU ||
                                        info.vkCode == Win32Native.VK_LMENU ||
                                        info.vkCode == Win32Native.VK_RMENU;

                        if (isAltKey && isUp)
                        {
                            _altTabActive = false;
                            Application.Current?.Dispatcher.BeginInvoke(() => AltTabCommitted?.Invoke());
                            return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
                        }

                        if (info.vkCode == Win32Native.VK_ESCAPE && isDown)
                        {
                            _altTabActive = false;
                            Application.Current?.Dispatcher.BeginInvoke(() => AltTabCancelled?.Invoke());
                            return (nint)1;
                        }

                        if (isDown && altDown && !ctrlDown && !winHeld)
                        {
                            int? digitIndex = info.vkCode switch
                            {
                                >= 0x31 and <= 0x39 => (int)(info.vkCode - 0x31),
                                >= 0x61 and <= 0x69 => (int)(info.vkCode - 0x61),
                                _ => null
                            };
                            if (digitIndex.HasValue)
                            {
                                int targetIndex = digitIndex.Value;
                                _altTabActive = false;
                                Application.Current?.Dispatcher.BeginInvoke(() => AltTabSelectIndex?.Invoke(targetIndex));
                                return (nint)1;
                            }
                        }

                        bool isModKey = isAltKey ||
                                        info.vkCode == Win32Native.VK_SHIFT ||
                                        info.vkCode == 0xA0 || info.vkCode == 0xA1 ||
                                        info.vkCode == Win32Native.VK_CONTROL ||
                                        info.vkCode == Win32Native.VK_LCONTROL || info.vkCode == Win32Native.VK_RCONTROL ||
                                        info.vkCode == Win32Native.VK_TAB;

                        // Typing a character converts the Alt+Tab overlay cleanly into search mode without auto-committing on Alt release
                        if (isDown && !isModKey)
                            _altTabActive = false;
                    }
                }

                // 1b. Replace Windows Snipping Tool (Win+Shift+S or PrintScreen)
                if (_snippingEnabled && isDown && !_altTabActive)
                {
                    bool ctrlDownS = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
                    bool altDownS = (info.flags & Win32Native.LLKHF_ALTDOWN) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
                    bool shiftDownS = (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                    bool winHeldS = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

                    bool isPrintScreen = info.vkCode == 0x2C && !ctrlDownS && !altDownS;
                    bool isWinShiftS = info.vkCode == 0x53 && winHeldS && shiftDownS && !ctrlDownS && !altDownS;

                    if (isPrintScreen || isWinShiftS)
                    {
                        if (isWinShiftS) _comboUsed = true;
                        if (!_swallowedVks.Add(info.vkCode))
                            return (nint)1;
                        Application.Current?.Dispatcher.BeginInvoke(() => SnippingTriggered?.Invoke());
                        return (nint)1;
                    }
                }

                // 1c. Add-on takeovers: Ctrl+Shift+Esc -> Task Manager window, Win+V -> Clipboard Manager window
                if ((_takeoverTaskMgr || _takeoverClipboard) && isDown && !_altTabActive && !_remapsPaused)
                {
                    bool ctrlDownT = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
                    bool altDownT = (info.flags & Win32Native.LLKHF_ALTDOWN) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
                    bool shiftDownT = (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                    bool winHeldT = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

                    string? target = null;
                    if (_takeoverTaskMgr && info.vkCode == Win32Native.VK_ESCAPE && ctrlDownT && shiftDownT && !altDownT && !winHeldT)
                        target = "task-manager";
                    else if (_takeoverClipboard && info.vkCode == 0x56 /* V */ && winHeldT && !ctrlDownT && !altDownT && !shiftDownT)
                        target = "clipboard-manager";

                    if (target != null)
                    {
                        if (!_swallowedVks.Add(info.vkCode))
                            return (nint)1; // key repeat while held
                        if (winHeldT)
                        {
                            // Windows saw only Win down/up: inject a mask key so releasing Win doesn't open Start.
                            _comboUsed = true;
                            Win32Native.SendMaskKey();
                        }
                        var id = target;
                        Application.Current?.Dispatcher.BeginInvoke(() => AddonTakeoverTriggered?.Invoke(id));
                        return (nint)1;
                    }
                }

                // 2. Custom Key & Shortcut Remaps (e.g. CapsLock -> Switch Input Language)
                var remaps = _remaps;
                if (!_remapsPaused && isDown && remaps.Count > 0 && !_altTabActive)
                {
                    bool ctrlDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
                    bool altDown = (info.flags & Win32Native.LLKHF_ALTDOWN) != 0 ||
                                   (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
                    bool shiftDown = (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                    bool winHeld = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                                   (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

                    foreach (var rule in remaps)
                    {
                        if (rule.TriggerVk != info.vkCode) continue;

                        bool matched = rule.ExactModifierVk
                            ? IsStandaloneModifierMatch(info.vkCode, ctrlDown, altDown, shiftDown, winHeld)
                            : (ctrlDown == rule.NeedCtrl && altDown == rule.NeedAlt && shiftDown == rule.NeedShift && winHeld == rule.NeedWin);

                        if (!matched) continue;

                        if (!_swallowedVks.Add(info.vkCode))
                            return (nint)1; // Suppress key-repeat while held

                        var releaseList = BuildHeldModList(ctrlDown, altDown, shiftDown, winHeld);
                        DispatchRemap(rule, releaseList);
                        return (nint)1;
                    }
                }

                // 3. Replace Start Menu (solo Win key press)
                if (_enabled)
                {
                    bool isWinKey = info.vkCode == Win32Native.VK_LWIN || info.vkCode == Win32Native.VK_RWIN;
                    if (isWinKey)
                    {
                        if (isDown)
                        {
                            if (!_winDown)
                            {
                                _winDown = true;
                                _winVk = info.vkCode;
                                bool otherMod =
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0 ||
                                    (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0;
                                _comboUsed = otherMod;
                            }
                        }
                        else if (isUp && _winDown && info.vkCode == _winVk)
                        {
                            bool trigger = !_comboUsed;
                            uint releasedWinVk = _winVk;
                            _winDown = false;
                            _winVk = 0;
                            _comboUsed = false;

                            if (trigger)
                            {
                                // Swallow the original Win key-up and inject VK_MASK strictly before Win key-up
                                // so Windows suppresses the Start Menu deterministically without a SendInput race.
                                Win32Native.SendMaskKeyAndReleaseWin((ushort)releasedWinVk);
                                Application.Current?.Dispatcher.BeginInvoke(() => StartMenuTriggered?.Invoke());
                                return (nint)1;
                            }
                        }
                    }
                    else if (isDown && _winDown)
                    {
                        // Preserve all Win+<key> shortcuts (Win+E, Win+L, Win+D, Win+Arrow, etc.)
                        _comboUsed = true;
                    }
                }
            }
        }
        catch { }

        return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private void DispatchRemap(CompiledRemap rule, ushort[] heldMods)
    {
        switch (rule.Action)
        {
            case "disable": return;
            case "toggle-launcher":
            case "task-switcher":
            case "open-notes":
            case "open-clipboard":
                Application.Current?.Dispatcher.BeginInvoke(() => RemapAppAction?.Invoke(rule.Action));
                return;
            case "switch-language":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(new[] { Win32Native.VK_LWIN }, Win32Native.VK_SPACE, heldMods));
                return;
            case "send-shortcut":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(rule.TargetMods, rule.TargetVk, heldMods));
                return;
            case "media-play-pause":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(Array.Empty<ushort>(), Win32Native.VK_MEDIA_PLAY_PAUSE, heldMods));
                return;
            case "media-next":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(Array.Empty<ushort>(), Win32Native.VK_MEDIA_NEXT_TRACK, heldMods));
                return;
            case "media-prev":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(Array.Empty<ushort>(), Win32Native.VK_MEDIA_PREV_TRACK, heldMods));
                return;
            case "volume-mute":
                ThreadPool.QueueUserWorkItem(_ => Win32Native.SendKeyCombo(Array.Empty<ushort>(), Win32Native.VK_VOLUME_MUTE, heldMods));
                return;
        }
    }

    private static bool IsStandaloneModifierMatch(uint vk, bool ctrlDown, bool altDown, bool shiftDown, bool winHeld)
    {
        if (vk is Win32Native.VK_RMENU or Win32Native.VK_LMENU or Win32Native.VK_MENU)
            return !ctrlDown && !shiftDown && !winHeld;
        if (vk is Win32Native.VK_RCONTROL or Win32Native.VK_LCONTROL or Win32Native.VK_CONTROL)
            return !altDown && !shiftDown && !winHeld;
        if (vk is Win32Native.VK_RSHIFT or Win32Native.VK_LSHIFT or Win32Native.VK_SHIFT)
            return !ctrlDown && !altDown && !winHeld;
        return false;
    }

    private static ushort[] BuildHeldModList(bool ctrlDown, bool altDown, bool shiftDown, bool winHeld)
    {
        var list = new List<ushort>(6);
        if (ctrlDown) { list.Add(Win32Native.VK_LCONTROL); list.Add(Win32Native.VK_RCONTROL); }
        if (altDown) { list.Add(Win32Native.VK_LMENU); list.Add(Win32Native.VK_RMENU); }
        if (shiftDown) { list.Add(Win32Native.VK_LSHIFT); list.Add(Win32Native.VK_RSHIFT); }
        if (winHeld) { list.Add(Win32Native.VK_LWIN); list.Add(Win32Native.VK_RWIN); }
        return list.ToArray();
    }

    internal static bool TryParseShortcut(string? raw, out ushort[] mods, out ushort vk, out bool exactModifierVk)
    {
        mods = Array.Empty<ushort>();
        vk = 0;
        exactModifierVk = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        var modList = new List<ushort>();
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modList.Add(Win32Native.VK_LCONTROL);
                    break;
                case "alt":
                    modList.Add(Win32Native.VK_LMENU);
                    break;
                case "shift":
                    modList.Add(Win32Native.VK_LSHIFT);
                    break;
                case "win":
                case "meta":
                    modList.Add(Win32Native.VK_LWIN);
                    break;
                default:
                    return false;
            }
        }

        var keyToken = parts[^1];
        if (!TryParseKeyToken(keyToken, out vk, out exactModifierVk))
            return false;

        mods = modList.Distinct().ToArray();
        return true;
    }

    private static bool TryParseKeyToken(string token, out ushort vk, out bool exactModifierVk)
    {
        exactModifierVk = false;
        vk = 0;
        if (string.IsNullOrWhiteSpace(token)) return false;

        switch (token.Trim().ToLowerInvariant())
        {
            case "capslock":
            case "caps":
                vk = Win32Native.VK_CAPITAL; return true;
            case "escape":
            case "esc":
                vk = Win32Native.VK_ESCAPE; return true;
            case "tab":
                vk = Win32Native.VK_TAB; return true;
            case "space":
                vk = Win32Native.VK_SPACE; return true;
            case "enter":
            case "return":
                vk = Win32Native.VK_RETURN; return true;
            case "backspace":
            case "back":
                vk = Win32Native.VK_BACK; return true;
            case "insert":
            case "ins":
                vk = Win32Native.VK_INSERT; return true;
            case "delete":
            case "del":
                vk = Win32Native.VK_DELETE; return true;
            case "home":
                vk = Win32Native.VK_HOME; return true;
            case "end":
                vk = Win32Native.VK_END; return true;
            case "pageup":
                vk = Win32Native.VK_PRIOR; return true;
            case "pagedown":
                vk = Win32Native.VK_NEXT; return true;
            case "left":
            case "arrowleft":
                vk = Win32Native.VK_LEFT; return true;
            case "up":
            case "arrowup":
                vk = Win32Native.VK_UP; return true;
            case "right":
            case "arrowright":
                vk = Win32Native.VK_RIGHT; return true;
            case "down":
            case "arrowdown":
                vk = Win32Native.VK_DOWN; return true;
            case "scrolllock":
                vk = Win32Native.VK_SCROLL; return true;
            case "rightalt":
                vk = Win32Native.VK_RMENU; exactModifierVk = true; return true;
            case "leftalt":
                vk = Win32Native.VK_LMENU; exactModifierVk = true; return true;
            case "rightctrl":
                vk = Win32Native.VK_RCONTROL; exactModifierVk = true; return true;
            case "leftctrl":
                vk = Win32Native.VK_LCONTROL; exactModifierVk = true; return true;
            case "rightshift":
                vk = Win32Native.VK_RSHIFT; exactModifierVk = true; return true;
            case "leftshift":
            case "shift":
                vk = Win32Native.VK_LSHIFT; exactModifierVk = true; return true;
            case "alt":
                vk = Win32Native.VK_LMENU; exactModifierVk = true; return true;
            case "ctrl":
            case "control":
                vk = Win32Native.VK_LCONTROL; exactModifierVk = true; return true;
        }

        var t = token.Trim();
        if (t.Length == 1)
        {
            char c = char.ToUpperInvariant(t[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = c;
                return true;
            }
        }

        if ((t.StartsWith('F') || t.StartsWith('f')) && int.TryParse(t[1..], out int fNum) && fNum is >= 1 and <= 24)
        {
            vk = (ushort)(0x70 + fNum - 1);
            return true;
        }

        return false;
    }

    private static string? FormatVkName(uint vk) => vk switch
    {
        Win32Native.VK_CONTROL or Win32Native.VK_LCONTROL or Win32Native.VK_RCONTROL => "Ctrl",
        Win32Native.VK_MENU or Win32Native.VK_LMENU or Win32Native.VK_RMENU => "Alt",
        Win32Native.VK_SHIFT or Win32Native.VK_LSHIFT or Win32Native.VK_RSHIFT => "Shift",
        Win32Native.VK_LWIN or Win32Native.VK_RWIN => "Win",
        Win32Native.VK_CAPITAL => "CapsLock",
        Win32Native.VK_SCROLL => "ScrollLock",
        Win32Native.VK_ESCAPE => "Escape",
        Win32Native.VK_TAB => "Tab",
        Win32Native.VK_SPACE => "Space",
        Win32Native.VK_RETURN => "Enter",
        Win32Native.VK_BACK => "Backspace",
        Win32Native.VK_INSERT => "Insert",
        Win32Native.VK_DELETE => "Delete",
        Win32Native.VK_HOME => "Home",
        Win32Native.VK_END => "End",
        Win32Native.VK_PRIOR => "PageUp",
        Win32Native.VK_NEXT => "PageDown",
        Win32Native.VK_LEFT => "Left",
        Win32Native.VK_UP => "Up",
        Win32Native.VK_RIGHT => "Right",
        Win32Native.VK_DOWN => "Down",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x70 + 1}",
        _ => null
    };

    public void Dispose()
    {
        _hookDispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
        if (_hookThread != Thread.CurrentThread) _hookThread?.Join(TimeSpan.FromSeconds(2));
        _hookDispatcher = null;
        _hookThread = null;
    }
}
