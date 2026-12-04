using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using RaycastPersonal.Services.Activity;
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
    public const string SizeSettingKey = "novaSize";              // "normal" (default) | "small"
    public const string PositionSettingKey = "novaPosition";      // JSON {device, fx, fy}; empty = default corner
    public const string SnoozeSettingKey = "novaTipsSnoozedUntil"; // unix ms

    /// <summary>Raised when the assistant is turned on/off from Nova's own menu (so the app can sync the tray and Settings).</summary>
    public event Action<bool>? EnabledChanged;

    /// <summary>Raised when Nova changes one of its own settings (size, position, voice, snooze) so Settings can refresh.</summary>
    public event Action<string, string>? SettingChanged;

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

    private sealed record NovaNote(string Title, string Body, Action? OnOpen);

    private const int MaxQueuedNotes = 20;

    private readonly DatabaseService _db;
    private readonly Action<string?> _openLauncher;
    private readonly Func<bool> _isLauncherVisible;
    private readonly Func<string> _getLauncherHotkey;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _presenceTimer;
    private TipsAssistantWindow? _window;
    private AssistantTip? _currentTip;
    private object? _voice;

    // Notification queue: _queue[0] is on screen while _showingNote. Notes that time out (or arrive while
    // Nova steps aside for a fullscreen app) end up in _missed and light the badge.
    private readonly List<NovaNote> _queue = new();
    private readonly List<NovaNote> _missed = new();
    private bool _showingNote;
    private int _batchShown; // how many notes this bubble session has shown (for the "2/3" counter)
    private bool _hiddenForFullscreen;

    // Personality: name prompt, greetings, quips, celebrations (see NovaPersonality for the words).
    private static readonly TimeSpan ChatDuration = TimeSpan.FromSeconds(9);
    private static readonly TimeSpan NamePromptDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan QuipInterval = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan QuietGap = TimeSpan.FromMinutes(10);
    private readonly NovaPersonality _persona;
    private readonly DispatcherTimer _chatTimer;
    private bool _namePromptTried;          // asked (or tried to) this session
    private (NovaLine Line, DateTime At)? _pendingCelebration;
    private DateTime _lastBubbleAt = DateTime.MinValue;
    private DateTime _nextQuipAt;
    private DateTime _lastWakeLineAt = DateTime.MinValue;
    private readonly Random _rng = new();

    public NovaPersonality Personality => _persona;

    public TipsAssistantService(DatabaseService db, Action<string?> openLauncher, Func<bool> isLauncherVisible, Func<string> getLauncherHotkey)
    {
        _db = db;
        _openLauncher = openLauncher;
        _isLauncherVisible = isLauncherVisible;
        _getLauncherHotkey = getLauncherHotkey;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = FirstDelay };
        _timer.Tick += (_, _) => OnTimerTick();
        // Nova lives on screen permanently; step aside while a fullscreen app is in front of its monitor.
        _presenceTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _presenceTimer.Tick += (_, _) => UpdatePresence();

        _persona = new NovaPersonality(db);
        _nextQuipAt = DateTime.Now + QuipInterval + TimeSpan.FromMinutes(_rng.Next(0, 30));
        _chatTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8) };
        _chatTimer.Tick += (_, _) => { _chatTimer.Interval = TimeSpan.FromSeconds(30); OnChatTick(); };
        _db.FrecencyRecorded += OnFrecencyRecorded;
    }

    // ---------- Personality ----------

    private void OnFrecencyRecorded(string itemId, int useCount)
    {
        NovaLine? line;
        try { line = _persona.RecordLaunch(itemId, useCount, DateTime.Now); }
        catch { return; }
        if (line == null) return;
        OnUi(() => _pendingCelebration = (line, DateTime.Now));
    }

    /// <summary>Every 30 s: name prompt (first run), the daily greeting, pending celebrations and rare idle quips.</summary>
    private void OnChatTick()
    {
        if (!IsEnabled) { _chatTimer.Stop(); return; }
        if (_window == null || !_window.IsVisible || _hiddenForFullscreen) return;
        if (_window.IsShowingBubble || _window.IsCelebrating || _isLauncherVisible()) return;
        var now = DateTime.Now;

        if (!_namePromptTried && _persona.NeedsNamePrompt)
        {
            if (IsUserBusy()) return;
            _namePromptTried = true;
            ShowNamePrompt(change: false, activateNow: false);
            return;
        }

        if (TipsSnoozedUntil != null || IsUserBusy()) return;

        if (now - _lastBubbleAt >= QuietGap && _persona.TryClaimDailyGreeting(now))
        {
            ShowChat(_persona.DailyGreeting(now));
            return;
        }

        if (!_persona.PersonalityEnabled) { _pendingCelebration = null; return; }

        if (_pendingCelebration is { } c)
        {
            _pendingCelebration = null;
            if (now - c.At < TimeSpan.FromHours(1)) { ShowChat(c.Line, attention: true); return; }
        }

        if (now >= _nextQuipAt && now - _lastBubbleAt >= QuietGap)
        {
            _nextQuipAt = now + QuipInterval + TimeSpan.FromMinutes(_rng.Next(0, 30));
            ShowChat(_persona.IdleQuip(now));
        }
    }

    private void OnWokeUp(TimeSpan slept)
    {
        if (_window == null || _window.IsShowingBubble || _window.IsCelebrating || _showingNote) return;
        if (slept < TimeSpan.FromMinutes(15) || DateTime.Now - _lastWakeLineAt < TimeSpan.FromHours(2)) return;
        if (!_persona.PersonalityEnabled || TipsSnoozedUntil != null || _isLauncherVisible() || IsUserBusy()) return;
        _lastWakeLineAt = DateTime.Now;
        ShowChat(_persona.WakeLine());
    }

    /// <summary>A short line of small talk: no buttons, no voice, fades after a few seconds.</summary>
    private void ShowChat(NovaLine line, bool attention = false)
    {
        if (_window == null) return;
        InterruptCelebration();
        _currentTip = null;
        _lastBubbleAt = DateTime.Now;
        _window.ShowBubble(line.Title, line.Text, null, false, null, ChatDuration, attention, line.Rtl);
    }

    /// <summary>Opens the "What should I call you?" prompt (first run, or "Change my name..." from the menu).</summary>
    public void ShowNamePrompt(bool change, bool activateNow) => OnUi(() =>
    {
        _window ??= CreateWindow();
        if (!_window.IsVisible) return;
        InterruptCelebration();
        if (_showingNote)
        {
            // Keep the notes for later (badge), like a manual tip request does.
            _missed.AddRange(_queue);
            _queue.Clear();
            _showingNote = false;
            StopSpeaking();
        }
        _currentTip = null;
        _lastBubbleAt = DateTime.Now;
        var prompt = NovaPersonality.NamePrompt(change);
        _window.ShowNamePrompt(prompt.Title, prompt.Text, change ? _persona.UserName : "", activateNow, NamePromptDuration);
        UpdateBadge();
    });

    private void FinishNamePrompt(NovaLine? reply)
    {
        if (_window == null) return;
        _window.EndNamePrompt();
        if (_queue.Count > 0) { _batchShown = 0; ShowCurrentNote(attention: true); return; }
        if (reply != null) ShowChat(reply);
        else _window.HideBubble();
    }

    /// <summary>Voice is opt-in: off unless <c>tipsVoice</c> is explicitly "true".</summary>
    public bool VoiceEnabled => _db.GetSetting(VoiceSettingKey) == "true";

    public void SetVoiceEnabled(bool enabled)
    {
        _db.SetSetting(VoiceSettingKey, enabled ? "true" : "false");
        if (!enabled) StopSpeaking();
    }

    public bool IsSmall => _db.GetSetting(SizeSettingKey) == "small";

    public DateTime? TipsSnoozedUntil
    {
        get
        {
            if (long.TryParse(_db.GetSetting(SnoozeSettingKey), out var ms) && ms > 0)
            {
                var until = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
                if (until > DateTime.Now) return until;
            }
            return null;
        }
    }

    private void UpdatePresence()
    {
        if (!IsEnabled) { _presenceTimer.Stop(); return; }
        _window ??= CreateWindow();
        if (ForegroundCoversMonitor(_window.CurrentMonitor()))
        {
            if (_window.IsVisible)
            {
                // The note on screen (if any) stays queued and comes back when Nova does;
                // a celebration in progress becomes a missed note (badge).
                InterruptCelebration();
                _showingNote = false;
                _currentTip = null;
                StopSpeaking();
                _window.HideImmediately();
            }
            _hiddenForFullscreen = true;
        }
        else if (!_window.IsVisible)
        {
            _hiddenForFullscreen = false;
            _window.ShowIdle();
            if (_queue.Count > 0)
            {
                _batchShown = 0;
                ShowCurrentNote(attention: true);
            }
            UpdateBadge();
        }
    }

    /// <summary>
    /// Nova shows a notification in its speech bubble (queued, one at a time). Reads it aloud only when the
    /// user opted in (<c>tipsVoice</c>). Returns false when the assistant is off, so the caller can fall back to a toast.
    /// </summary>
    public bool Notify(string title, string body, Action? onOpen = null)
    {
        if (!IsEnabled) return false;
        OnUi(() =>
        {
            _window ??= CreateWindow();
            _queue.Add(new NovaNote(title, _persona.PersonalizeNotification(body), onOpen));
            while (_queue.Count > MaxQueuedNotes) _queue.RemoveAt(_showingNote ? 1 : 0);

            // If Nova was hidden, UpdatePresence brings it back and shows the queue itself
            // (or keeps it hidden while a fullscreen app covers its monitor, leaving the badge for later).
            var wasVisible = _window.IsVisible;
            UpdatePresence();
            if (!wasVisible || !_window.IsVisible) { UpdateBadge(); return; }

            // Don't yank the name box away mid-typing: the note waits (badge) until the prompt closes.
            if (_window.IsNamePromptActive) { UpdateBadge(); return; }
            // Nor cut a celebration short: the note shows right after it.
            if (_window.IsCelebrating) { UpdateBadge(); return; }

            if (_showingNote)
            {
                // Keep the current note on screen; refresh its counter and give a small nudge.
                ShowCurrentNote(attention: true, speak: false);
            }
            else
            {
                _batchShown = 0;
                ShowCurrentNote(attention: true);
            }
        });
        return true;
    }

    private void ShowCurrentNote(bool attention, bool speak = true)
    {
        if (_window == null) return;
        if (_queue.Count == 0)
        {
            _showingNote = false;
            _batchShown = 0;
            _window.HideBubble();
            UpdateBadge();
            return;
        }
        var note = _queue[0];
        if (!_showingNote || speak) _batchShown++;
        _showingNote = true;
        _currentTip = null;
        int total = _batchShown - 1 + _queue.Count;
        var counter = total > 1 ? $"{_batchShown}/{total}" : null;
        _lastBubbleAt = DateTime.Now;
        _window.ShowBubble(note.Title, note.Body, "Open", false, counter, TipsAssistantWindow.NoteDuration, attention);
        if (speak) Speak($"{note.Title}. {note.Body}");
        UpdateBadge();
    }

    /// <summary>Removes the note on screen (read or missed) and shows the next queued one, if any.</summary>
    private void AdvanceNotes(bool missed)
    {
        if (_queue.Count > 0)
        {
            if (missed) _missed.Add(_queue[0]);
            _queue.RemoveAt(0);
        }
        StopSpeaking();
        ShowCurrentNote(attention: false);
    }

    private int UnreadCount => _missed.Count + (_showingNote ? 0 : _queue.Count) + _chatUnread;

    // ---------- Notification chat (Windows notifications as chat bubbles; see NotificationChatService) ----------

    private int _chatUnread;

    /// <summary>Unread chat notifications (arrived while busy / fullscreen): they light Nova's badge too.</summary>
    public void SetChatUnread(int count) => OnUi(() =>
    {
        _chatUnread = Math.Max(0, count);
        UpdateBadge();
    });

    /// <summary>Nova's mascot on screen (physical pixels) for anchoring the chat bubbles; null while Nova is off or hidden.</summary>
    public System.Drawing.Rectangle? NovaScreenRect() => IsEnabled ? _window?.ScreenRect() : null;

    /// <summary>A little hop for a new chat bubble.</summary>
    public void Nudge() => OnUi(() => _window?.Nudge());

    /// <summary>True when bubbles shouldn't pop: fullscreen app, presentation, Windows quiet hours / do not disturb.</summary>
    public bool IsQuietForChat => _hiddenForFullscreen || IsUserBusy();

    /// <summary>Static variant for when Nova is off.</summary>
    public static bool UserBusy() => IsUserBusy();

    private void OnBadgeClicked()
    {
        if (_missed.Count == 0 && _chatUnread > 0) { NotificationChatService.Current?.ShowHistory(); return; }
        ShowMissed();
    }

    private void UpdateBadge() => _window?.SetBadge(UnreadCount);

    /// <summary>Re-shows notifications that were missed (timed out, or arrived during a fullscreen app).</summary>
    public void ShowMissed() => OnUi(() =>
    {
        if (_window == null) return;
        InterruptCelebration();
        if (_missed.Count == 0) return;
        _queue.AddRange(_missed);
        _missed.Clear();
        if (!_window.IsVisible) { UpdateBadge(); return; }
        if (!_showingNote) { _batchShown = 0; ShowCurrentNote(attention: false); }
        else ShowCurrentNote(attention: false, speak: false);
    });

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

    public bool IsVisible => _window?.IsShowingBubble == true;

    /// <summary>Starts the schedule (call once on the UI thread after startup).</summary>
    public void Start()
    {
        if (Activity == null)
        {
            Activity = ActivityHub.CreateDefault(_db, () => IsEnabled, Celebrate);
            Activity.Start();
        }
        _timer.Interval = FirstDelay;
        if (IsEnabled)
        {
            _timer.Start();
            _presenceTimer.Start();
            _chatTimer.Start();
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
        unread = UnreadCount,
        snoozedUntil = TipsSnoozedUntil?.ToString("o"),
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
                if (!_chatTimer.IsEnabled) _chatTimer.Start();
                UpdatePresence();
                Activity?.ReconcileSoon();
            }
            else
            {
                _timer.Stop();
                _presenceTimer.Stop();
                _chatTimer.Stop();
                StopSpeaking();
                _showingNote = false;
                _queue.Clear();
                _missed.Clear();
                _activityQueue.Clear();
                _celebratingNow = null;
                _window?.SetBadge(0);
                _window?.HideImmediately();
                Activity?.ReconcileSoon();
            }
        });
    }

    /// <summary>Re-reads <c>novaSize</c> / <c>novaPosition</c> and applies them to the window.</summary>
    public void ApplyAppearance() => OnUi(() =>
    {
        if (_window == null) return;
        _window.SetSmall(IsSmall);
        _window.SetSavedPosition(_db.GetSetting(PositionSettingKey));
    });

    private void SetNovaSetting(string key, string value)
    {
        _db.SetSetting(key, value);
        SettingChanged?.Invoke(key, value);
    }

    /// <summary>Shows the next unseen tip right away (manual request: ignores the schedule, snooze and the busy check).</summary>
    public void ShowNow() => OnUi(() => ShowNextTip());

    public void Hide() => OnUi(HideBubble);

    public void SnoozeTips(TimeSpan duration) => OnUi(() =>
    {
        var until = DateTimeOffset.Now.Add(duration).ToUnixTimeMilliseconds();
        SetNovaSetting(SnoozeSettingKey, until.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_window?.IsShowingBubble == true && !_showingNote) HideBubble();
    });

    public void ResumeTips() => OnUi(() => SetNovaSetting(SnoozeSettingKey, ""));

    private void HideBubble()
    {
        if (_window == null) return;
        if (_showingNote) { AdvanceNotes(missed: false); return; }
        _currentTip = null;
        _window.HideBubble();
    }

    private void OnTimerTick()
    {
        if (!IsEnabled)
        {
            _timer.Stop();
            return;
        }

        if (TipsSnoozedUntil is { } until)
        {
            var left = until - DateTime.Now;
            _timer.Interval = left > TimeSpan.FromMinutes(1) ? left : TimeSpan.FromMinutes(1);
            return;
        }

        if (IsUserBusy() || _isLauncherVisible() || IsVisible || _hiddenForFullscreen || _window?.IsCelebrating == true)
        {
            _timer.Interval = BusyRetry;
            return;
        }

        ShowNextTip();
        _timer.Interval = Interval;
    }

    private void ShowNextTip()
    {
        _window ??= CreateWindow();
        InterruptCelebration();
        if (_showingNote)
        {
            // A manual tip request wins over the note on screen; keep the notes for later (badge).
            _missed.AddRange(_queue);
            _queue.Clear();
            _showingNote = false;
            StopSpeaking();
        }

        var tip = PickNextTip();
        _currentTip = tip;
        MarkSeen(tip.Id);
        _lastBubbleAt = DateTime.Now;
        _window.ShowBubble(tip.Title, _persona.PersonalizeTip(FormatText(tip.Text)), "Try it", true, null, TipsAssistantWindow.TipDuration, attention: false);
        UpdateBadge();
    }

    private TipsAssistantWindow CreateWindow()
    {
        var w = new TipsAssistantWindow();
        w.SetSmall(IsSmall);
        w.SetSavedPosition(_db.GetSetting(PositionSettingKey));
        w.MascotClicked += () =>
        {
            if (w.IsCelebrating) w.EndCelebration();
            if (!_showingNote && w.IsShowingBubble) { _currentTip = null; w.HideBubble(); }
            StopSpeaking();
            _openLauncher(null);
        };
        w.MascotRightClicked += pt => ShowMascotMenu(pt);
        w.BadgeClicked += OnBadgeClicked;
        w.PositionCommitted += json => SetNovaSetting(PositionSettingKey, json ?? "");
        w.TryItRequested += () =>
        {
            if (_showingNote && _queue.Count > 0)
            {
                var note = _queue[0];
                AdvanceNotes(missed: false);
                (note.OnOpen ?? (() => _openLauncher(null)))();
                return;
            }
            var tip = _currentTip;
            _currentTip = null;
            w.HideBubble();
            if (tip == null) return;
            _openLauncher(tip.Route ?? (tip.Query != null ? "query:" + tip.Query : null));
        };
        w.NextRequested += () => ShowNextTip();
        w.DismissRequested += HideBubble;
        w.BubbleTimedOut += () =>
        {
            if (_showingNote) { AdvanceNotes(missed: true); return; }
            _currentTip = null;
            // An unanswered name prompt just closes; Nova asks again next session.
            if (w.IsNamePromptActive) { FinishNamePrompt(null); return; }
            w.HideBubble();
        };
        w.NameSubmitted += raw =>
        {
            var name = _persona.SaveName(raw);
            SettingChanged?.Invoke(NovaPersonality.UserNameKey, name);
            FinishNamePrompt(_persona.NameSaved(name));
        };
        w.NameSkipped += () =>
        {
            _persona.SkipName();
            SettingChanged?.Invoke(NovaPersonality.NameAskedKey, "true");
            FinishNamePrompt(null);
        };
        w.WokeUp += OnWokeUp;
        w.CelebrationClicked += () =>
        {
            var open = _celebratingNow?.LastOrDefault(e => e.OnOpen != null)?.OnOpen;
            try { (open ?? (() => _openLauncher(null)))(); } catch { }
        };
        w.CelebrationEnded += () =>
        {
            _celebratingNow = null;
            // A short breather between back-to-back celebrations.
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_activityQueue.Count > 0 ? 450 : 1) };
            t.Tick += (_, _) => { t.Stop(); StartNextCelebration(); };
            t.Start();
        };
        return w;
    }

    // ---------- App activity: an app Nova recognizes finished something (see Services/Activity) ----------

    /// <summary>Watches apps (Herdr agents, ...) and feeds <see cref="Celebrate"/>. Created by <see cref="Start"/>.</summary>
    public ActivityHub? Activity { get; private set; }

    private readonly List<ActivityEvent> _activityQueue = new();
    private List<ActivityEvent>? _celebratingNow;
    private static byte[]? _doneWav, _needsWav, _failWav;

    /// <summary>
    /// Nova jumps, holds up a green check (amber "!" when the app needs the user) and shows the task in a
    /// thought cloud. Several events in a row are queued (the current one is cut short) and, if they pile
    /// up, celebrated together ("3 tasks done"). While snoozed, busy (fullscreen, presentation, quiet hours)
    /// or hidden, nothing jumps: the event becomes a missed note behind the badge.
    /// </summary>
    public void Celebrate(ActivityEvent e) => OnUi(() => CelebrateCore(e, preview: false));

    /// <summary>Plays a sample celebration (Settings / Nova menu / <c>tips.previewActivity</c>): ignores snooze and the busy check.</summary>
    public void PreviewActivity(string? kind) => OnUi(() =>
    {
        void Sample(ActivityKind k, string title, string? detail) =>
            CelebrateCore(new ActivityEvent("Herdr", "Claude Code", title, detail, k, () => _openLauncher(null)) { Key = "preview:" + title }, preview: true);
        switch ((kind ?? "done").Trim().ToLowerInvariant())
        {
            case "needsinput" or "needs-input" or "blocked":
                Sample(ActivityKind.NeedsInput, "Refactor the settings page", "Needs your approval in my-project");
                break;
            case "failed" or "error":
                Sample(ActivityKind.Failed, "Run the test suite", "in my-project");
                break;
            case "multi" or "batch":
                Sample(ActivityKind.Done, "Fix the login redirect loop", "in web-app");
                Sample(ActivityKind.Done, "Write release notes for v2.1", "in docs");
                Sample(ActivityKind.NeedsInput, "Migrate the database schema", "Needs your approval in api");
                break;
            default:
                Sample(ActivityKind.Done, "Add dark mode to the settings page", "in my-project");
                break;
        }
    });

    private void CelebrateCore(ActivityEvent e, bool preview)
    {
        if (!IsEnabled) return;
        _window ??= CreateWindow();
        if (preview)
        {
            if (!_window.IsVisible && !_hiddenForFullscreen) _window.ShowIdle();
        }
        else
        {
            UpdatePresence();
        }
        // Quiet: snoozed, busy, hidden for a fullscreen app, or the user is typing their name. Badge only.
        bool quiet = !_window.IsVisible || _hiddenForFullscreen || _window.IsNamePromptActive
                     || (!preview && (TipsSnoozedUntil != null || IsUserBusy()));
        if (quiet)
        {
            AddMissedActivity(e);
            return;
        }
        _activityQueue.Add(e);
        if (_window.IsCelebrating)
        {
            // One is on screen: let it finish sooner; the rest follow (collapsed if several).
            _window.HurryCelebration();
            return;
        }
        StartNextCelebration();
    }

    private void StartNextCelebration()
    {
        if (_window == null) return;
        if (_activityQueue.Count == 0 || !_window.IsVisible)
        {
            foreach (var left in _activityQueue) AddMissedActivity(left);
            _activityQueue.Clear();
            _celebratingNow = null;
            // Notes that arrived during the celebration.
            if (_window.IsVisible && _queue.Count > 0 && !_showingNote && !_window.IsShowingBubble)
            {
                _batchShown = 0;
                ShowCurrentNote(attention: false);
            }
            return;
        }
        var batch = _activityQueue.ToList();
        _activityQueue.Clear();
        if (_showingNote)
        {
            // The note waits in the queue (badge) and comes back after the celebration.
            _showingNote = false;
            StopSpeaking();
        }
        _currentTip = null;
        _celebratingNow = batch;
        _lastBubbleAt = DateTime.Now;
        var spec = BuildCelebration(batch);
        _window.Celebrate(spec);
        PlayActivitySound(spec.Kind);
        UpdateBadge();
    }

    /// <summary>Something else needs the bubble now: the celebration (and anything queued) goes behind the badge.</summary>
    private void InterruptCelebration()
    {
        if (_celebratingNow == null && _activityQueue.Count == 0) return;
        foreach (var e in (_celebratingNow ?? new List<ActivityEvent>()).Concat(_activityQueue).ToList()) AddMissedActivity(e);
        _celebratingNow = null;
        _activityQueue.Clear();
        _window?.CancelCelebration();
        UpdateBadge();
    }

    private TipsAssistantWindow.CelebrationSpec BuildCelebration(List<ActivityEvent> batch)
    {
        static string Sub(List<ActivityEvent> es) =>
            string.Join(" · ", es.Select(x => x.AppName).Distinct().Take(2).Concat(es.Select(x => x.Source).Distinct().Take(2)));

        if (batch.Count == 1)
        {
            var e = batch[0];
            var name = _persona.UserName;
            string headline = e.Kind switch
            {
                ActivityKind.NeedsInput => $"{e.AppName} needs you",
                ActivityKind.Failed => $"{e.AppName} hit a snag",
                _ => name.Length > 0 && _rng.Next(3) == 0 ? $"Done, {name}!" : "Done!",
            };
            var title = string.IsNullOrWhiteSpace(e.TaskTitle) ? e.AppName : e.TaskTitle;
            return new(e.Kind, headline, title, null, e.Detail, Sub(batch), TipsAssistantWindow.CelebrationHold);
        }

        int n = batch.Count;
        bool allDone = batch.All(x => x.Kind == ActivityKind.Done);
        bool allNeed = batch.All(x => x.Kind == ActivityKind.NeedsInput);
        string head = allDone ? $"{n} tasks done!" : allNeed ? $"{n} agents need you" : $"{n} updates";
        var items = batch.Take(4).Select(x => (x.Kind, string.IsNullOrWhiteSpace(x.TaskTitle) ? x.AppName : x.TaskTitle)).ToList();
        if (n > 4) items.Add((ActivityKind.Done, $"+{n - 4} more"));
        var kind = batch.Any(x => x.Kind == ActivityKind.Done) ? ActivityKind.Done : batch[0].Kind;
        var hold = TipsAssistantWindow.CelebrationHold + TimeSpan.FromSeconds(Math.Min(3, n - 1));
        return new(kind, head, "", items, null, Sub(batch), hold);
    }

    private void AddMissedActivity(ActivityEvent e)
    {
        var title = e.Kind switch
        {
            ActivityKind.NeedsInput => $"{e.AppName} needs you",
            ActivityKind.Failed => $"{e.AppName} hit a snag",
            _ => $"Done: {e.AppName}",
        };
        var body = string.IsNullOrWhiteSpace(e.Detail) ? e.TaskTitle : $"{e.TaskTitle} ({e.Detail})";
        _missed.Add(new NovaNote(title, body, e.OnOpen));
        while (_missed.Count > MaxQueuedNotes) _missed.RemoveAt(0);
        UpdateBadge();
    }

    private void PlayActivitySound(ActivityKind kind)
    {
        if ((_db.GetSetting(ActivityHub.SoundKey) ?? "true") == "false") return;
        try
        {
            var wav = kind switch
            {
                ActivityKind.NeedsInput => _needsWav ??= DictationService.BuildChime(new[] { 880.0, 659.25 }),
                ActivityKind.Failed => _failWav ??= DictationService.BuildChime(new[] { 392.0, 311.13 }),
                _ => _doneWav ??= DictationService.BuildChime(new[] { 659.25, 783.99, 1046.5 }),
            };
            new SoundPlayer(new MemoryStream(wav)).Play();
        }
        catch { }
    }

    private System.Windows.Forms.ContextMenuStrip? _menu;

    private void ShowMascotMenu(System.Drawing.Point screenPt)
    {
        _menu?.Dispose();
        var menu = NovaMenu.Create();
        _menu = menu;

        menu.Items.Add(NovaMenu.Item("Open nstart77", () => _openLauncher(null)));
        if (_missed.Count > 0)
            menu.Items.Add(NovaMenu.Item(_missed.Count == 1 ? "Show missed notification" : $"Show {_missed.Count} missed notifications", ShowMissed));
        if (NotificationChatService.Current is { IsEnabled: true } chat)
            menu.Items.Add(NovaMenu.Item(chat.UnreadCount > 0 ? $"Notification chat ({chat.UnreadCount} new)" : "Notification chat", chat.ShowHistory));
        menu.Items.Add(NovaMenu.Item("Show a tip", ShowNow));
        menu.Items.Add(NovaMenu.Item("Preview done animation", () => PreviewActivity("done")));
        if (TipsSnoozedUntil is { } until)
            menu.Items.Add(NovaMenu.Item($"Resume tips (snoozed until {until:HH:mm})", ResumeTips));
        else
            menu.Items.Add(NovaMenu.Item("Snooze tips for 1 hour", () => SnoozeTips(TimeSpan.FromHours(1))));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var size = new System.Windows.Forms.ToolStripMenuItem("Size") { Padding = new System.Windows.Forms.Padding(0, 3, 0, 3) };
        NovaMenu.StyleDropDown(size);
        var small = IsSmall;
        size.DropDownItems.Add(NovaMenu.Item("Small", () => SetSize(true), isChecked: small));
        size.DropDownItems.Add(NovaMenu.Item("Normal", () => SetSize(false), isChecked: !small));
        menu.Items.Add(size);
        menu.Items.Add(NovaMenu.Item("Reset position", () => _window?.ResetPosition(), enabled: _window?.HasCustomPosition == true));
        menu.Items.Add(NovaMenu.Item(_persona.HasName ? "Change my name…" : "Tell Nova your name…", () =>
            // After the menu has fully closed, so taking focus for the text box sticks.
            Application.Current?.Dispatcher.BeginInvoke(() => ShowNamePrompt(change: true, activateNow: true), DispatcherPriority.Background)));
        menu.Items.Add(NovaMenu.Item("Read notifications aloud", () =>
        {
            var on = !VoiceEnabled;
            SetVoiceEnabled(on);
            SettingChanged?.Invoke(VoiceSettingKey, on ? "true" : "false");
        }, isChecked: VoiceEnabled));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(NovaMenu.Item("Hide Nova", () =>
        {
            SetEnabled(false);
            EnabledChanged?.Invoke(false);
        }));
        menu.Show(screenPt);
    }

    private void SetSize(bool small)
    {
        SetNovaSetting(SizeSettingKey, small ? "small" : "normal");
        _window?.SetSmall(small);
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

    /// <summary>True when the foreground window (other than the desktop/shell) covers its whole monitor (optionally: only that monitor).</summary>
    private static bool ForegroundCoversMonitor(nint onlyMonitor = 0)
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
            if (mon == 0 || (onlyMonitor != 0 && mon != onlyMonitor)) return false;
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
