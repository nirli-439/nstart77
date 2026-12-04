using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

/// <summary>One line Nova says on its own (greeting, quip, celebration). <see cref="Rtl"/> when the text is Hebrew.</summary>
public sealed record NovaLine(string Title, string Text, bool Rtl = false);

/// <summary>
/// Nova's voice: the user's name (<c>userName</c>), varied phrasing pools, day/time awareness and small usage
/// milestones. Pure logic + settings; <see cref="TipsAssistantService"/> decides when anything is shown.
/// Settings: <c>userName</c>, <c>userNameAsked</c>, <c>novaPersonality</c> (default on), <c>novaStats</c> (JSON).
/// </summary>
public sealed class NovaPersonality
{
    public const string UserNameKey = "userName";
    public const string NameAskedKey = "userNameAsked";
    public const string PersonalityKey = "novaPersonality";
    public const string StatsKey = "novaStats";
    public const int MaxNameLength = 30;

    private static readonly int[] LaunchMilestones = { 100, 250, 500, 1000, 2500, 5000, 10000 };
    private static readonly int[] StreakMilestones = { 3, 7, 14, 30, 60, 100, 365 };

    /// <summary>Built-in commands whose very first use earns a small cheer (id → friendly name).</summary>
    private static readonly Dictionary<string, string> FeatureNames = new(StringComparer.Ordinal)
    {
        ["cmd:clipboard"] = "Clipboard History",
        ["cmd:snippets"] = "Snippets",
        ["cmd:quicklinks"] = "Quicklinks",
        ["cmd:files"] = "File Search",
        ["cmd:notes"] = "Floating Notes",
        ["cmd:emoji"] = "Emoji & Symbols",
        ["cmd:color-picker"] = "the Color Picker",
        ["cmd:capture-area"] = "Capture Area",
        ["cmd:capture-ocr"] = "screen OCR",
        ["cmd:switch-windows"] = "the Task Switcher",
        ["cmd:dev-tools"] = "Developer Tools",
        ["cmd:quick-timers"] = "Quick Timers",
        ["cmd:passwords"] = "Passwords",
        ["cmd:projects"] = "Projects",
        ["cmd:ssh-hosts"] = "SSH Quick Connect",
        ["cmd:text-transform"] = "Smart Text Transform",
        ["cmd:tasks"] = "Tasks",
        ["cmd:ask-gemini"] = "Ask Gemini",
        ["cmd:gemini-voice"] = "Gemini Voice",
        ["cmd:world-clock"] = "World Clock",
        ["cmd:system-dashboard"] = "the System Dashboard",
        ["cmd:paste-seq"] = "Paste Sequentially",
        ["cmd:install-packages"] = "Install Software",
        ["cmd:widget-new-note"] = "sticky note widgets",
    };

    private readonly DatabaseService _db;
    private readonly Random _rng = new();
    private readonly object _statsLock = new();

    public NovaPersonality(DatabaseService db) => _db = db;

    // ---------- Name ----------

    /// <summary>Trim, strip control/format characters, collapse whitespace, cap at <see cref="MaxNameLength"/>.</summary>
    public static string SanitizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool lastSpace = false;
        foreach (var ch in raw)
        {
            var cat = char.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                continue;
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace && sb.Length > 0) sb.Append(' ');
                lastSpace = true;
                continue;
            }
            sb.Append(ch);
            lastSpace = false;
        }
        var s = sb.ToString().Trim();
        if (s.Length > MaxNameLength)
        {
            s = s[..MaxNameLength];
            if (char.IsHighSurrogate(s[^1])) s = s[..^1]; // don't leave half an emoji
            s = s.TrimEnd();
        }
        return s;
    }

    public static bool HasHebrew(string? s) => !string.IsNullOrEmpty(s) && s.Any(c => c >= (char)0x0590 && c <= (char)0x05FF); // Hebrew block

    public string UserName => SanitizeName(SafeGet(UserNameKey));

    public bool HasName => UserName.Length > 0;

    /// <summary>True when Nova should ask for a name: none stored and the user never skipped the question.</summary>
    public bool NeedsNamePrompt => !HasName && SafeGet(NameAskedKey) != "true";

    public bool PersonalityEnabled => (SafeGet(PersonalityKey) ?? "true") != "false";

    /// <summary>Stores the sanitized name (empty clears it). Returns what was stored.</summary>
    public string SaveName(string? raw)
    {
        var name = SanitizeName(raw);
        _db.SetSetting(UserNameKey, name);
        _db.SetSetting(NameAskedKey, "true");
        return name;
    }

    public void SkipName() => _db.SetSetting(NameAskedKey, "true");

    private bool HebrewMode => HasHebrew(UserName);

    // ---------- Phrasing ----------

    private string Pick(IReadOnlyList<string> pool) => pool[_rng.Next(pool.Count)];

    /// <summary>Picks from the "with name" pool when a name is set, otherwise from the name-less pool.</summary>
    private string PickNamed(IReadOnlyList<string> named, IReadOnlyList<string> plain)
    {
        var name = UserName;
        return name.Length > 0 ? Pick(named).Replace("{name}", name) : Pick(plain);
    }

    private static int TimeBucket(DateTime now) => now.Hour switch
    {
        >= 5 and < 12 => 0,   // morning
        >= 12 and < 17 => 1,  // afternoon
        >= 17 and < 22 => 2,  // evening
        _ => 3,               // night
    };

    /// <summary>The short time-of-day greeting, e.g. "Good morning, Dana ☀️" (Hebrew when the name is Hebrew).</summary>
    public string GreetingPhrase(DateTime now)
    {
        var name = UserName;
        var b = TimeBucket(now);
        if (HebrewMode)
        {
            var he = b switch { 0 => "בוקר טוב", 1 => "צהריים טובים", 2 => "ערב טוב", _ => "לילה טוב" };
            var emoji = b switch { 0 => " ☀️", 3 => " 🌙", _ => "" };
            return $"{he}, {name}{emoji}";
        }
        var en = b switch { 0 => "Good morning", 1 => "Good afternoon", 2 => "Good evening", _ => "Hey there, night owl" };
        var e = b switch { 0 => " ☀️", 3 => " 🌙", _ => "" };
        if (name.Length == 0) return en + e;
        return b == 3 ? $"Hey {name}, night owl{e}" : $"{en}, {name}{e}";
    }

    /// <summary>Once-a-day hello, with a small day-aware follow-up line.</summary>
    public NovaLine DailyGreeting(DateTime now)
    {
        var greet = GreetingPhrase(now);
        if (HebrewMode)
        {
            var heFollow = now.DayOfWeek switch
            {
                DayOfWeek.Friday => "סוף שבוע באופק. מה נעשה היום?",
                DayOfWeek.Saturday => "שבת שלום! אני כאן אם צריך משהו.",
                DayOfWeek.Sunday => "שבוע חדש, דף חדש. אני כאן כשצריך.",
                _ => Pick(new[] { "אני כאן כשצריך. לחיצה עליי פותחת חיפוש.", "שיהיה יום טוב! אני בפינה אם צריך.", "מוכנים? אני כאן לכל חיפוש." }),
            };
            return new NovaLine(greet, heFollow, Rtl: true);
        }
        var follow = now.DayOfWeek switch
        {
            DayOfWeek.Friday => Pick(new[] { "It's Friday! Let's wrap the week up nicely.", "Friday mode: on. What are we finishing today?" }),
            DayOfWeek.Saturday or DayOfWeek.Sunday => Pick(new[] { "Weekend hours. I'll keep things quiet.", "Happy weekend! I'm around if you need me." }),
            DayOfWeek.Monday => Pick(new[] { "Fresh week, fresh start. I'm here when you need me.", "Monday again! Let's ease into it." }),
            _ => Pick(new[] { "I'm right here if you need anything. Click me to search.", "Hope it's a good one. I'll be in my corner.", "Ready when you are. Click me any time." }),
        };
        return new NovaLine(greet, follow);
    }

    /// <summary>Said after Nova wakes up from a nap.</summary>
    public NovaLine WakeLine()
    {
        if (HebrewMode)
            return new NovaLine("נובה", Pick(new[] { $"ברוך שובך, {UserName}! נמנמתי קצת.", $"אה, {UserName}! חזרת. בדיוק חלמתי על קיצורי מקלדת." }), Rtl: true);
        var text = PickNamed(
            new[] { "Welcome back, {name}! I was just resting my eyes.", "Oh hi, {name}! I may have dozed off for a second.", "{name}! You're back. I was dreaming about keyboard shortcuts." },
            new[] { "Welcome back! I was just resting my eyes.", "Oh, hi! I may have dozed off for a second.", "You're back! I was dreaming about keyboard shortcuts." });
        return new NovaLine("Nova", text);
    }

    /// <summary>A small, rare idle remark; aware of late nights and weekends.</summary>
    public NovaLine IdleQuip(DateTime now)
    {
        var name = UserName;
        if (HebrewMode)
        {
            string he;
            if (now.Hour >= 0 && now.Hour < 5) he = $"מאוחר, {name}. אל תשכח/י לנוח קצת 🌙";
            else if (now.DayOfWeek == DayOfWeek.Friday && now.Hour >= 12) he = "שישי בצהריים. אולי הגיע הזמן לסגור את המחשב? 😉";
            else he = Pick(new[] { "תזכורת קטנה: לשתות מים 💧", "רגע לנשום ולהתמתח?", $"{name}, ידעת? Ctrl+K על כל תוצאה פותח את כל הפעולות." });
            return new NovaLine("נובה", he, Rtl: true);
        }

        string text;
        if (now.Hour >= 0 && now.Hour < 5)
            text = PickNamed(
                new[] { "It's late, {name}. Don't forget to rest 🌙", "Burning the midnight oil, {name}? Remember to sleep sometime." },
                new[] { "It's late. Don't forget to rest 🌙", "Burning the midnight oil? Remember to sleep sometime." });
        else if (now.DayOfWeek == DayOfWeek.Friday && now.Hour >= 15)
            text = PickNamed(
                new[] { "Friday afternoon, {name}. The weekend is in sight!", "{name}, it's almost the weekend. You've earned it." },
                new[] { "Friday afternoon. The weekend is in sight!", "It's almost the weekend. You've earned it." });
        else if (now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            text = PickNamed(
                new[] { "Working on a weekend, {name}? I'll keep you company.", "Weekend tinkering, {name}? Don't forget to have fun too." },
                new[] { "Working on a weekend? I'll keep you company.", "Weekend tinkering? Don't forget to have fun too." });
        else if (now.Hour >= 13 && now.Hour < 15)
            text = PickNamed(
                new[] { "Post-lunch slump, {name}? A short walk works wonders.", "{name}, a glass of water might be a nice idea right about now 💧" },
                new[] { "Post-lunch slump? A short walk works wonders.", "A glass of water might be a nice idea right about now 💧" });
        else
            text = PickNamed(
                new[] { "Just checking in, {name}. Everything running smoothly?", "{name}, a quick stretch break? Your shoulders will thank you.", "Still here, {name}. Watching the pixels, keeping them in line.", "Psst, {name}: Ctrl+K on any result shows every action for it." },
                new[] { "Just checking in. Everything running smoothly?", "Quick stretch break? Your shoulders will thank you.", "Still here. Watching the pixels, keeping them in line.", "Psst: Ctrl+K on any result shows every action for it." });
        return new NovaLine("Nova", text);
    }

    /// <summary>Asks for a name the first time.</summary>
    public static NovaLine NamePrompt(bool change) => change
        ? new NovaLine("Your name", "What should I call you from now on?")
        : new NovaLine("Hi, I'm Nova!", "What should I call you?");

    public NovaLine NameSaved(string name)
    {
        if (name.Length == 0) return new NovaLine("Nova", "Okay! I'll keep it simple then.");
        if (HasHebrew(name)) return new NovaLine("נעים מאוד!", Pick(new[] { $"נעים להכיר, {name}! אני כאן כשצריך.", $"מעולה, {name}. נהיה חברים טובים." }), Rtl: true);
        return new NovaLine("Nice to meet you!", Pick(new[] { $"Great to meet you, {name}! I'll be right here when you need me.", $"{name}, got it. We're going to get along just fine." }));
    }

    /// <summary>Sometimes addresses the user by name in a tip ("Dana, try typing ..."). Name-less text otherwise.</summary>
    public string PersonalizeTip(string text)
    {
        var name = UserName;
        if (name.Length == 0 || _rng.Next(3) != 0 || text.Length < 2) return text;
        var firstWord = text.Split(' ', 2)[0];
        if (ImperativeStarts.Contains(firstWord))
            return $"{name}, {char.ToLowerInvariant(text[0])}{text[1..]}";
        return $"Here's one for you, {name}: {text}";
    }

    private static readonly HashSet<string> ImperativeStarts = new(StringComparer.Ordinal)
    {
        "Press", "Type", "Start", "Search", "Run", "Pick", "Find", "See", "Format", "Save", "Sort", "Set", "Open",
    };

    private DateTime _lastIntroAt = DateTime.MinValue;

    /// <summary>Occasionally (at most every ~20 min) opens a notification with the user's name.</summary>
    public string PersonalizeNotification(string body)
    {
        var name = UserName;
        if (name.Length == 0 || string.IsNullOrWhiteSpace(body)) return body;
        if (DateTime.Now - _lastIntroAt < TimeSpan.FromMinutes(20) || _rng.Next(2) != 0) return body;
        _lastIntroAt = DateTime.Now;
        var intro = Pick(new[] { "Heads up, {name} — ", "{name}, quick note: ", "Psst, {name} — " }).Replace("{name}", name);
        return intro + body;
    }

    // ---------- Usage stats & milestones ----------

    private sealed class Stats
    {
        public int Launches { get; set; }
        public string? LastDay { get; set; }
        public int Streak { get; set; }
        public string? GreetedDay { get; set; }
        public List<string> Celebrated { get; set; } = new();
    }

    private Stats LoadStats(out bool fresh)
    {
        fresh = false;
        try
        {
            var raw = SafeGet(StatsKey);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var s = JsonSerializer.Deserialize<Stats>(raw);
                if (s != null)
                {
                    s.Celebrated ??= new List<string>();
                    if (s.Launches < 0) s.Launches = 0;
                    if (s.Streak < 0) s.Streak = 0;
                    return s;
                }
            }
        }
        catch { }
        fresh = true;
        // First run of this feature: seed from usage history so existing users don't get long-past milestones.
        var seeded = new Stats();
        try { seeded.Launches = Math.Max(0, _db.GetFrecency().Sum(f => Math.Max(0, f.Count))); } catch { }
        foreach (var m in LaunchMilestones) if (m <= seeded.Launches) seeded.Celebrated.Add($"launch-{m}");
        return seeded;
    }

    private void SaveStats(Stats s)
    {
        try { _db.SetSetting(StatsKey, JsonSerializer.Serialize(s)); } catch { }
    }

    private static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>True once per calendar day (marks the day as greeted).</summary>
    public bool TryClaimDailyGreeting(DateTime now)
    {
        lock (_statsLock)
        {
            var s = LoadStats(out _);
            var today = DayKey(now);
            if (s.GreetedDay == today) return false;
            s.GreetedDay = today;
            SaveStats(s);
            return true;
        }
    }

    /// <summary>
    /// Counts a launch from the launcher (frecency record) and returns a celebration when a milestone is hit:
    /// first use of a notable feature, a streak of days, or the 100th/250th/... launch. Null otherwise.
    /// </summary>
    public NovaLine? RecordLaunch(string itemId, int useCount, DateTime now)
    {
        lock (_statsLock)
        {
            var s = LoadStats(out var fresh);
            // A freshly seeded count already includes this use (it was recorded before we were called).
            if (!fresh) s.Launches++;
            var today = DayKey(now);
            if (s.LastDay != today)
            {
                var yesterday = DayKey(now.AddDays(-1));
                s.Streak = s.LastDay == yesterday ? s.Streak + 1 : 1;
                s.LastDay = today;
            }

            NovaLine? result = null;
            var name = UserName;
            string Named(string withName, string plain) => name.Length > 0 ? withName.Replace("{name}", name) : plain;

            foreach (var m in LaunchMilestones)
            {
                var key = $"launch-{m}";
                if (s.Launches >= m && !s.Celebrated.Contains(key))
                {
                    s.Celebrated.Add(key);
                    result = new NovaLine($"{m:N0} launches! 🎉", Named(
                        $"That's launch number {m:N0}, {{name}}. Look at you go!",
                        $"That's launch number {m:N0}. Look at you go!"));
                }
            }

            if (result == null)
            {
                foreach (var m in StreakMilestones)
                {
                    var key = $"streak-{m}";
                    if (s.Streak == m && !s.Celebrated.Contains(key))
                    {
                        s.Celebrated.Add(key);
                        result = new NovaLine($"{m}-day streak 🔥", Named(
                            $"{m} days in a row together, {{name}}. I like this routine!",
                            $"{m} days in a row together. I like this routine!"));
                        break;
                    }
                }
            }

            if (result == null && useCount == 1 && FeatureNames.TryGetValue(itemId, out var feature))
            {
                var key = "first:" + itemId;
                if (!s.Celebrated.Contains(key))
                {
                    s.Celebrated.Add(key);
                    result = new NovaLine("First time! ✨", Named(
                        $"Nice, {{name}}! You just tried {feature} for the first time.",
                        $"Nice! You just tried {feature} for the first time."));
                }
            }

            // Streak milestones repeat if a streak breaks and is rebuilt; let them be earned again.
            if (s.Streak == 1) s.Celebrated.RemoveAll(k => k.StartsWith("streak-", StringComparison.Ordinal));

            SaveStats(s);
            return result;
        }
    }

    private string? SafeGet(string key)
    {
        try { return _db.GetSetting(key); } catch { return null; }
    }
}
