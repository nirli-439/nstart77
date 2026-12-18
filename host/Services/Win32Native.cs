using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace RaycastPersonal.Services;

internal static class Win32Native
{
    public const int ASFW_ANY = -1;

    public const int THREAD_MODE_BACKGROUND_BEGIN = 0x00010000;
    public const int THREAD_MODE_BACKGROUND_END = 0x00020000;
    [DllImport("kernel32.dll")]
    public static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")]
    public static extern bool SetThreadPriority(IntPtr hThread, int nPriority);
    /// <summary>Lets the next launched process take the foreground (the launcher hides right after).</summary>
    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int dwProcessId);

    public const int WM_HOTKEY = 0x0312;
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;
    public const int WM_SETTINGCHANGE = 0x001A;
    public const int WM_CLOSE = 0x0010;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    public const int SW_HIDE = 0;
    public const int SW_SHOWNORMAL = 1;
    public const int SW_SHOWMINIMIZED = 2;
    public const int SW_SHOWMAXIMIZED = 3;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;

    public const uint WM_NCLBUTTONDOWN = 0x00A1;
    public const nint HTCAPTION = 2;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public static readonly nint HWND_TOPMOST = new(-1);
    public static readonly nint HWND_NOTOPMOST = new(-2);

    public const int GWL_EXSTYLE = -20;
    public const nint WS_EX_TOPMOST = 0x00000008;
    public const nint WS_EX_TOOLWINDOW = 0x00000080;
    public const nint WS_EX_APPWINDOW = 0x00040000;
    public const nint WS_EX_NOACTIVATE = 0x08000000;
    public const uint GW_OWNER = 4;

    public const int DWMWA_CLOAKED = 14;
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    public const int DWMWCP_ROUND = 2;
    public const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

    public const int WH_KEYBOARD_LL = 13;
    public const uint LLKHF_INJECTED = 0x10;
    public const uint LLKHF_ALTDOWN = 0x20;

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    public const uint INPUT_MOUSE = 0;
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_UNICODE = 0x0004;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;

    public const ushort VK_BACK = 0x08;
    public const ushort VK_TAB = 0x09;
    public const ushort VK_RETURN = 0x0D;
    public const ushort VK_ESCAPE = 0x1B;
    public const ushort VK_CAPITAL = 0x14;
    public const ushort VK_SPACE = 0x20;
    public const ushort VK_PRIOR = 0x21;
    public const ushort VK_NEXT = 0x22;
    public const ushort VK_END = 0x23;
    public const ushort VK_HOME = 0x24;
    public const ushort VK_LEFT = 0x25;
    public const ushort VK_UP = 0x26;
    public const ushort VK_RIGHT = 0x27;
    public const ushort VK_DOWN = 0x28;
    public const ushort VK_INSERT = 0x2D;
    public const ushort VK_DELETE = 0x2E;
    public const ushort VK_CONTROL = 0x11;
    public const ushort VK_LCONTROL = 0xA2;
    public const ushort VK_RCONTROL = 0xA3;
    public const ushort VK_SHIFT = 0x10;
    public const ushort VK_LSHIFT = 0xA0;
    public const ushort VK_RSHIFT = 0xA1;
    public const ushort VK_MENU = 0x12;
    public const ushort VK_LMENU = 0xA4;
    public const ushort VK_RMENU = 0xA5;
    public const ushort VK_LWIN = 0x5B;
    public const ushort VK_RWIN = 0x5C;
    public const ushort VK_SCROLL = 0x91;
    public const ushort VK_MASK = 0xE8;
    public const ushort VK_V = 0x56;
    public const ushort VK_VOLUME_MUTE = 0xAD;
    public const ushort VK_VOLUME_DOWN = 0xAE;
    public const ushort VK_VOLUME_UP = 0xAF;
    public const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
    public const ushort VK_MEDIA_PREV_TRACK = 0xB1;
    public const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;

    public const uint SHERB_NOCONFIRMATION = 0x00000001;
    public const uint SHERB_NOPROGRESSUI = 0x00000002;
    public const uint SHERB_NOSOUND = 0x00000004;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    public delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);
    public delegate bool MonitorEnumDelegate(nint hMonitor, nint hdcMonitor, ref RECT lprcMonitor, nint dwData);
    public delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AddClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RemoveClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowPlacement(nint hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern nint GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    public static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern nint MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    public static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumDelegate lpfnEnum, nint dwData);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(nint hwnd, int attr, out RECT pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    public static extern int DwmGetWindowAttributeInt(nint hwnd, int attr, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(nint hWnd, uint Msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint hWnd, uint uCmd);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

    public static nint GetWindowExStyle(nint hWnd)
    {
        try
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, GWL_EXSTYLE) : GetWindowLong32(hWnd, GWL_EXSTYLE);
        }
        catch
        {
            return 0;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(nint hhk);

    public const int WM_INPUT = 0x00FF;
    public const uint RIDEV_INPUTSINK = 0x00000100;

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public nint hwndTarget;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    public static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern int ToUnicode(uint wVirtKey, uint wScanCode, byte[] lpKeyState, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff, int cchBuff, uint wFlags);

    [DllImport("user32.dll")]
    public static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    public static extern bool LockWorkStation();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ExitWindowsEx(uint uFlags, uint dwReason);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHEmptyRecycleBin(nint hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint SendMessageTimeout(nint hWnd, uint Msg, nint wParam, string lParam, uint fuFlags, uint uTimeout, out nint lpdwResult);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern nint SendMessage(nint hWnd, uint Msg, nint wParam, nint lParam);

    public static nint FindVisibleWindowByProcessName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;
        var pids = System.Diagnostics.Process.GetProcessesByName(processName)
            .Select(p => (uint)p.Id)
            .ToHashSet();
        if (pids.Count == 0) return 0;
        nint found = 0;
        EnumWindows((hwnd, lParam) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
                GetWindowThreadProcessId(hwnd, out var pid);
                if (pids.Contains(pid))
                {
                    found = hwnd;
                    return false;
                }
            }
            catch { }
            return true;
        }, 0);
        return found;
    }

    public static void SendMaskKey()
    {
        var inputs = new[] { MakeKey(VK_MASK, false), MakeKey(VK_MASK, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void SendMaskKeyAndReleaseWin(ushort winVk)
    {
        var inputs = new[] { MakeKey(VK_MASK, false), MakeKey(VK_MASK, true), MakeKey(winVk, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void SendKeyStroke(ushort vk, bool ctrl = false)
    {
        var inputs = new List<INPUT>();
        if (ctrl)
            inputs.Add(MakeKey(VK_CONTROL, false));
        inputs.Add(MakeKey(vk, false));
        inputs.Add(MakeKey(vk, true));
        if (ctrl)
            inputs.Add(MakeKey(VK_CONTROL, true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    public static void SendKeyCombo(ushort[] modifiers, ushort vk, ushort[]? releaseHeldMods = null)
        => TrySendKeyCombo(modifiers, vk, releaseHeldMods, out _);

    // Mark our input so a CapsLock target cannot recursively trigger its own remap.
    internal static readonly nint SyntheticInputMarker = new(0x4E533737);

    public static bool TrySendKeyCombo(ushort[] modifiers, ushort vk, ushort[]? releaseHeldMods, out int error)
    {
        var inputs = new List<INPUT>();
        if (releaseHeldMods != null)
        {
            foreach (var held in releaseHeldMods)
            {
                if (!modifiers.Contains(held))
                    inputs.Add(MakeKey(held, true));
            }
        }
        foreach (var mod in modifiers)
            inputs.Add(MakeKey(mod, false));
        inputs.Add(MakeKey(vk, false));
        inputs.Add(MakeKey(vk, true));
        for (int i = modifiers.Length - 1; i >= 0; i--)
            inputs.Add(MakeKey(modifiers[i], true));
        var sent = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        error = sent == inputs.Count ? 0 : Marshal.GetLastWin32Error();
        return sent == inputs.Count;
    }

    public static void SwitchInputLanguage() => SendKeyCombo(new[] { VK_LWIN }, VK_SPACE);

    public static void SendBackspaceCount(int count)
    {
        if (count <= 0) return;
        var inputs = new List<INPUT>(count * 2);
        for (int i = 0; i < count; i++)
        {
            inputs.Add(MakeKey(VK_BACK, false));
            inputs.Add(MakeKey(VK_BACK, true));
        }
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    public static void SendLeftArrowCount(int count)
    {
        if (count <= 0) return;
        var inputs = new List<INPUT>(count * 2);
        for (int i = 0; i < count; i++)
        {
            inputs.Add(MakeKey(VK_LEFT, false));
            inputs.Add(MakeKey(VK_LEFT, true));
        }
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    public static async Task SendKeyComboReliableAsync(ushort[] modifiers, ushort vk)
    {
        int size = Marshal.SizeOf<INPUT>();
        foreach (var mod in modifiers)
        {
            var down = new[] { MakeKey(mod, false) };
            SendInput(1, down, size);
            await Task.Delay(18);
        }

        var keyDown = new[] { MakeKey(vk, false) };
        SendInput(1, keyDown, size);
        await Task.Delay(32);

        var keyUp = new[] { MakeKey(vk, true) };
        SendInput(1, keyUp, size);
        await Task.Delay(18);

        for (int i = modifiers.Length - 1; i >= 0; i--)
        {
            var up = new[] { MakeKey(modifiers[i], true) };
            SendInput(1, up, size);
            await Task.Delay(12);
        }
    }

    public static void ClickScreenPointAndRestore(int x, int y)
    {
        GetCursorPos(out var prev);
        try
        {
            SetCursorPos(x, y);
            int size = Marshal.SizeOf<INPUT>();
            var inputs = new[]
            {
                new INPUT
                {
                    type = INPUT_MOUSE,
                    u = new INPUTUNION { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN } }
                },
                new INPUT
                {
                    type = INPUT_MOUSE,
                    u = new INPUTUNION { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP } }
                }
            };
            SendInput((uint)inputs.Length, inputs, size);
        }
        finally
        {
            SetCursorPos(prev.X, prev.Y);
        }
    }

    private static INPUT MakeKey(ushort vk, bool keyUp)
    {
        ushort scan = (ushort)MapVirtualKey(vk, 0);
        uint flags = keyUp ? KEYEVENTF_KEYUP : 0;
        if (vk is VK_LWIN or VK_RWIN)
            flags |= KEYEVENTF_EXTENDEDKEY;
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new INPUTUNION
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = SyntheticInputMarker
                }
            }
        };
    }

    public static void ApplyWindowDwmStyle(nint hwnd, bool dark)
    {
        if (hwnd == 0) return;
        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int darkVal = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
        int borderColor = dark ? 0x00403A3A : 0x00DCDCE0;
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(nint hObject);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_LARGEICON = 0x000000000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern nint SHGetFileInfo(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE
    {
        public int cx;
        public int cy;
    }

    [Flags]
    public enum SIIGBF
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_MEMORYONLY = 0x02,
        SIIGBF_ICONONLY = 0x04,
        SIIGBF_THUMBNAILONLY = 0x08,
        SIIGBF_INCACHEONLY = 0x10,
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    public interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out nint phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHCreateItemFromParsingName(
        string pszPath,
        nint pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    public static readonly Guid IID_IShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    public static void ForceForeground(nint targetHwnd)
    {
        if (targetHwnd == 0 || !IsWindow(targetHwnd)) return;
        if (IsIconic(targetHwnd))
            ShowWindow(targetHwnd, SW_RESTORE);

        var fg = GetForegroundWindow();
        if (fg == targetHwnd) return;

        uint fgThread = fg != 0 ? GetWindowThreadProcessId(fg, out _) : 0;
        uint curThread = GetCurrentThreadId();
        if (fgThread != 0 && fgThread != curThread)
        {
            bool attached = AttachThreadInput(curThread, fgThread, true);
            try
            {
                BringWindowToTop(targetHwnd);
                SetForegroundWindow(targetHwnd);
            }
            finally
            {
                if (attached)
                    AttachThreadInput(curThread, fgThread, false);
            }
        }
        else
        {
            BringWindowToTop(targetHwnd);
            SetForegroundWindow(targetHwnd);
        }
    }

    // ==================== SHELL LINK & UWP ACTIVATION ====================

    public enum ActivateOptions
    {
        None = 0x00000000,
    }

    [ComImport]
    [Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication(
            [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments,
            ActivateOptions options,
            out uint processId);
    }

    private static readonly Guid CLSID_ApplicationActivationManager = new("45BA127D-10A8-46EA-8AB7-56EA9078943C");
    private static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");

    public static bool TryActivateWindowsApp(string appUserModelId, out string? error)
    {
        bool ok = false;
        string? errMsg = null;
        var thread = new Thread(() =>
        {
            IApplicationActivationManager? mgr = null;
            try
            {
                var t = Type.GetTypeFromCLSID(CLSID_ApplicationActivationManager);
                if (t == null) { errMsg = "ApplicationActivationManager CLSID missing"; return; }
                mgr = Activator.CreateInstance(t) as IApplicationActivationManager;
                if (mgr == null) { errMsg = "Failed to instantiate IApplicationActivationManager"; return; }
                int hr = mgr.ActivateApplication(appUserModelId, null, ActivateOptions.None, out _);
                if (hr == 0)
                    ok = true;
                else
                    errMsg = $"ActivateApplication HRESULT 0x{hr:X8}";
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }
            finally
            {
                if (mgr != null) Marshal.ReleaseComObject(mgr);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(3000);
        error = errMsg;
        return ok;
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, nint pfd, uint fFlags);
        [PreserveSig] int GetIDList(out nint ppidl);
        [PreserveSig] int SetIDList(nint pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out short pwHotkey);
        [PreserveSig] int SetHotkey(short wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public nint ptr1;
        public nint ptr2;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new()
    {
        fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        pid = 5
    };

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetShortcutTargetW(
        string szShortcutTarget,
        StringBuilder szProductCode,
        StringBuilder szFeatureId,
        StringBuilder szComponentCode);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiGetComponentPathW(
        string szProduct,
        string szComponent,
        StringBuilder lpPathBuf,
        ref int pcchBuf);

    private static bool TryResolveMsiShortcut(string lnkPath, out string? resolvedTarget)
    {
        resolvedTarget = null;
        try
        {
            var product = new StringBuilder(64);
            var feature = new StringBuilder(64);
            var component = new StringBuilder(64);
            if (MsiGetShortcutTargetW(lnkPath, product, feature, component) != 0)
                return false;

            var pathBuf = new StringBuilder(1024);
            int len = pathBuf.Capacity;
            int state = MsiGetComponentPathW(product.ToString(), component.ToString(), pathBuf, ref len);
            if ((state == 3 || state == 4 || state == 5) && pathBuf.Length > 0)
            {
                var candidate = pathBuf.ToString().TrimEnd('\0');
                if (System.IO.File.Exists(candidate))
                    resolvedTarget = candidate;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public readonly record struct ShortcutInfo(string TargetPath, string Arguments, string WorkingDirectory, string IconLocation, string? AppUserModelId);

    public static ShortcutInfo ResolveShortcut(string lnkPath)
    {
        string target = "", args = "", workDir = "", iconLoc = "";
        string? aumid = null;
        IShellLinkW? link = null;
        try
        {
            var t = Type.GetTypeFromCLSID(CLSID_ShellLink);
            if (t == null) return new ShortcutInfo(target, args, workDir, iconLoc, aumid);
            link = Activator.CreateInstance(t) as IShellLinkW;
            if (link is IPersistFile pf && pf.Load(lnkPath, 0) == 0)
            {
                var sb = new StringBuilder(1024);
                if (link.GetPath(sb, sb.Capacity, 0, 0) == 0) target = sb.ToString();

                sb.Clear();
                if (link.GetArguments(sb, sb.Capacity) == 0) args = sb.ToString();

                sb.Clear();
                if (link.GetWorkingDirectory(sb, sb.Capacity) == 0) workDir = sb.ToString();

                sb.Clear();
                if (link.GetIconLocation(sb, sb.Capacity, out _) == 0) iconLoc = sb.ToString();

                if (link is IPropertyStore ps)
                {
                    var pk = PKEY_AppUserModel_ID;
                    if (ps.GetValue(ref pk, out var pv) == 0)
                    {
                        try
                        {
                            if (pv.vt == 31 && pv.ptr1 != 0) // VT_LPWSTR
                                aumid = Marshal.PtrToStringUni(pv.ptr1);
                        }
                        finally
                        {
                            PropVariantClear(ref pv);
                        }
                    }
                }
            }

            // MSI advertised shortcuts return a non-runnable icon stub under %SystemRoot%\Installer\ from IShellLink.GetPath.
            // Resolve the real component executable via MSI APIs, or fall back to launching the .lnk file directly.
            var installerDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer") + System.IO.Path.DirectorySeparatorChar;
            bool isMsiAdvertised = TryResolveMsiShortcut(lnkPath, out var msiTarget);
            if (isMsiAdvertised)
            {
                target = !string.IsNullOrWhiteSpace(msiTarget) ? msiTarget : lnkPath;
            }
            else if (!string.IsNullOrWhiteSpace(target) &&
                     target.StartsWith(installerDir, StringComparison.OrdinalIgnoreCase))
            {
                target = lnkPath;
            }
        }
        catch { }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
        }
        return new ShortcutInfo(target, args, workDir, iconLoc, aumid);
    }

    // ==================== 32BPP ALPHA BITMAP HELPER ====================

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint hObject, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    public static Bitmap BitmapFromHBitmapWithAlpha(nint hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out var bm) != 0 &&
            bm.bmWidth > 0 && bm.bmHeight > 0 && bm.bmBitsPixel == 32)
        {
            int w = bm.bmWidth;
            int h = bm.bmHeight;
            var pixels = new byte[w * h * 4];
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            };

            nint hdc = GetDC(0);
            try
            {
                if (GetDIBits(hdc, hBitmap, 0, (uint)h, pixels, ref bmi, 0) != 0)
                {
                    bool hasAlpha = false;
                    for (int i = 3; i < pixels.Length; i += 4)
                    {
                        if (pixels[i] != 0) { hasAlpha = true; break; }
                    }

                    if (hasAlpha)
                    {
                        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            Marshal.Copy(pixels, 0, bd.Scan0, pixels.Length);
                        }
                        finally
                        {
                            bmp.UnlockBits(bd);
                        }
                        return bmp;
                    }
                }
            }
            finally
            {
                ReleaseDC(0, hdc);
            }
        }

        return Image.FromHbitmap(hBitmap);
    }

    // ==================== SYSTEM STATS, SUSPEND, ECO MODE & TCP TABLE ====================

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out long lpIdleTime, out long lpKernelTime, out long lpUserTime);

    public const uint PROCESS_SUSPEND_RESUME = 0x0800;
    public const uint PROCESS_SET_INFORMATION = 0x0200;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(nint hObject);

    [DllImport("ntdll.dll")]
    public static extern int NtSuspendProcess(nint processHandle);

    [DllImport("ntdll.dll")]
    public static extern int NtResumeProcess(nint processHandle);

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    public const int ProcessPowerThrottling = 4;
    public const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetProcessInformation(
        nint hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        int processInformationSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint dwState;
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwRemoteAddr;
        public uint dwRemotePort;
        public int dwOwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        nint pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    public static Dictionary<int, List<(string RemoteAddress, int RemotePort, string State)>> GetTcpConnectionsByPid()
    {
        var map = new Dictionary<int, List<(string, int, string)>>();
        int size = 0;
        const int AF_INET = 2;
        const int TCP_TABLE_OWNER_PID_ALL = 5;

        _ = GetExtendedTcpTable(0, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        if (size <= 4) return map;

        nint buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0)
                return map;

            int numEntries = Marshal.ReadInt32(buf);
            nint rowPtr = buf + 4;
            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (int i = 0; i < numEntries; i++)
            {
                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                rowPtr += rowSize;

                int port = (int)(((row.dwRemotePort & 0xFF) << 8) | ((row.dwRemotePort >> 8) & 0xFF));
                var ip = new System.Net.IPAddress(BitConverter.GetBytes(row.dwRemoteAddr)).ToString();
                if (ip == "0.0.0.0" && port == 0 && row.dwState == 2) continue; // skip 0.0.0.0 LISTEN noise if desired, or keep non-empty

                var state = row.dwState switch
                {
                    1 => "CLOSED",
                    2 => "LISTEN",
                    3 => "SYN_SENT",
                    4 => "SYN_RCVD",
                    5 => "ESTABLISHED",
                    6 => "FIN_WAIT1",
                    7 => "FIN_WAIT2",
                    8 => "CLOSE_WAIT",
                    9 => "CLOSING",
                    10 => "LAST_ACK",
                    11 => "TIME_WAIT",
                    12 => "DELETE_TCB",
                    _ => "OTHER"
                };

                if (!map.TryGetValue(row.dwOwningPid, out var list))
                {
                    list = new List<(string, int, string)>();
                    map[row.dwOwningPid] = list;
                }
                if (list.Count < 40)
                    list.Add((ip, port, state));
            }
        }
        catch { }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return map;
    }
}
