using System.Diagnostics;
using Timer = System.Threading.Timer;

namespace RaycastPersonal.Services.Activity;

/// <summary>
/// Runs the <see cref="IActivitySource"/>s Nova knows about, and passes what they report to Nova.
/// <list type="bullet">
/// <item>A source runs only while Nova is on, <c>novaActivity</c> is on, its own <c>novaActivity.&lt;id&gt;</c>
/// toggle is on and <see cref="IActivitySource.IsAvailable"/> says the app is there (re-checked every 10 s
/// and right after a related setting changes).</item>
/// <item>Dedupes (same source + key + kind within <see cref="DedupeWindow"/>) and rate-limits
/// (<see cref="MaxPerMinute"/>) so a flapping app can't make Nova bounce non-stop.</item>
/// <item>Drops NeedsInput events when <c>novaActivityNeedsInput</c> is off.</item>
/// </list>
/// </summary>
public sealed class ActivityHub : IDisposable
{
    public const string EnabledKey = "novaActivity";                // default on
    public const string NeedsInputKey = "novaActivityNeedsInput";   // default on
    public const string SoundKey = "novaActivitySound";             // default on

    /// <summary>The per-source toggle: <c>novaActivity.&lt;id&gt;</c> (default on).</summary>
    public static string SourceKey(string id) => EnabledKey + "." + id;

    public static readonly TimeSpan DedupeWindow = TimeSpan.FromSeconds(20);
    public const int MaxPerMinute = 8;

    public static ActivityHub? Current { get; private set; }

    private readonly DatabaseService _db;
    private readonly Func<bool> _novaEnabled;
    private readonly Action<ActivityEvent> _deliver;
    private readonly List<IActivitySource> _sources = new();
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTime> _recent = new();
    private readonly Queue<DateTime> _window = new();
    private Timer? _timer;
    private bool _disposed;

    public ActivityHub(DatabaseService db, Func<bool> novaEnabled, Action<ActivityEvent> deliver)
    {
        _db = db;
        _novaEnabled = novaEnabled;
        _deliver = deliver;
    }

    /// <summary>The hub with every built-in source. Add new sources here.</summary>
    public static ActivityHub CreateDefault(DatabaseService db, Func<bool> novaEnabled, Action<ActivityEvent> deliver)
    {
        var hub = new ActivityHub(db, novaEnabled, deliver);
        hub.Register(new HerdrActivitySource(db));
        Current = hub;
        return hub;
    }

    public IReadOnlyList<IActivitySource> Sources
    {
        get { lock (_lock) return _sources.ToList(); }
    }

    public void Register(IActivitySource source)
    {
        lock (_lock)
        {
            if (_sources.Any(s => s.Id == source.Id)) throw new InvalidOperationException($"Activity source '{source.Id}' is already registered");
            _sources.Add(source);
        }
        source.ActivityCompleted += OnActivity;
    }

    public void Start()
    {
        _timer ??= new Timer(_ => Reconcile(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10));
        try
        {
            // Child processes (herdr-core events, ...) must never outlive the app.
            var app = System.Windows.Application.Current;
            if (app != null) app.Exit += (_, _) => Dispose();
        }
        catch { }
    }

    private bool Setting(string key) => (Safe(() => _db.GetSetting(key)) ?? "true") != "false";

    public bool IsEnabled => Setting(EnabledKey);
    public bool IsSourceEnabled(string id) => Setting(SourceKey(id));
    public bool NeedsInputEnabled => Setting(NeedsInputKey);
    public bool SoundEnabled => Setting(SoundKey);

    /// <summary>Starts / stops sources to match the settings and what's installed. Safe from any thread.</summary>
    public void Reconcile()
    {
        if (_disposed) return;
        bool master = Safe(_novaEnabled) && IsEnabled;
        foreach (var s in Sources)
        {
            try
            {
                bool want = master && IsSourceEnabled(s.Id) && s.IsAvailable();
                lock (s)
                {
                    if (want && !s.IsRunning) s.Start();
                    else if (!want && s.IsRunning) s.Stop();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ActivityHub: {s.Id}: {ex.Message}");
            }
        }
    }

    /// <summary>Re-checks soon (after a setting changed), off the calling thread.</summary>
    public void ReconcileSoon() => Task.Run(Reconcile);

    private void OnActivity(ActivityEvent e)
    {
        if (_disposed) return;
        if (e.Kind == ActivityKind.NeedsInput && !NeedsInputEnabled) return;
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            var key = $"{e.Source}|{e.Key ?? e.TaskTitle}|{e.Kind}";
            foreach (var stale in _recent.Where(kv => now - kv.Value > DedupeWindow).Select(kv => kv.Key).ToList())
                _recent.Remove(stale);
            if (_recent.ContainsKey(key)) return;
            while (_window.Count > 0 && now - _window.Peek() > TimeSpan.FromMinutes(1)) _window.Dequeue();
            if (_window.Count >= MaxPerMinute)
            {
                Debug.WriteLine($"ActivityHub: rate limit, dropped {key}");
                return;
            }
            _recent[key] = now;
            _window.Enqueue(now);
        }
        try { _deliver(e); }
        catch (Exception ex) { Debug.WriteLine($"ActivityHub: deliver failed: {ex.Message}"); }
    }

    /// <summary>For Settings: every source with its toggle and live state.</summary>
    public object GetStatus() => new
    {
        enabled = IsEnabled,
        needsInput = NeedsInputEnabled,
        sound = SoundEnabled,
        sources = Sources.Select(s => new
        {
            id = s.Id,
            name = s.DisplayName,
            settingKey = SourceKey(s.Id),
            enabled = IsSourceEnabled(s.Id),
            available = Safe(s.IsAvailable),
            running = s.IsRunning,
            state = Safe(s.Describe) ?? "",
        }).ToList(),
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        foreach (var s in Sources)
        {
            try { s.ActivityCompleted -= OnActivity; s.Dispose(); } catch { }
        }
    }

    private static T? Safe<T>(Func<T> f)
    {
        try { return f(); } catch { return default; }
    }
}
