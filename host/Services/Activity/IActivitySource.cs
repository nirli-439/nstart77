namespace RaycastPersonal.Services.Activity;

/// <summary>What happened in the other app.</summary>
public enum ActivityKind
{
    /// <summary>A task finished (an agent went from working to done/idle).</summary>
    Done,
    /// <summary>The app is waiting for the user (approval, a question, a login).</summary>
    NeedsInput,
    /// <summary>The task ended with an error.</summary>
    Failed,
}

/// <summary>
/// One thing an app Nova recognizes just finished (or needs the user). Sources raise these; the
/// <see cref="ActivityHub"/> dedupes / rate-limits them and Nova celebrates them.
/// </summary>
/// <param name="Source">The integration that saw it, e.g. "Herdr" (shown in the cloud's subtitle).</param>
/// <param name="AppName">The app that did the work, e.g. "Claude Code".</param>
/// <param name="TaskTitle">Best human label for the task (already trimmed; may be empty).</param>
/// <param name="Detail">Optional extra line (e.g. the space name, or what the agent is asking).</param>
/// <param name="Kind">Done, NeedsInput or Failed.</param>
/// <param name="OnOpen">Runs when the user clicks the cloud (e.g. focus that agent). May be null.</param>
public sealed record ActivityEvent(
    string Source,
    string AppName,
    string TaskTitle,
    string? Detail,
    ActivityKind Kind,
    Action? OnOpen = null)
{
    /// <summary>Stable identity of the thing that changed (e.g. the terminal address). Used for dedupe.</summary>
    public string? Key { get; init; }

    public DateTime At { get; init; } = DateTime.Now;
}

/// <summary>
/// An app Nova can watch. One class per app; register it in <see cref="ActivityHub.CreateDefault"/>.
/// Implementations must be cheap when stopped, raise <see cref="ActivityCompleted"/> from any thread, and
/// clean up every child process / handle in <see cref="Stop"/> and <see cref="IDisposable.Dispose"/>.
/// </summary>
public interface IActivitySource : IDisposable
{
    /// <summary>Short id; the per-source toggle is the setting <c>novaActivity.&lt;Id&gt;</c> (default on).</summary>
    string Id { get; }

    /// <summary>Label for the Settings toggle, e.g. "Herdr agents".</summary>
    string DisplayName { get; }

    /// <summary>True when the app is installed and its own integration is enabled. Checked every few seconds; keep it cheap.</summary>
    bool IsAvailable();

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    bool IsRunning { get; }

    void Start();

    void Stop();

    /// <summary>One-line state for diagnostics (e.g. "streaming herdr-core events", "polling herdr-app ls").</summary>
    string Describe();

    event Action<ActivityEvent>? ActivityCompleted;
}
