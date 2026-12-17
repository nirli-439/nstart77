using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RaycastPersonal.Services;

/// <summary>
/// Keep Awake add-on (Caffeine-style): stops Windows from sleeping, indefinitely, for a while, or while an app runs.
/// SetThreadExecutionState(ES_CONTINUOUS) is per-thread, so a dedicated background thread owns the request and
/// clears it when the session ends. Indefinite / timed / while-app sessions survive an nstart77 restart.
/// </summary>
public sealed class KeepAwakeService : IDisposable
{
    public static KeepAwakeService? Current { get; set; }

    public const string AddonId = "keep-awake";
    private const string StateKey = "keepAwake.state";        // "" | "on" | "until:<unix ms>" | "app:<process name>"
    private const string DisplayKey = "keepAwake.keepDisplay"; // keep the screen on too (default false)

    [Flags]
    private enum ExecState : uint
    {
        SystemRequired = 0x00000001,
        DisplayRequired = 0x00000002,
        Continuous = 0x80000000,
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern ExecState SetThreadExecutionState(ExecState flags);

    private readonly DatabaseService _db;
    private readonly Action<string, object?>? _broadcast;
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _disposed;

    private string _mode = "off";        // off | on | until | app
    private DateTime? _until;            // UTC, mode == until
    private string _app = "";            // process name without .exe, mode == app
    private bool _keepDisplay;
    private bool _appSeen;               // the watched app has been seen running in this session

    /// <summary>Raised (on the keep-awake thread) whenever the session starts, ends or changes.</summary>
    public event Action? Changed;

    public KeepAwakeService(DatabaseService db, Action<string, object?>? broadcast = null)
    {
        _db = db;
        _broadcast = broadcast;
        _keepDisplay = string.Equals(_db.GetSetting(DisplayKey), "true", StringComparison.OrdinalIgnoreCase);
        RestoreState();
        _thread = new Thread(Loop) { IsBackground = true, Name = "KeepAwake" };
        _thread.Start();
    }

    public bool IsActive { get { lock (_gate) return _mode != "off"; } }

    private void RestoreState()
    {
        var raw = (_db.GetSetting(StateKey) ?? "").Trim();
        if (raw == "on") _mode = "on";
        else if (raw.StartsWith("until:", StringComparison.Ordinal) && long.TryParse(raw[6..], out var ms))
        {
            var until = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
            if (until > DateTime.UtcNow) { _mode = "until"; _until = until; }
        }
        else if (raw.StartsWith("app:", StringComparison.Ordinal) && raw.Length > 4)
        {
            _mode = "app";
            _app = raw[4..];
        }
    }

    private void PersistState()
    {
        var raw = _mode switch
        {
            "on" => "on",
            "until" when _until.HasValue => "until:" + new DateTimeOffset(_until.Value).ToUnixTimeMilliseconds(),
            "app" => "app:" + _app,
            _ => "",
        };
        try { _db.SetSetting(StateKey, raw); } catch { }
    }

    /// <summary>Starts a session. minutes &gt; 0 = timed; app = while that process runs; otherwise indefinite.</summary>
    public (bool ok, string message) Start(int minutes = 0, string? app = null, bool? keepDisplay = null)
    {
        lock (_gate)
        {
            if (keepDisplay.HasValue)
            {
                _keepDisplay = keepDisplay.Value;
                try { _db.SetSetting(DisplayKey, _keepDisplay ? "true" : "false"); } catch { }
            }
            app = NormalizeProcessName(app);
            if (!string.IsNullOrEmpty(app))
            {
                _mode = "app"; _app = app; _until = null; _appSeen = false;
            }
            else if (minutes > 0)
            {
                _mode = "until"; _until = DateTime.UtcNow.AddMinutes(Math.Min(minutes, 60 * 24 * 7)); _app = "";
            }
            else
            {
                _mode = "on"; _until = null; _app = "";
            }
            PersistState();
        }
        _wake.Set();
        return (true, Describe());
    }

    public (bool ok, string message) Stop()
    {
        lock (_gate)
        {
            _mode = "off"; _until = null; _app = ""; _appSeen = false;
            PersistState();
        }
        _wake.Set();
        return (true, "Keep Awake is off: your PC can sleep normally again");
    }

    public void SetKeepDisplay(bool on)
    {
        lock (_gate)
        {
            _keepDisplay = on;
            try { _db.SetSetting(DisplayKey, on ? "true" : "false"); } catch { }
        }
        _wake.Set();
    }

    public static string NormalizeProcessName(string? name)
    {
        var n = (name ?? "").Trim().Trim('"');
        if (n.Length == 0) return "";
        n = Path.GetFileName(n);
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n;
    }

    public string Describe()
    {
        lock (_gate)
        {
            var screen = _keepDisplay ? " (screen stays on)" : "";
            return _mode switch
            {
                "on" => "Keeping your PC awake until you turn it off" + screen,
                "until" when _until.HasValue => $"Keeping your PC awake until {_until.Value.ToLocalTime():HH:mm}" + screen,
                "app" => $"Keeping your PC awake while {_app} is running" + screen,
                _ => "Keep Awake is off",
            };
        }
    }

    public object GetStatus()
    {
        lock (_gate)
        {
            return new
            {
                active = _mode != "off",
                mode = _mode,
                until = _until.HasValue ? new DateTimeOffset(_until.Value).ToUnixTimeMilliseconds() : 0,
                app = _app,
                appRunning = _mode == "app" && IsRunning(_app),
                keepDisplay = _keepDisplay,
                description = Describe(),
            };
        }
    }

    private static bool IsRunning(string processName)
    {
        if (string.IsNullOrEmpty(processName)) return false;
        try
        {
            var procs = Process.GetProcessesByName(processName);
            foreach (var p in procs) p.Dispose();
            return procs.Length > 0;
        }
        catch { return false; }
    }

    private void Loop()
    {
        ExecState applied = 0;
        string lastSignature = "";
        while (!_disposed)
        {
            bool active;
            bool display;
            bool ended = false;
            lock (_gate)
            {
                if (_mode == "until" && _until.HasValue && DateTime.UtcNow >= _until.Value) { _mode = "off"; _until = null; ended = true; }
                if (_mode == "app")
                {
                    var running = IsRunning(_app);
                    if (running) _appSeen = true;
                    // Ends once the app has run and then closed. Not seen yet = wait for it (it may still be starting).
                    else if (_appSeen) { _mode = "off"; _app = ""; _appSeen = false; ended = true; }
                }
                if (ended) PersistState();
                active = _mode != "off";
                display = _keepDisplay;
            }

            var want = active
                ? ExecState.Continuous | ExecState.SystemRequired | (display ? ExecState.DisplayRequired : 0)
                : ExecState.Continuous;
            if (want != applied)
            {
                try { SetThreadExecutionState(want); } catch { }
                applied = want;
            }

            var sig = $"{active}|{display}|{Describe()}";
            if (sig != lastSignature)
            {
                lastSignature = sig;
                try { Changed?.Invoke(); } catch { }
                try { _broadcast?.Invoke("keepAwake:changed", GetStatus()); } catch { }
            }

            _wake.WaitOne(TimeSpan.FromSeconds(active ? 15 : 60));
        }
        try { SetThreadExecutionState(ExecState.Continuous); } catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        _wake.Set();
    }
}
