using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace RaycastPersonal.Models
{
    public sealed class KeyRemapDto
    {
        public string Trigger { get; set; } = "";
        public string Action { get; set; } = "";
        public string Target { get; set; } = "";
        public bool Enabled { get; set; }
    }
}

namespace RaycastPersonal.Services
{
    public sealed record SplashAppearance(bool Enabled, bool Minimal, bool IsLight,
        System.Windows.Media.Color Background, System.Windows.Media.Color Foreground, System.Windows.Media.Color Accent);
    public static class SplashThemeResolver
    {
        public static SplashAppearance Default { get; } = new(true, false, false,
            System.Windows.Media.Colors.Black, System.Windows.Media.Colors.White, System.Windows.Media.Colors.Red);
    }

    public sealed class DatabaseService
    {
        public Dictionary<string, string> Settings { get; } = new();
        public string DataDirectory => System.IO.Path.GetTempPath();
        public string? GetSetting(string key) => Settings.GetValueOrDefault(key);
    }

#if !NATIVE_SMOKE
    // Native boundary only: runs the production hook/parser/remap implementation
    // without sending keystrokes to the user's desktop or accessing their data.
    internal static class Win32Native
    {
        public const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101,
            WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        public const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
        public const ushort VK_BACK = 8, VK_TAB = 9, VK_RETURN = 13, VK_ESCAPE = 27,
            VK_CAPITAL = 20, VK_SPACE = 32, VK_PRIOR = 33, VK_NEXT = 34,
            VK_END = 35, VK_HOME = 36, VK_LEFT = 37, VK_UP = 38, VK_RIGHT = 39,
            VK_DOWN = 40, VK_INSERT = 45, VK_DELETE = 46, VK_CONTROL = 17,
            VK_LCONTROL = 162, VK_RCONTROL = 163, VK_SHIFT = 16, VK_LSHIFT = 160,
            VK_RSHIFT = 161, VK_MENU = 18, VK_LMENU = 164, VK_RMENU = 165,
            VK_LWIN = 91, VK_RWIN = 92, VK_SCROLL = 145, VK_VOLUME_MUTE = 173,
            VK_MEDIA_NEXT_TRACK = 176, VK_MEDIA_PREV_TRACK = 177, VK_MEDIA_PLAY_PAUSE = 179;
        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode, scanCode, flags, time;
            public nint dwExtraInfo;
        }
        public delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);
        public static Dispatcher OwnerDispatcher = null!;
        public static LowLevelKeyboardProc Callback = null!;
        public static readonly HashSet<ushort> Held = new();
        public static readonly ConcurrentQueue<(ushort[] Mods, ushort Key)> Combos = new();
        public static readonly AutoResetEvent Sent = new(false);
        public static bool Unhooked;
        public static bool BlockInput;
        public static nint CurrentLayout;
        public static nint LayoutAfterSend;
        public static readonly nint SyntheticInputMarker = new(0x4E533737);

        public static nint SetWindowsHookEx(int type, LowLevelKeyboardProc callback, nint module, uint thread)
        {
            OwnerDispatcher = Dispatcher.CurrentDispatcher;
            Callback = callback;
            return 1;
        }
        public static bool UnhookWindowsHookEx(nint hook) { Unhooked = true; return true; }
        public static nint GetModuleHandle(string? name) => 1;
        public static nint GetForegroundWindow() => 1;
        public static uint GetWindowThreadProcessId(nint window, out uint process) { process = 1; return 1; }
        public static nint GetKeyboardLayout(uint thread) => CurrentLayout;
        public static nint CallNextHookEx(nint hook, int code, nint message, nint data) => 0;
        public static short GetAsyncKeyState(ushort key) => Held.Contains(key) ? unchecked((short)0x8000) : (short)0;
        public static void SendMaskKey() { }
        public static void SendMaskKeyAndReleaseWin(ushort key) { }
        public static void SendKeyCombo(ushort[] mods, ushort key, ushort[]? held = null)
        {
            if (LayoutAfterSend != 0) CurrentLayout = LayoutAfterSend;
            Combos.Enqueue((mods, key));
            Sent.Set();
        }
        public static bool TrySendKeyCombo(ushort[] mods, ushort key, ushort[]? held, out int error)
        {
            error = BlockInput ? 5 : 0;
            if (BlockInput) return false;
            SendKeyCombo(mods, key, held);
            return true;
        }
        public static nint Deliver(ushort key, bool down, uint flags = 0, nint extraInfo = 0) => OwnerDispatcher.Invoke(() =>
        {
            var data = Marshal.AllocHGlobal(Marshal.SizeOf<KBDLLHOOKSTRUCT>());
            try
            {
                Marshal.StructureToPtr(new KBDLLHOOKSTRUCT { vkCode = key, flags = flags, dwExtraInfo = extraInfo }, data, false);
                return Callback(0, down ? WM_KEYDOWN : WM_KEYUP, data);
            }
            finally { Marshal.FreeHGlobal(data); }
        });
    }
#endif
}
