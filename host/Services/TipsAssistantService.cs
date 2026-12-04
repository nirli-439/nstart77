using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using RaycastPersonal.Windows;
using Application = System.Windows.Application;

namespace RaycastPersonal.Services;

/// <summary>One on-screen tip. <see cref="Query"/> pre-fills the launcher search; <see cref="Route"/> opens a launcher route instead.</summary>
public sealed record AssistantTip(string Id, string Title, string Text, string? Query = null, string? Route = null);

/// <summary>
/// Drives "Nova", the on-screen tips mascot: picks unseen tips, shows them on a gentle schedule
/// (first ~2 min after startup, then every ~45 min), never over fullscreen apps, and persists
/// which tips were already shown in the <c>tipsAssistantSeen</c> setting.
/// </summary>
public sealed class TipsAssistantService
{
    public const string EnabledSettingKey = "tipsAssistant";
    public const string SeenSettingKey = "tipsAssistantSeen";
    public const string VoiceSettingKey = "tipsVoice";

    /// <summary>Raised when the assistant is turned on/off from Nova's own menu (so the app can sync the tray and Settings).</summary>
    public event Action<bool>? EnabledChanged;

    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan BusyRetry = TimeSpan.FromMinutes(5);

    public static TipsAssistantService? Current { get; set; }

    // {hotkey} is replaced with the active launcher hotkey at display time.
    public static readonly IReadOnlyList<AssistantTip> Tips = new List<AssistantTip>
    {
        new("pw-search", "Passwords in search", "Press {hotkey} and type 'pw github' to find a login and copy its password with Enter.", "pw github"),
        new("pw-shortcuts", "Password shortcuts", "On a password entry, Ctrl+U copies the username and Ctrl+T the 2FA code. Copied secrets clear after 30 seconds.", "pw "),
        new("calc-currency", "Calculator & currency", "Type math or a currency conversion straight into search, like '100 usd to ils'. Enter copies the answer.", "100 usd to ils"),
        new("quick-timer", "Instant timers", "Type 'timer 5m tea' and press Enter to start a countdown with a chime.", "timer 5m tea"),
        new("task-prefix", "Tasks from search", "Type 'task buy milk tomorrow' to add a task with a due date, no app switching needed.", "task buy milk tomorrow"),
        new("event-prefix", "Calendar events", "Type 'event lunch with Dana tomorrow 13:00' to add a calendar event. The row shows the parsed time first.", "event lunch with Dana tomorrow 13:00"),
        new("gemini-prefix", "Ask Gemini", "Start your search with 'g ' to ask Gemini, e.g. 'g explain DNS like I'm five'.", "g explain DNS like I'm five"),
        new("gpt-claude-prefix", "Ask ChatGPT or Claude", "Type 'gpt <prompt>' or 'claude <prompt>' (or 'cl') to send a question straight to ChatGPT or Claude.", "claude "),
        new("ai-prefix", "AI Commands", "Type 'ai <question>', or run AI Commands like Summarize, Fix grammar or Translate on your clipboard text.", "ai "),
        new("action-panel", "Action menu", "Press Ctrl+K (or right-click) on any result to see every action for it: reveal, copy path, pin to top and more."),
        new("quick-launch", "Quick launch numbers", "In the results list, Ctrl+1 to Ctrl+9 launch the matching row instantly."),
        new("settings-shortcut", "Settings shortcut", "Press Ctrl+, inside the launcher to open Settings: hotkeys, themes, aliases and backups."),
        new("clipboard-history", "Clipboard history", "Press Alt+Shift+V to search everything you copied, including text found in images (OCR).", Route: "clipboard"),
        new("paste-sequence", "Paste sequentially", "Run 'Paste Sequentially' to paste your clipboard items one after another.", "paste sequentially"),
        new("floating-notes", "Floating Notes", "Alt+Shift+N toggles an always-on-top scratchpad for quick notes.", "floating notes"),
        new("capture-ocr", "Copy text from the screen", "Run 'Capture Area & Extract Text (OCR)' to snip any region and copy the text inside it.", "extract text"),
        new("capture-hud", "Screenshot editor", "Win+Shift+S and PrtSc open the nstart77 capture HUD. Press E on the preview to draw, add arrows or redact.", "capture area"),
        new("window-layouts", "Snap windows", "Type 'left half', 'center' or 'almost maximize' to snap the active window. Assign hotkeys in Settings.", "left half"),
        new("task-switcher", "Task Switcher", "The Task Switcher lets you switch, close, minimize or pin any open window. Try typing 'switch'.", "task switcher"),
        new("emoji", "Emoji & symbols", "Search emojis, arrows and special symbols and copy them in one keystroke.", "emoji"),
        new("color-picker", "Color Picker", "Pick any pixel color on screen and copy it as HEX or RGB with the Color Picker.", "color picker"),
        new("file-search", "File search", "Search your Home folder and synced Google Drive. Press Ctrl+I on a result to ignore its folder.", "search files"),
        new("projects-ai", "Projects + AI coding tools", "Open a project and press Alt+C, Alt+X or Alt+G to open it in Claude Code, Codex or Gemini CLI.", "projects"),
        new("ssh-hosts", "SSH Quick Connect", "Hosts from your ~/.ssh/config show up in search. Press Enter to connect in Windows Terminal.", "ssh"),
        new("wsl", "WSL distros", "Type a distro name like 'ubuntu' to open its shell straight from search.", "wsl"),
        new("docker", "Docker containers", "Your Docker containers show in search: Enter opens a shell or starts the container.", "docker"),
        new("install-software", "Install software", "Search Winget and Chocolatey and install apps without opening a browser.", "install software"),
        new("app-packs", "Recommended App Packs", "Set up a fresh PC fast: App Packs install sets of essentials with winget in one click.", "app packs"),
        new("kill-process", "Kill a process", "Find heavy processes sorted by memory usage and end them with 'Kill Process'.", "kill process"),
        new("network-ports", "Ports inspector", "See which process listens on a port and kill it with the Network & Ports Inspector.", "ports"),
        new("dev-tools", "Developer tools", "Format JSON, decode JWTs, hash text and convert timestamps in Developer Tools.", "developer tools"),
        new("uuid", "Quick generators", "Type 'uuid' to generate and copy a UUID, or 'strong password' for a 20-character password.", "uuid"),
        new("text-transform", "Smart Text Transform", "Sort, dedupe, slugify or extract URLs and emails from text, then paste the result.", "text transform"),
        new("snippets", "Snippets", "Save text snippets with a keyword and nstart77 expands them as you type anywhere.", "snippets"),
        new("quicklinks", "Quicklinks", "Save your favorite sites, searches and folders as Quicklinks and open them by name.", "quicklinks"),
        new("capslock-lang", "CapsLock language switch", "CapsLock can switch your input language (Shift+CapsLock still types capitals).", "capslock"),
        new("compact-mode", "Compact Mode", "Prefer a slim search bar? Run 'Toggle Compact Mode'.", "compact mode"),
        new("theme-studio", "Theme Studio", "Pick from themes like Dracula, Nord or Tokyo Night, or build your own in Theme Studio.", "theme studio"),
        new("widgets", "Desktop widgets", "Pin sticky notes and a tasks widget to your desktop. They come back after a restart.", "widget"),
        new("pomodoro", "Pomodoro Timer", "Start a focus session with the Pomodoro Timer. Its status shows in the tray.", "pomodoro"),
        new("tools-integrations", "Tools & Integrations", "Missing a CLI like Bitwarden or Claude Code? Tools & Integrations installs it in one click.", "tools & integrations"),
        new("quick-guide", "Quick Guide", "New here? The 5-step Quick Guide walks you through the main features.", Route: "tour"),
    };

    private readonly DatabaseService _db;
    private readonly Action<string?> _openLauncher;
    private readonly Func<bool> _isLauncherVisible;
    private readonly Func<string> _getLauncherHotkey;
    private readonly DispatcherTimer _timer;
    private TipsAssistantWindow? _window;
    private AssistantTip? _currentTip;
    private Action? _bubbleAction; // primary-button action for a notification bubble (null = tip)
    private readonly DispatcherTimer _presenceTimer;
    private object? _voice;

    public TipsAssistantService(DatabaseService db, Action<string?> openLauncher, Func<bool> isLauncherVisible, Func<string> getLauncherHotkey)
    {
        _db = db;
        _openLauncher = openLauncher;
        _isLauncherVisible = isLauncherVisible;
        _getLauncherHotkey = getLauncherHotkey;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = FirstDelay };
        _timer.Tick += (_, _) => OnTimerTick();
        // Nova lives on screen permanently; step aside while a fullscreen app is in front.
        _presenceTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _presenceTimer.Tick += (_, _) => UpdatePresence();
    }

    public bool VoiceEnabled => (_db.GetSetting(VoiceSettingKey) ?? "false") == "true";

    public void SetVoiceEnabled(bool enabled)
    {
        _db.SetSetting(VoiceSettingKey, enabled ? "true" : "false");
        if (!enabled) StopSpeaking();
    }

    private void UpdatePresence()
    {
        if (!IsEnabled) { _presenceTimer.Stop(); return; }
        _window ??= CreateWindow();
        if (ForegroundCoversMonitor())
        {
            if (_window.IsVisible && !_window.IsShowingTip) _window.HideImmediately();
        }
        else if (!_window.IsVisible)
        {
            _window.ShowIdle();
        }
    }

    /// <summary>
    /// Nova "speaks" a notification: shows it in the speech bubble and reads it aloud (setting <c>tipsVoice</c>).
    /// Returns false when the assistant is off, so the caller can fall back to a regular toast.
    /// </summary>
    public bool Notify(string title, string body, Action? onOpen = null)
    {
        if (!IsEnabled) return false;
        OnUi(() =>
        {
            _window ??= CreateWindow();
            _bubbleAction = onOpen ?? (() => _openLauncher(null));
            _currentTip = null;
            _window.ShowBubble(title, body, "Open", false);
            Speak($"{title}. {body}");
        });
        return true;
    }

    private void Speak(string text)
    {
        if (!VoiceEnabled) return;
        try
        {
            var t = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (t == null) return;
            _voice ??= Activator.CreateInstance(t);
            // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2): don't block, and cut off any older message.
            t.InvokeMember("Speak", System.Reflection.BindingFlags.InvokeMethod, null, _voice, new object[] { text, 3 });
        }
        catch { }
    }

    private void StopSpeaking()
    {
        try
        {
            if (_voice == null) return;
            _voice.GetType().InvokeMember("Speak", System.Reflection.BindingFlags.InvokeMethod, null, _voice, new object[] { "", 2 });
        }
        catch { }
    }

    public bool IsEnabled => (_db.GetSetting(EnabledSettingKey) ?? "true") != "false";

    public bool IsVisible => _window?.IsShowingTip == true;

    /// <summary>Starts the schedule (call once on the UI thread after startup).</summary>
    public void Start()
    {
        _timer.Interval = FirstDelay;
        if (IsEnabled)
        {
            _timer.Start();
            _presenceTimer.Start();
            OnUi(UpdatePresence);
        }
    }

    public object GetStatus() => new
    {
        enabled = IsEnabled,
        visible = IsVisible,
        totalTips = Tips.Count,
        seenTips = LoadSeen().Count,
        currentTipId = IsVisible ? _currentTip?.Id : null,
    };

    /// <summary>Persists the setting and applies it (hides the mascot immediately when turned off).</summary>
    public void SetEnabled(bool enabled)
    {
        _db.SetSetting(EnabledSettingKey, enabled ? "true" : "false");
        ApplyEnabled(enabled);
    }

    /// <summary>Applies an already-persisted enabled value.</summary>
    public void ApplyEnabled(bool enabled)
    {
        OnUi(() =>
        {
            if (enabled)
            {
                if (!_timer.IsEnabled)
                {
                    _timer.Interval = Interval;
                    _timer.Start();
                }
                _presenceTimer.Start();
                UpdatePresence();
            }
            else
            {
                _timer.Stop();
                _presenceTimer.Stop();
                StopSpeaking();
                _window?.HideImmediately();
            }
        });
    }

    /// <summary>Shows the next unseen tip right away (manual request: ignores the schedule and the busy check).</summary>
    public void ShowNow() => OnUi(() => ShowNextTip());

    public void Hide() => OnUi(() => _window?.HideTip());

    private void OnTimerTick()
    {
        if (!IsEnabled)
        {
            _timer.Stop();
            return;
        }

        if (IsUserBusy() || _isLauncherVisible() || IsVisible)
        {
            _timer.Interval = BusyRetry;
            return;
        }

        ShowNextTip();
        _timer.Interval = Interval;
    }

    private void ShowNextTip()
    {
        var tip = PickNextTip();
        _currentTip = tip;
        _bubbleAction = null;
        MarkSeen(tip.Id);

        _window ??= CreateWindow();
        _window.ShowTip(tip.Title, FormatText(tip.Text));
    }

    private TipsAssistantWindow CreateWindow()
    {
        var w = new TipsAssistantWindow { Persistent = true };
        w.MascotClicked += () =>
        {
            w.HideTip();
            StopSpeaking();
            _openLauncher(null);
        };
        w.MascotRightClicked += pt => ShowMascotMenu(pt);
        w.TryItRequested += () =>
        {
            var tip = _currentTip;
            var action = _bubbleAction;
            _bubbleAction = null;
            w.HideTip();
            StopSpeaking();
            if (action != null) { action(); return; }
            if (tip == null) return;
            _openLauncher(tip.Route ?? (tip.Query != null ? "query:" + tip.Query : null));
        };
        w.NextRequested += () => ShowNextTip();
        w.DismissRequested += () => { StopSpeaking(); w.HideTip(); };
        return w;
    }

    private System.Windows.Forms.ContextMenuStrip? _menu;

    private void ShowMascotMenu(System.Windows.Point screenPt)
    {
        _menu?.Dispose();
        _menu = new System.Windows.Forms.ContextMenuStrip();
        _menu.Items.Add("Open nstart77", null, (_, _) => _openLauncher(null));
        _menu.Items.Add("Show a tip", null, (_, _) => ShowNow());
        var voice = new System.Windows.Forms.ToolStripMenuItem("Read notifications aloud") { Checked = VoiceEnabled };
        voice.Click += (_, _) => SetVoiceEnabled(!VoiceEnabled);
        _menu.Items.Add(voice);
        _menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        _menu.Items.Add("Hide Nova", null, (_, _) =>
        {
            SetEnabled(false);
            EnabledChanged?.Invoke(false);
        });
        _menu.Show(new System.Drawing.Point((int)screenPt.X, (int)screenPt.Y));
    }

    private string FormatText(string text)
    {
        var hotkey = _getLauncherHotkey();
        if (string.IsNullOrWhiteSpace(hotkey) || hotkey.Equals("None", StringComparison.OrdinalIgnoreCase))
            hotkey = "Win";
        return text.Replace("{hotkey}", hotkey);
    }

    private AssistantTip PickNextTip()
    {
        var seen = LoadSeen();
        var unseen = Tips.Where(t => !seen.Contains(t.Id) && t.Id != _currentTip?.Id).ToList();
        if (unseen.Count == 0)
        {
            // Every tip has been shown: start a new round (but don't repeat the one on screen).
            SaveSeen(new HashSet<string>());
            unseen = Tips.Where(t => t.Id != _currentTip?.Id).ToList();
        }
        return unseen[0];
    }

    private HashSet<string> LoadSeen()
    {
        try
        {
            var raw = _db.GetSetting(SeenSettingKey);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var list = JsonSerializer.Deserialize<List<string>>(raw);
                if (list != null) return new HashSet<string>(list, StringComparer.Ordinal);
            }
        }
        catch { }
        return new HashSet<string>(StringComparer.Ordinal);
    }

    private void SaveSeen(HashSet<string> seen)
    {
        try { _db.SetSetting(SeenSettingKey, JsonSerializer.Serialize(seen.ToList())); } catch { }
    }

    private void MarkSeen(string id)
    {
        var seen = LoadSeen();
        if (seen.Add(id)) SaveSeen(seen);
    }

    private static void OnUi(Action action)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        if (d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }

    // ---------- "Is the user busy?" (fullscreen app, presentation, quiet hours) ----------

    private const int QUNS_ACCEPTS_NOTIFICATIONS = 5;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    private static bool IsUserBusy()
    {
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0 && state != QUNS_ACCEPTS_NOTIFICATIONS)
                return true;
        }
        catch { }

        return ForegroundCoversMonitor();
    }

    /// <summary>True when the foreground window (other than the desktop/shell) covers its whole monitor.</summary>
    private static bool ForegroundCoversMonitor()
    {
        try
        {
            var fg = Win32Native.GetForegroundWindow();
            if (fg == 0 || fg == GetShellWindow() || fg == GetDesktopWindow()) return false;

            var cls = new StringBuilder(64);
            GetClassName(fg, cls, cls.Capacity);
            var className = cls.ToString();
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

            if (!Win32Native.GetWindowRect(fg, out var rect)) return false;
            var mon = Win32Native.MonitorFromWindow(fg, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (mon == 0) return false;
            var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
            if (!Win32Native.GetMonitorInfo(mon, ref mi)) return false;

            return rect.Left <= mi.rcMonitor.Left && rect.Top <= mi.rcMonitor.Top &&
                   rect.Right >= mi.rcMonitor.Right && rect.Bottom >= mi.rcMonitor.Bottom;
        }
        catch
        {
            return false;
        }
    }
}
