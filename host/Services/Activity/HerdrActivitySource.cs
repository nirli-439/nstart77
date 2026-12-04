using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services.Activity;

/// <summary>
/// Watches Herdr's coding agents and reports when one finishes (working → done/idle), needs the user
/// (→ blocked) or fails (working → error).
/// <para>
/// Preferred: one long-running <c>herdr-core events --json</c> (JSON lines: a <c>{seq, terminals}</c> snapshot,
/// then JSON-RPC <c>event</c> notifications <c>{type, terminal, seq, data}</c> and a <c>heartbeat</c> every 15 s;
/// <c>missed</c> + a fresh snapshot when we fall behind). It is restarted with back-off if it exits or goes
/// silent, and is tied to our lifetime with a kill-on-close job object.
/// Fallback (no herdr-core, or it keeps failing): <c>herdr-app ls</c> every ~3 s, only while herdr-app runs.
/// </para>
/// The first snapshot is only a baseline (no events), and "working" blips shorter than
/// <c>novaActivity.herdr.minWorkSeconds</c> (default 5) are ignored.
/// </summary>
public sealed class HerdrActivitySource : IActivitySource
{
    public const string MinWorkSecondsKey = "novaActivity.herdr.minWorkSeconds";
    private const int MaxTitle = 60;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SilentLimit = TimeSpan.FromSeconds(50);   // 3 missed heartbeats
    private static readonly TimeSpan DiffAfterGap = TimeSpan.FromSeconds(90);   // reconnect: diff if we were away less than this

    private readonly DatabaseService _db;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private Process? _proc;
    private string _mode = "stopped";

    // Only touched by the loop task.
    private readonly Dictionary<string, Term> _terms = new(StringComparer.Ordinal);
    private bool _baselined;
    private DateTime _lastAlive = DateTime.MinValue;
    private long _seq;
    private int _streamFailures;
    private DateTime _pollingSince;

    public HerdrActivitySource(DatabaseService db) => _db = db;

    public string Id => "herdr";
    public string DisplayName => "Herdr agents";
    public bool IsRunning { get { lock (_gate) return _cts != null; } }
    public event Action<ActivityEvent>? ActivityCompleted;

    public bool IsAvailable()
    {
        if ((_db.GetSetting("herdrEnabled") ?? "true") == "false") return false;
        return HerdrService.AppExe() != null || HerdrService.CoreExe() != null;
    }

    public string Describe() => _mode;

    public void Start()
    {
        lock (_gate)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _baselined = false;
            _streamFailures = 0;
            _loop = Task.Run(() => RunAsync(ct));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_cts == null) return;
            try { _cts.Cancel(); } catch { }
            _cts.Dispose();
            _cts = null;
            KillProc(_proc);
            _proc = null;
            _mode = "stopped";
        }
    }

    public void Dispose() => Stop();

    // ---------------------------------------------------------------- loop

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!HerdrIsUp())
                {
                    _mode = "waiting for Herdr to start";
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                var core = HerdrService.CoreExe();
                bool retryStream = _streamFailures >= 3 && DateTime.UtcNow - _pollingSince > TimeSpan.FromMinutes(2);
                if (core != null && (_streamFailures < 3 || retryStream))
                {
                    if (retryStream) _streamFailures = 2; // one more chance, then back to polling
                    _mode = "streaming herdr-core events";
                    var ok = await StreamAsync(core, ct);
                    if (ct.IsCancellationRequested) break;
                    _streamFailures = ok ? 0 : _streamFailures + 1;
                    if (_streamFailures >= 3) _pollingSince = DateTime.UtcNow;
                    await Task.Delay(TimeSpan.FromSeconds(ok ? 2 : Math.Min(30, 2 << Math.Min(_streamFailures, 4))), ct);
                }
                else
                {
                    _mode = "polling herdr-app ls";
                    await PollOnceAsync(ct);
                    await Task.Delay(PollInterval, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Debug.WriteLine($"HerdrActivitySource: {ex.Message}");
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch { break; }
            }
        }
    }

    /// <summary>herdr-app or a herdr-core server is running (we never start Herdr ourselves).</summary>
    private static bool HerdrIsUp()
    {
        try
        {
            if (HerdrService.IsRunning()) return true;
            return Process.GetProcessesByName("herdr-core").Length > 0;
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- streaming

    /// <summary>Runs one <c>herdr-core events</c> session. True if it delivered a snapshot (a healthy connection).</summary>
    private async Task<bool> StreamAsync(string core, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = core,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("events");
        psi.ArgumentList.Add("--json");

        Process? p;
        try { p = Process.Start(psi); }
        catch (Exception ex) { Debug.WriteLine($"HerdrActivitySource: start events: {ex.Message}"); return false; }
        if (p == null) return false;
        ChildProcessJob.Add(p);
        lock (_gate)
        {
            if (ct.IsCancellationRequested) { KillProc(p); p.Dispose(); return false; }
            _proc = p;
        }
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Debug.WriteLine($"herdr-core events: {e.Data}"); };
        try { p.BeginErrorReadLine(); } catch { }

        bool gotSnapshot = false;
        var lastLine = DateTime.UtcNow;
        using var done = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Watchdog: heartbeats come every 15 s; silence means a stuck pipe or a dead server.
        var watchdog = Task.Run(async () =>
        {
            try
            {
                while (!done.Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), done.Token);
                    if (DateTime.UtcNow - lastLine > SilentLimit) { KillProc(p); break; }
                }
            }
            catch { }
        });
        using var reg = ct.Register(() => KillProc(p));
        try
        {
            while (true)
            {
                string? line;
                try { line = await p.StandardOutput.ReadLineAsync(); }
                catch { break; }
                if (line == null) break;
                lastLine = DateTime.UtcNow;
                if (line.Length == 0) continue;
                try
                {
                    if (HandleLine(line)) gotSnapshot = true;
                }
                catch (Exception ex) { Debug.WriteLine($"HerdrActivitySource: bad line: {ex.Message}"); }
            }
        }
        finally
        {
            done.Cancel();
            KillProc(p);
            lock (_gate) { if (_proc == p) _proc = null; }
            try { p.Dispose(); } catch { }
        }
        return gotSnapshot;
    }

    /// <summary>Handles one JSON line of <c>herdr-core events</c>. True when it was a snapshot.</summary>
    internal bool HandleLine(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return false;

        if (root.TryGetProperty("terminals", out var terms) && terms.ValueKind == JsonValueKind.Array)
        {
            _seq = Long(root, "seq") ?? _seq;
            ApplySnapshot(terms);
            return true;
        }

        var method = Str(root, "method");
        if (!root.TryGetProperty("params", out var prm) || prm.ValueKind != JsonValueKind.Object) { _lastAlive = DateTime.UtcNow; return false; }
        switch (method)
        {
            case "heartbeat":
                _lastAlive = DateTime.UtcNow;
                return false;
            case "missed":
                // A fresh snapshot follows (or is included): diff against what we knew.
                if (prm.TryGetProperty("terminals", out var mt) && mt.ValueKind == JsonValueKind.Array)
                {
                    _seq = Long(prm, "seq") ?? _seq;
                    ApplySnapshot(mt);
                    return true;
                }
                return false;
            case "event":
                {
                    var seq = Long(prm, "seq");
                    if (seq is { } s) { if (s <= _seq) return false; _seq = s; }
                    var type = Str(prm, "type") ?? "";
                    var addr = Str(prm, "terminal");
                    if (string.IsNullOrEmpty(addr)) return false;
                    prm.TryGetProperty("data", out var data);
                    ApplyEvent(type, addr, data);
                    _lastAlive = DateTime.UtcNow;
                    return false;
                }
        }
        return false;
    }

    private void ApplySnapshot(JsonElement terminals)
    {
        // First connection: baseline only. Reconnect after a short gap: report what changed meanwhile.
        bool emit = _baselined && DateTime.UtcNow - _lastAlive < DiffAfterGap;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in terminals.EnumerateArray())
        {
            var addr = Str(t, "address");
            if (string.IsNullOrEmpty(addr)) continue;
            seen.Add(addr);
            ApplyTerminalFields(addr, t, emit);
        }
        foreach (var gone in _terms.Keys.Where(k => !seen.Contains(k)).ToList()) _terms.Remove(gone);
        _baselined = true;
        _lastAlive = DateTime.UtcNow;
    }

    private void ApplyEvent(string type, string addr, JsonElement data)
    {
        switch (type)
        {
            case "removed":
                _terms.Remove(addr);
                return;
            case "finished":
            case "lost":
                if (_terms.TryGetValue(addr, out var t))
                {
                    t.Finished = true;
                    t.Status = null;
                    t.EpisodeStart = null;
                }
                return;
        }
        if (data.ValueKind != JsonValueKind.Object) return;
        ApplyTerminalFields(addr, data, emit: _baselined);
    }

    /// <summary>Merges whatever fields <paramref name="el"/> carries (full terminal, or an event's partial data).</summary>
    private void ApplyTerminalFields(string addr, JsonElement el, bool emit)
    {
        bool isNew = !_terms.TryGetValue(addr, out var t);
        t ??= new Term(addr);
        if (isNew) _terms[addr] = t;

        if (el.TryGetProperty("title", out var title) && title.ValueKind is JsonValueKind.String or JsonValueKind.Null) t.Title = title.GetString();
        if (el.TryGetProperty("name", out var name) && name.ValueKind is JsonValueKind.String or JsonValueKind.Null) t.Name = name.GetString();
        if (Str(el, "state") is { } st) t.Finished = st == "finished";
        if (el.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Object && Str(labels, "where") is { } where)
        {
            var cut = where.LastIndexOf(" / ", StringComparison.Ordinal);
            t.Space = cut > 0 ? where[..cut] : where;
            t.Tab = cut > 0 ? where[(cut + 3)..] : null;
        }

        if (!el.TryGetProperty("status", out var status)) return; // this change didn't touch the status
        string? state = null, app = null, sTitle = null, kind = null, msg = null;
        if (status.ValueKind == JsonValueKind.Object)
        {
            state = Str(status, "state");
            app = Str(status, "app");
            sTitle = Str(status, "title");
            kind = Str(status, "kind");
            msg = Str(status, "msg");
        }
        var changedAt = Long(el, "status_ms") is { } ms && ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : DateTime.UtcNow;
        if (changedAt > DateTime.UtcNow) changedAt = DateTime.UtcNow;
        if (app != null) t.App = app;
        // The task title usually comes with "working" and is often left out of the final "done": keep it for the episode.
        bool newEpisode = state == "working" && t.Status is not ("working" or "blocked");
        if (sTitle != null || newEpisode) t.StatusTitle = sTitle;
        t.Kind = kind;
        t.Msg = msg;
        Transition(t, state, changedAt, emit && !isNew);
    }

    // ---------------------------------------------------------------- polling fallback

    private async Task PollOnceAsync(CancellationToken ct)
    {
        var app = HerdrService.AppExe();
        if (app == null || !HerdrService.IsRunning()) { _lastAlive = DateTime.MinValue; return; }
        var (code, stdout) = await RunAsync(app, new[] { "ls" }, TimeSpan.FromSeconds(4), ct);
        if (code != 0) return;
        List<HerdrService.HerdrSpace> spaces;
        try { spaces = HerdrService.ParseLs(stdout); } catch { return; }
        bool emit = _baselined && DateTime.UtcNow - _lastAlive < DiffAfterGap;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sp in spaces)
            foreach (var tab in sp.Tabs)
                foreach (var term in tab.Terminals)
                {
                    seen.Add(term.Terminal);
                    bool isNew = !_terms.TryGetValue(term.Terminal, out var t);
                    t ??= new Term(term.Terminal);
                    if (isNew) _terms[term.Terminal] = t;
                    t.Space = sp.Name;
                    t.Tab = tab.Name;
                    t.Name = term.Name;
                    if (term.App != null) t.App = term.App;
                    Transition(t, term.Status, DateTime.UtcNow, emit && !isNew);
                }
        foreach (var gone in _terms.Keys.Where(k => !seen.Contains(k)).ToList()) _terms.Remove(gone);
        _baselined = true;
        _lastAlive = DateTime.UtcNow;
    }

    // ---------------------------------------------------------------- transitions

    private void Transition(Term t, string? next, DateTime changedAt, bool emit)
    {
        var prev = t.Status;
        if (prev == next) return;
        t.Status = next;

        if (next == "working")
        {
            // Blocked → working (the user answered) continues the same episode.
            if (prev != "blocked" || t.EpisodeStart == null) t.EpisodeStart = changedAt;
            return;
        }
        if (!emit || t.Finished) { if (next != "blocked") t.EpisodeStart = null; return; }

        ActivityKind? kind = null;
        if (next == "blocked") kind = ActivityKind.NeedsInput;
        else if (prev == "working" && next is "done" or "idle")
        {
            var worked = DateTime.UtcNow - (t.EpisodeStart ?? DateTime.UtcNow);
            if (worked >= MinWorking()) kind = ActivityKind.Done;
        }
        else if (prev == "working" && next == "error") kind = ActivityKind.Failed;

        if (next != "blocked") t.EpisodeStart = null;
        if (kind is { } k) _ = EmitAsync(t, k);
    }

    private TimeSpan MinWorking()
    {
        try
        {
            if (double.TryParse(_db.GetSetting(MinWorkSecondsKey), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0)
                return TimeSpan.FromSeconds(Math.Min(s, 3600));
        }
        catch { }
        return TimeSpan.FromSeconds(5);
    }

    private async Task EmitAsync(Term t, ActivityKind kind)
    {
        // Snapshot the fields now; the term keeps changing.
        var addr = t.Address;
        var app = PrettyApp(t.App);
        string? title = BestTitle(t.StatusTitle, t.Title, t.Name, t.Tab, t.Space);
        if (title == null)
        {
            // Polling mode (or a terminal that never set a title): `hc get` knows the agent's own title.
            var core = HerdrService.CoreExe();
            if (core != null)
            {
                try
                {
                    var (code, json) = await RunAsync(core, new[] { "get", addr, "--json" }, TimeSpan.FromSeconds(3), CancellationToken.None);
                    if (code == 0 && json.TrimStart().StartsWith('{'))
                    {
                        using var doc = JsonDocument.Parse(json);
                        var r = doc.RootElement;
                        string? st = r.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.Object ? Str(s, "title") : null;
                        title = BestTitle(st, Str(r, "title"), Str(r, "name"), t.Tab, t.Space);
                    }
                }
                catch { }
            }
        }
        title ??= Clip(t.Space) ?? app;

        string? detail = kind switch
        {
            ActivityKind.NeedsInput => NeedsText(t.Kind, t.Msg, t.Space),
            _ => !string.IsNullOrWhiteSpace(t.Space) && !string.Equals(t.Space, title, StringComparison.OrdinalIgnoreCase) ? $"in {t.Space}" : null,
        };

        var evt = new ActivityEvent("Herdr", app, title, detail, kind, () => Focus(addr)) { Key = addr };
        try { ActivityCompleted?.Invoke(evt); } catch (Exception ex) { Debug.WriteLine($"HerdrActivitySource: {ex.Message}"); }
    }

    private void Focus(string addr)
    {
        _ = Task.Run(async () =>
        {
            try { await new HerdrService(_db).FocusAgentAsync(addr, () => { }); }
            catch (Exception ex) { Debug.WriteLine($"HerdrActivitySource: focus {addr}: {ex.Message}"); }
        });
    }

    private static string? NeedsText(string? kind, string? msg, string? space)
    {
        var what = kind switch
        {
            "permission" => "needs your approval",
            "question" => "has a question",
            "auth" => "needs you to sign in",
            _ => "is waiting for you",
        };
        var m = Clip(Clean(msg), 70);
        var where = string.IsNullOrWhiteSpace(space) ? "" : $" in {space}";
        return m != null ? $"{Capitalize(what)}{where}: {m}" : $"{Capitalize(what)}{where}";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // ---------------------------------------------------------------- naming

    /// <summary>
    /// The best human label: the agent's own task title (7501 status title, then the terminal title it set),
    /// then the terminal/pane name, then the tab name if it isn't just a number, then the space name. ≤ 60 chars.
    /// </summary>
    public static string? BestTitle(string? statusTitle, string? terminalTitle, string? name, string? tab, string? space)
    {
        foreach (var c in new[] { statusTitle, terminalTitle, name })
            if (Clean(c) is { } s) return Clip(s);
        var tb = Clean(tab);
        if (tb != null && !tb.All(char.IsDigit)) return Clip(tb);
        return Clip(Clean(space));
    }

    private static readonly HashSet<string> NotATitle = new(StringComparer.OrdinalIgnoreCase)
    {
        "pwsh", "powershell", "bash", "zsh", "sh", "fish", "cmd", "nu", "claude", "claude code", "codex", "gemini", "~",
        "administrator: windows powershell", "windows powershell", "command prompt",
    };

    /// <summary>Strips spinner glyphs ("✳ Fix login" → "Fix login") and rejects paths / bare shell or program names.</summary>
    internal static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        int i = 0;
        while (i < s.Length && !char.IsLetterOrDigit(s[i]) && s[i] != '"' && s[i] != '(' && s[i] != '[') i++;
        s = s[i..].Trim();
        if (s.Length == 0) return null;
        if (s.Contains(":\\") || s.StartsWith('/') || s.StartsWith("\\\\") || s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (NotATitle.Contains(s)) return null;
        return string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    internal static string? Clip(string? s, int max = MaxTitle)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.Length <= max) return s;
        var cut = s[..(max - 1)];
        var sp = cut.LastIndexOf(' ');
        if (sp > max * 0.6) cut = cut[..sp];
        return cut.TrimEnd(' ', ',', '.', ':', ';', '-') + "…";
    }

    public static string PrettyApp(string? app) => (app ?? "").Trim().ToLowerInvariant() switch
    {
        "" => "Agent",
        "claude-code" or "claude" => "Claude Code",
        "codex" or "codex-cli" => "Codex",
        "gemini" or "gemini-cli" => "Gemini CLI",
        "opencode" => "OpenCode",
        "cursor-agent" or "cursor" => "Cursor Agent",
        "aider" => "Aider",
        "copilot" or "copilot-cli" => "Copilot CLI",
        "amp" => "Amp",
        "goose" => "Goose",
        var other => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(other.Replace('-', ' ').Replace('_', ' ')),
    };

    // ---------------------------------------------------------------- helpers

    private sealed class Term
    {
        public Term(string address) => Address = address;
        public string Address { get; }
        public string? Status;
        public string? App, StatusTitle, Kind, Msg, Title, Name, Space, Tab;
        public bool Finished;
        public DateTime? EpisodeStart;
    }

    private static void KillProc(Process? p)
    {
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }

    private static async Task<(int Code, string Stdout)> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process? p = null;
        try
        {
            p = Process.Start(psi);
            if (p == null) return (-1, "");
            ChildProcessJob.Add(p);
            var outTask = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await p.WaitForExitAsync(cts.Token);
            return (p.ExitCode, await outTask);
        }
        catch
        {
            KillProc(p);
            return (-1, "");
        }
        finally
        {
            p?.Dispose();
        }
    }

    private static string? Str(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;
}
