using RaycastPersonal.Models;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Application = System.Windows.Application;
using Clipboard = System.Windows.Clipboard;

namespace RaycastPersonal.Services;

public sealed class SnippetExpansionService : IDisposable
{
    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private Win32Native.LowLevelKeyboardProc? _proc;
    private nint _hookId;
    private readonly StringBuilder _buffer = new(64);
    private List<SnippetDto> _snippets = new();
    private bool _enabled = true;
    private bool _expanding;

    public SnippetExpansionService(DatabaseService db, ClipboardMonitorService clipboard)
    {
        _db = db;
        _clipboard = clipboard;
    }

    public void Start()
    {
        ReloadSnippets();
        _proc = HookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        _hookId = Win32Native.SetWindowsHookEx(
            Win32Native.WH_KEYBOARD_LL,
            _proc,
            Win32Native.GetModuleHandle(curMod?.ModuleName),
            0);
    }

    public void ReloadSnippets()
    {
        _enabled = (_db.GetSetting("snippetAutoExpand") ?? "true") == "true";
        _snippets = _db.GetSnippets().Where(s => s.Enabled && !string.IsNullOrEmpty(s.Keyword)).ToList();
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _enabled && !_expanding &&
            (wParam == Win32Native.WM_KEYDOWN || wParam == Win32Native.WM_SYSKEYDOWN))
        {
            var info = Marshal.PtrToStructure<Win32Native.KBDLLHOOKSTRUCT>(lParam);

            // Ignore injected keystrokes (from our own SendInput)
            if ((info.flags & Win32Native.LLKHF_INJECTED) != 0)
                return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);

            bool ctrl = (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0;
            bool alt = (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0;
            bool win = (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                       (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;

            if (ctrl || alt || win)
            {
                _buffer.Clear();
                return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            if (info.vkCode == Win32Native.VK_BACK)
            {
                if (_buffer.Length > 0) _buffer.Length -= 1;
                return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            if (info.vkCode is 0x0D or 0x09 or 0x1B or >= 0x21 and <= 0x28)
            {
                _buffer.Clear();
                return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            var ch = VkToChar(info.vkCode, info.scanCode);
            if (!string.IsNullOrEmpty(ch))
            {
                _buffer.Append(ch);
                if (_buffer.Length > 64)
                    _buffer.Remove(0, _buffer.Length - 64);

                var current = _buffer.ToString();
                var match = _snippets.FirstOrDefault(s => current.EndsWith(s.Keyword, StringComparison.Ordinal));
                if (match != null)
                {
                    _buffer.Clear();
                    _expanding = true;
                    // Run asynchronously right after this key finishes processing so the trigger char is erased cleanly
                    Application.Current?.Dispatcher.BeginInvoke(async () =>
                    {
                        try
                        {
                            await Task.Delay(20);
                            await ExpandSnippetAsync(match);
                        }
                        finally
                        {
                            _expanding = false;
                        }
                    });
                }
            }
        }

        return Win32Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private async Task ExpandSnippetAsync(SnippetDto snippet)
    {
        var (resolved, leftOffset) = ResolvePlaceholders(snippet.Content);
        string? previousClip = null;
        try
        {
            if (Clipboard.ContainsText())
                previousClip = Clipboard.GetText();
        }
        catch { }

        _clipboard.SuppressNextUpdate();
        try { Clipboard.SetText(resolved); }
        catch { return; }

        Win32Native.SendBackspaceCount(snippet.Keyword.Length);
        await Task.Delay(35);
        Win32Native.SendKeyStroke(Win32Native.VK_V, ctrl: true);

        if (leftOffset > 0)
        {
            await Task.Delay(30);
            Win32Native.SendLeftArrowCount(leftOffset);
        }

        if (previousClip != null)
        {
            await Task.Delay(250);
            _clipboard.SuppressNextUpdate();
            try { Clipboard.SetText(previousClip); } catch { }
        }
    }

    public static (string Text, int CursorLeftOffset) ResolvePlaceholders(string template)
    {
        string clipboardText = "";
        try
        {
            if (Clipboard.ContainsText())
                clipboardText = Clipboard.GetText();
        }
        catch { }

        var now = DateTime.Now;
        var text = template
            .Replace("{date}", now.ToString("yyyy-MM-dd"))
            .Replace("{time}", now.ToString("HH:mm"))
            .Replace("{datetime}", now.ToString("yyyy-MM-ddTHH:mm:ss"))
            .Replace("{day}", now.ToString("dddd"))
            .Replace("{uuid}", Guid.NewGuid().ToString())
            .Replace("{clipboard}", clipboardText);

        // Support {date +Nd} / {date -Nd}
        text = Regex.Replace(text, @"\{date\s*([+-]\d+)d\}", m =>
        {
            int days = int.Parse(m.Groups[1].Value);
            return now.AddDays(days).ToString("yyyy-MM-dd");
        });

        int cursorIdx = text.IndexOf("{cursor}", StringComparison.Ordinal);
        if (cursorIdx >= 0)
        {
            int afterLen = text.Length - (cursorIdx + "{cursor}".Length);
            text = text.Remove(cursorIdx, "{cursor}".Length);
            return (text, afterLen);
        }

        return (text, 0);
    }

    private static string VkToChar(uint vk, uint scan)
    {
        var keyState = new byte[256];
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0)
            keyState[Win32Native.VK_SHIFT] = 0x80;

        var sb = new StringBuilder(4);
        int rc = Win32Native.ToUnicode(vk, scan, keyState, sb, sb.Capacity, 0);
        return rc > 0 ? sb.ToString() : "";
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
