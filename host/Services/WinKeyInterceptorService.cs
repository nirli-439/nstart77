using System.Diagnostics;
using System.Runtime.InteropServices;
using Application = System.Windows.Application;

namespace RaycastPersonal.Services;

public sealed class WinKeyInterceptorService : IDisposable
{
    private readonly DatabaseService _db;
    private Win32Native.LowLevelKeyboardProc? _proc;
    private nint _hookId;

    private bool _enabled = true;
    private bool _altTabEnabled = true;
    private bool _winDown;
    private uint _winVk;
    private bool _comboUsed;
    private bool _altTabActive;

    public bool IsEnabled => _enabled;
    public bool IsAltTabEnabled => _altTabEnabled;
    public bool IsAltTabActive => _altTabActive;

    public event Action? StartMenuTriggered;
    public event Action<bool>? AltTabTriggered;
    public event Action<int>? AltTabStepped;
    public event Action<int>? AltTabSelectIndex;
    public event Action? AltTabCommitted;
    public event Action? AltTabCancelled;

    public WinKeyInterceptorService(DatabaseService db)
    {
        _db = db;
    }

    public void Start()
    {
        _enabled = (_db.GetSetting("replaceStartMenu") ?? "true") == "true";
        _altTabEnabled = (_db.GetSetting("replaceAltTab") ?? "true") == "true";
        _proc = HookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        _hookId = Win32Native.SetWindowsHookEx(
            Win32Native.WH_KEYBOARD_LL,
            _proc,
            Win32Native.GetModuleHandle(curMod?.ModuleName),
            0);
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _winDown = false;
        _comboUsed = false;
    }

    public void SetAltTabEnabled(bool enabled)
    {
        _altTabEnabled = enabled;
        _altTabActive = false;
    }

    public void CancelAltTabSession()
    {
        _altTabActive = false;
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);

                // Ignore injected keystrokes (including our own VK_MASK)
                if ((info.flags & Win32Native.LLKHF_INJECTED) != 0)
                    return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);

                int msg = wParam.ToInt32();
                bool isDown = msg == Win32Native.WM_KEYDOWN || msg == Win32Native.WM_SYSKEYDOWN;
                bool isUp = msg == Win32Native.WM_KEYUP || msg == Win32Native.WM_SYSKEYUP;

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

                // 2. Replace Start Menu (solo Win key press)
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
                            _winDown = false;
                            _winVk = 0;
                            _comboUsed = false;

                            if (trigger)
                            {
                                // Inject an unassigned mask key before Win key-up so Windows suppresses the Start Menu cleanly
                                Win32Native.SendMaskKey();
                                Application.Current?.Dispatcher.BeginInvoke(() => StartMenuTriggered?.Invoke());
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

    public void Dispose()
    {
        if (_hookId != 0)
        {
            Win32Native.UnhookWindowsHookEx(_hookId);
            _hookId = 0;
        }
    }
}
