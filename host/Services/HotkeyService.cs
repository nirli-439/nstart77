using RaycastPersonal.Models;
using System.Windows.Forms;
using System.Windows.Interop;

namespace RaycastPersonal.Services;

public sealed class HotkeyService : IDisposable
{
    private readonly DatabaseService _db;
    private HwndSource? _hwndSource;
    private int _nextId = 1000;

    private readonly Dictionary<int, string> _idToAction = new();
    private readonly Dictionary<string, int> _actionToId = new();

    public event Action<string>? HotkeyPressed;
    public event Action<HotkeyStatusDto>? StatusChanged;

    public HotkeyStatusDto CurrentStatus { get; private set; } = new();

    public HotkeyService(DatabaseService db)
    {
        _db = db;
    }

    public void Initialize()
    {
        var parameters = new HwndSourceParameters("RaycastPersonalHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        ReloadAllHotkeys();
    }

    public void ReloadAllHotkeys()
    {
        if (_hwndSource == null) return;
        UnregisterAll();

        var requestedLauncher = _db.GetSetting("launcherHotkey") ?? "Alt+Space";
        // Simple mode keeps only the launcher and clipboard hotkeys; Floating Notes and Dictation stay unregistered.
        var simple = App.SimpleMode;
        var notesHotkey = simple ? "None" : _db.GetSetting("notesHotkey") ?? "Alt+Shift+N";
        var clipboardHotkey = _db.GetSetting("clipboardHotkey") ?? "Alt+Shift+V";

        var status = new HotkeyStatusDto
        {
            RequestedLauncherHotkey = requestedLauncher,
            ActiveLauncherHotkey = string.IsNullOrWhiteSpace(requestedLauncher) ? "None" : requestedLauncher,
            NotesHotkey = notesHotkey,
            ClipboardHotkey = clipboardHotkey,
            FallbackUsed = false
        };

        if (!string.IsNullOrWhiteSpace(requestedLauncher) &&
            !string.Equals(requestedLauncher, "None", StringComparison.OrdinalIgnoreCase) &&
            !TryRegister("launcher:toggle", requestedLauncher))
        {
            // Crucial pitfall handling: if another app (e.g. Raycast 2.14.0) holds Alt+Space, fall back automatically
            var fallback = requestedLauncher.Equals("Ctrl+Alt+Space", StringComparison.OrdinalIgnoreCase)
                ? "Ctrl+Shift+Space"
                : "Ctrl+Alt+Space";

            if (TryRegister("launcher:toggle", fallback))
            {
                status.ActiveLauncherHotkey = fallback;
                status.FallbackUsed = true;
                status.ConflictMessage = $"{requestedLauncher} is already in use by another app. Using {fallback} instead (change in Settings).";
            }
            else
            {
                status.ActiveLauncherHotkey = "None";
                status.FallbackUsed = true;
                status.ConflictMessage = $"{requestedLauncher} and {fallback} are both in use. Open Settings from the tray icon to assign a custom hotkey.";
            }
        }

        if (!simple) TryRegister("notes:toggle", notesHotkey);
        TryRegister("clipboard:open", clipboardHotkey);

        // Local dictation (Whisper): "None"/empty or dictationEnabled=false disables it; a taken combo is reported, never fatal.
        var dictationEnabled = !simple && (_db.GetSetting(DictationService.EnabledKey) ?? "true") != "false";
        var dictationHotkey = (_db.GetSetting(DictationService.HotkeyKey) ?? DictationService.DefaultHotkey).Trim();
        status.DictationHotkey = !dictationEnabled || string.IsNullOrWhiteSpace(dictationHotkey) ? "None" : dictationHotkey;
        if (dictationEnabled &&
            !string.IsNullOrWhiteSpace(dictationHotkey) &&
            !string.Equals(dictationHotkey, "None", StringComparison.OrdinalIgnoreCase) &&
            !TryRegister(DictationService.HotkeyAction, dictationHotkey))
        {
            status.DictationConflict = TryParseHotkey(dictationHotkey, out _, out _)
                ? $"{dictationHotkey} is already in use by another app. Pick a different dictation hotkey."
                : $"\"{dictationHotkey}\" isn't a valid hotkey (it needs a modifier and a key).";
        }

        // Per-command custom global hotkeys
        foreach (var ov in _db.GetCommandOverrides())
        {
            if (ov.Enabled && !string.IsNullOrWhiteSpace(ov.Hotkey))
            {
                TryRegister($"cmd:{ov.CommandId}", ov.Hotkey!);
            }
        }

        CurrentStatus = status;
        StatusChanged?.Invoke(status);
    }

    private bool TryRegister(string actionKey, string hotkeyStr)
    {
        if (_hwndSource == null || string.IsNullOrWhiteSpace(hotkeyStr)) return false;
        if (!TryParseHotkey(hotkeyStr, out uint modifiers, out uint vk)) return false;

        int id = ++_nextId;
        if (Win32Native.RegisterHotKey(_hwndSource.Handle, id, modifiers | Win32Native.MOD_NOREPEAT, vk))
        {
            _idToAction[id] = actionKey;
            _actionToId[actionKey] = id;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Registers a short-lived hotkey (e.g. Esc while dictating; modifiers may be 0). Released with
    /// <see cref="UnregisterTransient"/>; a full reload also drops it.
    /// </summary>
    public bool RegisterTransient(string actionKey, uint modifiers, uint vk)
    {
        if (_hwndSource == null || vk == 0) return false;
        if (_actionToId.ContainsKey(actionKey)) return true;
        int id = ++_nextId;
        if (!Win32Native.RegisterHotKey(_hwndSource.Handle, id, modifiers | Win32Native.MOD_NOREPEAT, vk)) return false;
        _idToAction[id] = actionKey;
        _actionToId[actionKey] = id;
        return true;
    }

    public void UnregisterTransient(string actionKey)
    {
        if (_hwndSource == null || !_actionToId.TryGetValue(actionKey, out var id)) return;
        Win32Native.UnregisterHotKey(_hwndSource.Handle, id);
        _actionToId.Remove(actionKey);
        _idToAction.Remove(id);
    }

    private void UnregisterAll()
    {
        if (_hwndSource == null) return;
        foreach (var id in _idToAction.Keys)
        {
            Win32Native.UnregisterHotKey(_hwndSource.Handle, id);
        }
        _idToAction.Clear();
        _actionToId.Clear();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Native.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_idToAction.TryGetValue(id, out var action))
            {
                handled = true;
                HotkeyPressed?.Invoke(action);
            }
        }
        return 0;
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            var p = raw.ToLowerInvariant();
            switch (p)
            {
                case "ctrl":
                case "control":
                    modifiers |= Win32Native.MOD_CONTROL;
                    break;
                case "alt":
                case "opt":
                case "option":
                    modifiers |= Win32Native.MOD_ALT;
                    break;
                case "shift":
                    modifiers |= Win32Native.MOD_SHIFT;
                    break;
                case "win":
                case "super":
                case "cmd":
                    modifiers |= Win32Native.MOD_WIN;
                    break;
                default:
                    vk = ParseKey(raw);
                    break;
            }
        }

        return vk != 0 && modifiers != 0;
    }

    private static uint ParseKey(string key)
    {
        return key.ToUpperInvariant() switch
        {
            "SPACE" => (uint)Keys.Space,
            "ENTER" or "RETURN" => (uint)Keys.Enter,
            "TAB" => (uint)Keys.Tab,
            "ESC" or "ESCAPE" => (uint)Keys.Escape,
            "BACKSPACE" => (uint)Keys.Back,
            "LEFT" or "ARROWLEFT" => (uint)Keys.Left,
            "RIGHT" or "ARROWRIGHT" => (uint)Keys.Right,
            "UP" or "ARROWUP" => (uint)Keys.Up,
            "DOWN" or "ARROWDOWN" => (uint)Keys.Down,
            "," or "COMMA" => (uint)Keys.Oemcomma,
            "." or "PERIOD" => (uint)Keys.OemPeriod,
            "/" or "SLASH" => (uint)Keys.OemQuestion,
            ";" or "SEMICOLON" => (uint)Keys.OemSemicolon,
            "'" or "QUOTE" => (uint)Keys.OemQuotes,
            "[" or "BRACKETLEFT" => (uint)Keys.OemOpenBrackets,
            "]" or "BRACKETRIGHT" => (uint)Keys.OemCloseBrackets,
            "-" or "MINUS" => (uint)Keys.OemMinus,
            "=" or "EQUAL" or "PLUS" => (uint)Keys.Oemplus,
            "`" or "BACKQUOTE" => (uint)Keys.Oemtilde,
            _ when key.Length == 1 && char.IsLetterOrDigit(key[0]) => (uint)char.ToUpperInvariant(key[0]),
            _ when Enum.TryParse<Keys>(key, true, out var k) => (uint)k,
            _ => 0
        };
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource?.Dispose();
    }
}
