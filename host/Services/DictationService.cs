using System.Diagnostics;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using NAudio.Wave;
using RaycastPersonal.Windows;
using Whisper.net;
using Application = System.Windows.Application;
using DataFormats = System.Windows.DataFormats;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataObject = System.Windows.DataObject;

namespace RaycastPersonal.Services;

/// <summary>
/// Local, offline dictation (a Wispr Flow-style "talk instead of type"): a global hotkey records the mic
/// (NAudio, 16 kHz mono), a no-activate pill shows a live waveform and partial transcript, and on stop the text
/// is pasted into the text box that had focus when dictation started. Speech recognition is whisper.cpp via
/// Whisper.net, using ggml models downloaded on demand into %LOCALAPPDATA%\nstart77\models.
///
/// Live transcription re-runs Whisper about every 1.2 s over the not-yet-committed tail of the audio (never
/// overlapping). Once the tail is long, finished segments are committed and only the remainder is
/// re-transcribed, so long dictations stay fast. The final pass only covers the uncommitted tail.
/// All public members must be called on the UI thread (or they marshal themselves there).
/// </summary>
public sealed class DictationService : IDisposable
{
    public static DictationService? Current { get; set; }

    public const string EnabledKey = "dictationEnabled";
    public const string HotkeyKey = "dictationHotkey";
    public const string ModeKey = "dictationMode";          // toggle | push
    public const string LanguageKey = "dictationLanguage";  // auto | en | he
    public const string ModelKey = "dictationModel";        // tiny | base | small | large-v3-turbo
    public const string MicKey = "dictationMic";            // device product name, "" = system default
    public const string SoundsKey = "dictationSounds";
    public const string LiveTypingKey = "dictationLiveTyping";
    public const string DefaultHotkey = "Alt+H";
    public const string DefaultModel = "base";

    public const string HotkeyAction = "dictation:toggle";
    public const string CancelAction = "dictation:cancel";

    public sealed record ModelDef(string Id, string Label, string FileName, long ApproxBytes, string Note);

    public static readonly ModelDef[] Models =
    {
        new("tiny", "Tiny", "ggml-tiny.bin", 77_691_713, "Fastest, least accurate"),
        new("base", "Base", "ggml-base.bin", 147_951_465, "Fast and good (recommended)"),
        new("small", "Small", "ggml-small.bin", 487_601_967, "More accurate, slower live preview"),
        new("large-v3-turbo", "Large v3 Turbo", "ggml-large-v3-turbo.bin", 1_624_555_275, "Most accurate, needs a fast CPU"),
    };

    private const int SampleRate = 16000;
    private const int FrameSamples = 480;              // 30 ms VAD frames
    private const int LiveIntervalMs = 1200;
    private const double CommitAfterSeconds = 9;       // start committing once the tail is this long
    private const double ForceCommitSeconds = 22;      // whisper works on 30 s windows; never let the tail reach that
    private static readonly TimeSpan IdleUnload = TimeSpan.FromMinutes(4);

    private enum DictationState { Idle, Recording, Transcribing }

    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private readonly WindowManagerService _windowManager;
    private readonly HotkeyService _hotkeys;
    private readonly Action<string, object?> _broadcast;
    private readonly Action<string> _openSettings;

    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    // Session state (UI thread)
    private DictationState _state = DictationState.Idle;
    private int _session;
    private nint _target;
    private WaveInEvent? _wave;
    private DictationPopupWindow? _popup;
    private DispatcherTimer? _pttTimer;
    private readonly Stopwatch _elapsed = new();
    private CancellationTokenSource? _liveCts;
    private CancellationTokenSource? _finalCts;
    private Task? _liveTask;
    private bool _liveTyping;
    private string _modelPath = "";
    private string _language = "auto";

    // Audio (guarded by _audioLock)
    private readonly object _audioLock = new();
    private readonly List<float> _samples = new(SampleRate * 60);
    private volatile float _level;

    // Sliding transcription (guarded by _textLock)
    private readonly object _textLock = new();
    private int _committedSamples;
    private readonly List<string> _committedPieces = new();
    private int _typedPieces;
    private string _partial = "";

    // Engine (guarded by _engineLock)
    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private WhisperFactory? _factory;
    private string? _factoryPath;
    private WhisperProcessor? _processor;
    private string? _processorKey;
    private DateTime _lastEngineUse = DateTime.UtcNow;
    private readonly System.Threading.Timer _idleTimer;

    // Model downloads
    private readonly object _dlLock = new();
    private readonly Dictionary<string, (CancellationTokenSource Cts, long Received, long Total)> _downloads = new();

    public DictationService(
        DatabaseService db,
        ClipboardMonitorService clipboard,
        WindowManagerService windowManager,
        HotkeyService hotkeys,
        Action<string, object?> broadcast,
        Action<string> openSettings)
    {
        _db = db;
        _clipboard = clipboard;
        _windowManager = windowManager;
        _hotkeys = hotkeys;
        _broadcast = broadcast;
        _openSettings = openSettings;
        _idleTimer = new System.Threading.Timer(_ => UnloadIfIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public string ModelsDirectory => Path.Combine(_db.DataDirectory, "models");

    public bool IsEnabled => (_db.GetSetting(EnabledKey) ?? "true") != "false";
    public bool IsActive => _state != DictationState.Idle;

    private string Setting(string key, string fallback)
    {
        var v = _db.GetSetting(key);
        return string.IsNullOrWhiteSpace(v) ? fallback : v.Trim();
    }

    // =============================================================================================
    // Entry points
    // =============================================================================================

    /// <summary>Global hotkey pressed (toggle mode: start/stop; push-to-talk: start, release stops).</summary>
    public void OnHotkey()
    {
        // Alt+H etc.: the app under the caret saw a lone Alt press (H was eaten by RegisterHotKey).
        // Tap the unassigned mask key so releasing Alt doesn't open its menu bar.
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0)
            Win32Native.SendMaskKey();

        switch (_state)
        {
            case DictationState.Idle:
                Start(0, fromHotkey: true);
                break;
            case DictationState.Recording:
                // In push-to-talk the release stops recording; a second press (hands-free latch) stops too.
                _ = StopAsync(insert: true);
                break;
        }
    }

    /// <summary>Toggle from the tray / root search / Settings test. <paramref name="target"/> 0 = foreground window.</summary>
    public void Toggle(nint target = 0)
    {
        if (_state == DictationState.Idle) Start(target, fromHotkey: false);
        else if (_state == DictationState.Recording) _ = StopAsync(insert: true);
    }

    /// <summary>"Start Dictation" from the launcher: target the window that was active before the launcher opened.</summary>
    public async Task StartFromLauncherAsync()
    {
        var target = _windowManager.LastTargetWindow;
        await Task.Delay(140);
        if (target != 0 && Win32Native.IsWindow(target) && Win32Native.GetForegroundWindow() != target)
        {
            Win32Native.ForceForeground(target);
            await Task.Delay(60);
        }
        Start(target, fromHotkey: false);
    }

    public void Cancel()
    {
        if (_state == DictationState.Idle) return;
        var wasRecording = _state == DictationState.Recording;
        _session++;
        StopCapture();
        _liveCts?.Cancel();
        _finalCts?.Cancel();
        _popup?.HideAnimated();
        if (wasRecording) PlaySound(SoundKind.Cancel);
        SetState(DictationState.Idle);
    }

    // =============================================================================================
    // Start / stop
    // =============================================================================================

    private void Start(nint target, bool fromHotkey)
    {
        if (_state != DictationState.Idle) return;

        if (!IsEnabled)
        {
            Notify("Dictation is off",
                "Turn on Dictation in Settings to talk instead of type.", () => _openSettings("dictation"));
            return;
        }

        var model = ResolveModel(Setting(ModelKey, DefaultModel));
        var path = ModelPath(model);
        if (!File.Exists(path))
        {
            PromptModelDownload(model);
            return;
        }

        int deviceCount;
        try { deviceCount = WaveInEvent.DeviceCount; } catch { deviceCount = 0; }
        if (deviceCount <= 0)
        {
            Notify("No microphone found",
                "Connect a microphone (or enable one in Windows Sound settings), then press the dictation hotkey again.");
            return;
        }

        _target = target != 0 ? target : Win32Native.GetForegroundWindow();
        _modelPath = path;
        _language = Setting(LanguageKey, "auto").ToLowerInvariant() switch
        {
            "en" or "english" => "en",
            "he" or "hebrew" or "iw" => "he",
            _ => "auto"
        };
        _liveTyping = Setting(LiveTypingKey, "false") == "true";

        lock (_audioLock) _samples.Clear();
        lock (_textLock)
        {
            _committedSamples = 0;
            _committedPieces.Clear();
            _typedPieces = 0;
            _partial = "";
        }
        _level = 0;

        // Open the microphone first: it's the most likely thing to fail.
        try
        {
            var wave = new WaveInEvent
            {
                DeviceNumber = ResolveMicDevice(Setting(MicKey, "")),
                WaveFormat = new WaveFormat(SampleRate, 16, 1),
                BufferMilliseconds = 40,
                NumberOfBuffers = 4,
            };
            wave.DataAvailable += OnAudio;
            var session = _session + 1;
            wave.RecordingStopped += (_, e) =>
            {
                if (e.Exception == null) return;
                Ui(() =>
                {
                    if (_session != session || _state != DictationState.Recording) return;
                    Notify("Microphone stopped", e.Exception.Message);
                    _ = StopAsync(insert: true);
                });
            };
            wave.StartRecording();
            _wave = wave;
        }
        catch (Exception ex)
        {
            StopCapture();
            Notify("Couldn't open the microphone",
                $"{ex.Message} Check the microphone in Settings → Dictation and Windows privacy settings (Microphone access).",
                () => _openSettings("dictation"));
            return;
        }

        var sessionId = ++_session;
        _elapsed.Restart();
        SetState(DictationState.Recording);
        PlaySound(SoundKind.Start);

        _popup ??= CreatePopup();
        _popup.ShowRecording(_target, () => _level, () => _elapsed.Elapsed);

        if (!_hotkeys.RegisterTransient(CancelAction, 0, Win32Native.VK_ESCAPE))
            Debug.WriteLine("Dictation: Esc is held by another app; use the ✕ button to cancel.");

        if (fromHotkey && Setting(ModeKey, "toggle") == "push")
            StartPushToTalkWatch(sessionId);

        // Preload the model now so the first partial is ready quickly.
        _liveCts = new CancellationTokenSource();
        var ct = _liveCts.Token;
        _liveTask = Task.Run(() => LiveLoopAsync(sessionId, ct));
    }

    private DictationPopupWindow CreatePopup()
    {
        var p = new DictationPopupWindow();
        p.DoneRequested += () => { if (_state == DictationState.Recording) _ = StopAsync(insert: true); };
        p.CancelRequested += Cancel;
        return p;
    }

    private void StartPushToTalkWatch(int sessionId)
    {
        if (!HotkeyService.TryParseHotkey(Setting(HotkeyKey, DefaultHotkey), out _, out var vk) || vk == 0) return;
        var started = Stopwatch.StartNew();
        _pttTimer?.Stop();
        _pttTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        _pttTimer.Tick += (_, _) =>
        {
            if (_session != sessionId || _state != DictationState.Recording) { _pttTimer?.Stop(); return; }
            var held = (Win32Native.GetAsyncKeyState((int)vk) & 0x8000) != 0;
            if (held) return;
            _pttTimer?.Stop();
            // A quick tap (< 0.4 s) latches hands-free: keep recording until the hotkey is pressed again.
            if (started.ElapsedMilliseconds < 400) return;
            _ = StopAsync(insert: true);
        };
        _pttTimer.Start();
    }

    private async Task StopAsync(bool insert)
    {
        if (_state != DictationState.Recording) return;
        var sessionId = _session;
        SetState(DictationState.Transcribing);
        _pttTimer?.Stop();
        _hotkeys.UnregisterTransient(CancelAction);
        StopCapture();
        _elapsed.Stop();
        PlaySound(SoundKind.Stop);
        _popup?.SetTranscribing();

        // Esc still cancels while the final pass runs.
        _hotkeys.RegisterTransient(CancelAction, 0, Win32Native.VK_ESCAPE);

        _liveCts?.Cancel();
        try { if (_liveTask != null) await _liveTask; } catch { }

        _finalCts = new CancellationTokenSource();
        string toInsert;
        try
        {
            toInsert = await Task.Run(() => FinalPassAsync(_finalCts.Token));
        }
        catch (OperationCanceledException)
        {
            return; // cancelled via Esc / ✕ (Cancel() already reset the state)
        }
        catch (Exception ex)
        {
            _hotkeys.UnregisterTransient(CancelAction);
            if (_session == sessionId)
            {
                _popup?.HideAnimated();
                SetState(DictationState.Idle);
                Notify("Dictation failed", ex.Message);
            }
            return;
        }
        finally
        {
            if (_session == sessionId) _hotkeys.UnregisterTransient(CancelAction);
        }

        if (_session != sessionId) return; // cancelled meanwhile

        if (!insert || string.IsNullOrWhiteSpace(toInsert))
        {
            var typedSomething = false;
            lock (_textLock) typedSomething = _typedPieces > 0;
            if (string.IsNullOrWhiteSpace(toInsert) && !typedSomething)
                _popup?.FlashMessageAndHide("No speech detected");
            else
                _popup?.HideAnimated();
            SetState(DictationState.Idle);
            return;
        }

        _popup?.HideAnimated();
        try
        {
            await WaitForKeysReleasedAsync(1500);
            await InsertTextAsync(toInsert);
            _broadcast("dictation:result", new { text = toInsert });
        }
        catch (Exception ex)
        {
            Notify("Couldn't insert the dictated text", ex.Message);
        }
        finally
        {
            SetState(DictationState.Idle);
        }
    }

    private void StopCapture()
    {
        var w = _wave;
        _wave = null;
        if (w == null) return;
        try { w.DataAvailable -= OnAudio; } catch { }
        try { w.StopRecording(); } catch { }
        try { w.Dispose(); } catch { }
        _level = 0;
    }

    private void SetState(DictationState s)
    {
        _state = s;
        if (s == DictationState.Idle)
        {
            _hotkeys.UnregisterTransient(CancelAction);
            _pttTimer?.Stop();
        }
        _broadcast("dictation:state", new { state = s.ToString().ToLowerInvariant() });
    }

    private void OnAudio(object? sender, WaveInEventArgs e)
    {
        var n = e.BytesRecorded / 2;
        if (n <= 0) return;
        var buf = new float[n];
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            var s = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            buf[i] = s;
            sum += s * s;
        }
        _level = (float)Math.Sqrt(sum / n);
        lock (_audioLock) _samples.AddRange(buf);
    }

    // =============================================================================================
    // Transcription
    // =============================================================================================

    private sealed record Seg(string Text, double Start, double End);

    private async Task LiveLoopAsync(int sessionId, CancellationToken ct)
    {
        // Load (or reuse) the model immediately, in parallel with the user starting to talk.
        try
        {
            await _engineLock.WaitAsync(ct);
            try { EnsureFactory(_modelPath); }
            finally { _engineLock.Release(); }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Ui(() =>
            {
                if (_session != sessionId) return;
                Cancel();
                Notify("Couldn't load the speech model",
                    $"{ex.Message} Try re-downloading it in Settings → Dictation, or pick a smaller model.",
                    () => _openSettings("dictation"));
            });
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(LiveIntervalMs, ct); }
            catch (OperationCanceledException) { return; }

            int tailStart;
            float[] tail;
            lock (_textLock) tailStart = _committedSamples;
            lock (_audioLock)
            {
                var count = _samples.Count - tailStart;
                if (count < SampleRate * 0.6) continue;
                tail = new float[count];
                _samples.CopyTo(tailStart, tail, 0, count);
            }

            var tailSec = tail.Length / (double)SampleRate;
            if (!HasVoice(tail, out _))
            {
                // Long silent stretch: skip past it so the tail stays short.
                if (tailSec > 6)
                    lock (_textLock) _committedSamples = tailStart + tail.Length - SampleRate;
                continue;
            }

            List<Seg> segs;
            try
            {
                segs = await TranscribeAsync(tail, CommittedPrompt(), ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Debug.WriteLine($"Dictation live pass failed: {ex.Message}");
                continue;
            }
            if (ct.IsCancellationRequested) return;

            segs = FilterSilentSegments(segs, tail);

            // Sliding commit: freeze finished segments so only the tail is re-transcribed next time.
            string? newlyCommitted = null;
            if (segs.Count > 0 && tailSec >= CommitAfterSeconds)
            {
                var keep = segs.Count - 1;
                var commit = segs.Take(keep).Where(s => s.End <= tailSec - 1.0).ToList();
                if (commit.Count == 0 && tailSec >= ForceCommitSeconds)
                    commit = segs.Count > 1 ? segs.Take(segs.Count - 1).ToList() : segs.ToList();
                if (commit.Count > 0)
                {
                    var endSec = commit[^1].End;
                    var text = CleanText(string.Concat(commit.Select(s => s.Text)));
                    lock (_textLock)
                    {
                        if (text.Length > 0) { _committedPieces.Add(text); newlyCommitted = text; }
                        _committedSamples = tailStart + Math.Min(tail.Length, (int)(endSec * SampleRate));
                    }
                    segs = segs.Skip(commit.Count).ToList();
                }
            }

            var partial = CleanText(string.Concat(segs.Select(s => s.Text)));
            string display;
            lock (_textLock)
            {
                _partial = partial;
                display = string.Join(" ", _committedPieces.Append(partial).Where(t => t.Length > 0));
            }

            Ui(() =>
            {
                if (_session != sessionId || _state != DictationState.Recording) return;
                _popup?.SetTranscript(display);
                if (_liveTyping && newlyCommitted != null) TypeCommittedPieces();
            });
        }
    }

    /// <summary>Final pass over the uncommitted tail; returns the text still to insert.</summary>
    private async Task<string> FinalPassAsync(CancellationToken ct)
    {
        int tailStart;
        float[] all;
        lock (_textLock) tailStart = _committedSamples;
        lock (_audioLock) all = _samples.ToArray();

        // Voice-activity gate over the whole recording: silence inserts nothing.
        if (!HasVoice(all, out _))
            return "";

        var tailText = "";
        if (all.Length - tailStart > SampleRate / 4)
        {
            var tail = all.AsSpan(tailStart).ToArray();
            if (HasVoice(tail, out var voicedSec))
            {
                // Pad short clips: whisper is unreliable on < 1 s of audio.
                if (tail.Length < SampleRate)
                {
                    var padded = new float[SampleRate + SampleRate / 2];
                    tail.CopyTo(padded, SampleRate / 4);
                    tail = padded;
                }
                await _engineLock.WaitAsync(ct);
                try { EnsureFactory(_modelPath); }
                finally { _engineLock.Release(); }
                var segs = FilterSilentSegments(await TranscribeAsync(tail, CommittedPrompt(), ct), tail);
                tailText = CleanText(string.Concat(segs.Select(s => s.Text)));
                tailText = DropSilenceHallucination(tailText, voicedSec);
            }
        }

        lock (_textLock)
        {
            var pending = _committedPieces.Skip(_typedPieces).ToList();
            if (tailText.Length > 0) pending.Add(tailText);
            var text = string.Join(" ", pending.Where(t => t.Length > 0)).Trim();
            if (text.Length > 0 && _typedPieces > 0) text = " " + text;
            return text;
        }
    }

    private string CommittedPrompt()
    {
        lock (_textLock)
        {
            if (_committedPieces.Count == 0) return "";
            var p = string.Join(" ", _committedPieces);
            return p.Length > 200 ? p[^200..] : p;
        }
    }

    private async Task<List<Seg>> TranscribeAsync(float[] samples, string prompt, CancellationToken ct)
    {
        await _engineLock.WaitAsync(ct);
        try
        {
            EnsureFactory(_modelPath);
            var key = _language + "\n" + prompt;
            if (_processor == null || _processorKey != key)
            {
                DisposeProcessor();
                var b = _factory!.CreateBuilder()
                    .WithLanguage(_language)
                    .WithThreads(Math.Clamp(Environment.ProcessorCount - 2, 2, 8));
                if (prompt.Length > 0) b = b.WithPrompt(prompt);
                _processor = b.Build();
                _processorKey = key;
            }

            var list = new List<Seg>();
            await foreach (var s in _processor.ProcessAsync(samples, ct))
                list.Add(new Seg(s.Text ?? "", s.Start.TotalSeconds, s.End.TotalSeconds));
            return list;
        }
        finally
        {
            _lastEngineUse = DateTime.UtcNow;
            _engineLock.Release();
        }
    }

    /// <summary>Caller holds _engineLock.</summary>
    private void EnsureFactory(string path)
    {
        if (_factory != null && string.Equals(_factoryPath, path, StringComparison.OrdinalIgnoreCase)) return;
        DisposeProcessor();
        _factory?.Dispose();
        _factory = null;
        _factoryPath = null;
        if (!File.Exists(path)) throw new FileNotFoundException("The speech model file is missing.", path);
        _factory = WhisperFactory.FromPath(path);
        _factoryPath = path;
        _lastEngineUse = DateTime.UtcNow;
    }

    private void DisposeProcessor()
    {
        try { _processor?.Dispose(); } catch { }
        _processor = null;
        _processorKey = null;
    }

    /// <summary>Frees the model's RAM after a few idle minutes; it reloads lazily on next use.</summary>
    private void UnloadIfIdle()
    {
        if (_state != DictationState.Idle || _factory == null) return;
        if (DateTime.UtcNow - _lastEngineUse < IdleUnload) return;
        if (!_engineLock.Wait(0)) return;
        try
        {
            DisposeProcessor();
            _factory?.Dispose();
            _factory = null;
            _factoryPath = null;
        }
        catch { }
        finally { _engineLock.Release(); }
        GC.Collect();
    }

    // =============================================================================================
    // Voice activity + cleanup
    // =============================================================================================

    /// <summary>Simple energy VAD with an adaptive noise floor. True when there's at least ~0.25 s of voice.</summary>
    private static bool HasVoice(float[] s, out double voicedSeconds)
    {
        voicedSeconds = 0;
        var frames = s.Length / FrameSamples;
        if (frames == 0) return false;
        var rms = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            var o = f * FrameSamples;
            for (int i = 0; i < FrameSamples; i++) { var v = s[o + i]; sum += v * v; }
            rms[f] = Math.Sqrt(sum / FrameSamples);
        }
        var sorted = (double[])rms.Clone();
        Array.Sort(sorted);
        var floor = sorted[(int)(frames * 0.15)];
        var threshold = Math.Clamp(floor * 2.5, 0.006, 0.03);
        var voiced = rms.Count(r => r > threshold);
        voicedSeconds = voiced * FrameSamples / (double)SampleRate;
        return voicedSeconds >= 0.25;
    }

    /// <summary>Drops segments whose audio is (nearly) silent: classic whisper hallucinations.</summary>
    private static List<Seg> FilterSilentSegments(List<Seg> segs, float[] audio)
    {
        if (segs.Count == 0) return segs;
        var result = new List<Seg>(segs.Count);
        foreach (var seg in segs)
        {
            var a = Math.Clamp((int)(seg.Start * SampleRate), 0, audio.Length);
            var b = Math.Clamp((int)(seg.End * SampleRate), a, audio.Length);
            if (b - a < FrameSamples * 2) { result.Add(seg); continue; } // too short to judge
            var slice = audio.AsSpan(a, b - a).ToArray();
            HasVoice(slice, out var v);
            // Absolute check too: a segment over pure silence has no frame above ~-46 dBFS.
            var peak = 0f;
            foreach (var x in slice) { var ax = Math.Abs(x); if (ax > peak) peak = ax; }
            if (v < 0.1 && peak < 0.02) continue;
            result.Add(seg);
        }
        return result;
    }

    private static readonly Regex BracketTags = new(@"\[[^\]]{0,60}\]|\*[^*]{0,60}\*|[♪♫]+|<\|[^|]*\|>", RegexOptions.Compiled);
    private static readonly Regex ShortParenTags = new(@"\(\s*[^()\d]{1,40}?\s*\)", RegexOptions.Compiled);
    private static readonly Regex CreditLines = new(
        @"(subtitles|captions|transcription|transcribed|translated)\s+by[^.\n]*\.?|amara\.org[^.\n]*\.?|כתוביות\s*(על ידי|:)?[^.\n]*\.?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex SpaceBeforePunct = new(@"\s+([,.!?;:])", RegexOptions.Compiled);

    private static readonly HashSet<string> SilencePhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "thank you", "thanks", "thank you very much", "thank you so much", "thanks for watching",
        "thank you for watching", "thank you so much for watching", "please subscribe", "you", "bye",
        "תודה", "תודה רבה", "תודה שצפיתם", "תודה רבה שצפיתם", "תודה על הצפייה",
    };

    internal static string CleanText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = BracketTags.Replace(text, " ");
        t = ShortParenTags.Replace(t, m => m.Value.Trim('(', ')', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3 ? " " : m.Value);
        t = CreditLines.Replace(t, " ");
        t = Spaces.Replace(t, " ");
        t = SpaceBeforePunct.Replace(t, "$1");
        t = t.Trim();
        // Lone punctuation / dashes left over from removed tags.
        if (t.Trim('.', ',', '-', '!', '?', ' ', '…').Length == 0) return "";
        return t;
    }

    /// <summary>"Thank you." and friends on near-silence are whisper artifacts, not speech.</summary>
    private static string DropSilenceHallucination(string text, double voicedSeconds)
    {
        if (text.Length == 0) return text;
        var norm = text.Trim().TrimEnd('.', '!', '?', ',', '…').Trim();
        if (voicedSeconds < 0.7 && SilencePhrases.Contains(norm)) return "";
        return text;
    }

    // =============================================================================================
    // Inserting text
    // =============================================================================================

    private async Task InsertTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var target = _target;
        if (target != 0 && Win32Native.IsWindow(target) && Win32Native.GetForegroundWindow() != target)
        {
            Win32Native.ForceForeground(target);
            await Task.Delay(70);
        }

        var backup = SnapshotClipboard();

        var data = new WpfDataObject();
        data.SetText(text, System.Windows.TextDataFormat.UnicodeText);
        // Keep dictated text out of nstart77's clipboard history and Windows clipboard history / cloud sync.
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0 }));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        if (!TrySetClipboard(data))
            throw new InvalidOperationException("The clipboard is busy (another app is holding it).");

        await Task.Delay(40);
        Win32Native.SendKeyStroke(Win32Native.VK_V, ctrl: true);
        await Task.Delay(400);

        // Restore what the user had on the clipboard (without re-recording it in history).
        if (backup != null)
        {
            _clipboard.SuppressNextUpdate();
            if (!TrySetClipboard(backup)) _clipboard.ClearSuppression();
        }
        else
        {
            try { WpfClipboard.Clear(); } catch { }
        }
    }

    private static bool TrySetClipboard(System.Windows.IDataObject data)
    {
        for (var i = 0; i < 5; i++)
        {
            try { WpfClipboard.SetDataObject(data, true); return true; }
            catch { Thread.Sleep(40); }
        }
        return false;
    }

    private static readonly string[] SnapshotFormats =
    {
        DataFormats.UnicodeText, DataFormats.Text, DataFormats.Rtf, DataFormats.Html, DataFormats.FileDrop,
        DataFormats.Bitmap, "PNG",
        "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard",
    };

    private static WpfDataObject? SnapshotClipboard()
    {
        try
        {
            var src = WpfClipboard.GetDataObject();
            if (src == null) return null;
            var copy = new WpfDataObject();
            var any = false;
            foreach (var fmt in SnapshotFormats)
            {
                try
                {
                    if (!src.GetDataPresent(fmt, false)) continue;
                    var d = src.GetData(fmt, false);
                    if (d == null) continue;
                    copy.SetData(fmt, d);
                    any = true;
                }
                catch { }
            }
            return any ? copy : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Live typing: types newly committed segments straight into the focused box.</summary>
    private void TypeCommittedPieces()
    {
        if (_target != 0 && Win32Native.GetForegroundWindow() != _target) return; // focus moved: paste at the end instead
        // Don't type while the hotkey's modifiers are physically held (they'd combine with the characters).
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0 ||
            (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0 ||
            (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0)
            return;
        string chunk;
        lock (_textLock)
        {
            if (_typedPieces >= _committedPieces.Count) return;
            chunk = string.Join(" ", _committedPieces.Skip(_typedPieces));
            if (_typedPieces > 0) chunk = " " + chunk;
            _typedPieces = _committedPieces.Count;
        }
        TypeUnicode(chunk);
    }

    private static void TypeUnicode(string text)
    {
        var inputs = new List<Win32Native.INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            if (ch == '\r') continue;
            foreach (var up in new[] { false, true })
            {
                inputs.Add(new Win32Native.INPUT
                {
                    type = Win32Native.INPUT_KEYBOARD,
                    u = new Win32Native.INPUTUNION
                    {
                        ki = ch == '\n'
                            ? new Win32Native.KEYBDINPUT { wVk = Win32Native.VK_RETURN, dwFlags = up ? Win32Native.KEYEVENTF_KEYUP : 0 }
                            : new Win32Native.KEYBDINPUT { wScan = ch, dwFlags = Win32Native.KEYEVENTF_UNICODE | (up ? Win32Native.KEYEVENTF_KEYUP : 0) }
                    }
                });
            }
        }
        if (inputs.Count > 0)
            Win32Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Win32Native.INPUT>());
    }

    private static async Task WaitForKeysReleasedAsync(int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            bool held = (Win32Native.GetAsyncKeyState(Win32Native.VK_MENU) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_CONTROL) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_SHIFT) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_LWIN) & 0x8000) != 0 ||
                        (Win32Native.GetAsyncKeyState(Win32Native.VK_RWIN) & 0x8000) != 0;
            if (!held) return;
            await Task.Delay(25);
        }
    }

    // =============================================================================================
    // Microphones
    // =============================================================================================

    public List<object> GetMicrophones()
    {
        var list = new List<object>();
        try
        {
            for (int i = 0; i < WaveInEvent.DeviceCount; i++)
            {
                var caps = WaveInEvent.GetCapabilities(i);
                list.Add(new { index = i, name = caps.ProductName, channels = caps.Channels });
            }
        }
        catch { }
        return list;
    }

    private static int ResolveMicDevice(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1; // WAVE_MAPPER = Windows default input
        try
        {
            for (int i = 0; i < WaveInEvent.DeviceCount; i++)
                if (string.Equals(WaveInEvent.GetCapabilities(i).ProductName, name, StringComparison.OrdinalIgnoreCase))
                    return i;
        }
        catch { }
        return -1;
    }

    // =============================================================================================
    // Models
    // =============================================================================================

    public static ModelDef ResolveModel(string? id) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? Models.First(m => m.Id == DefaultModel);

    public string ModelPath(ModelDef m) => Path.Combine(ModelsDirectory, m.FileName);

    public object GetStatus()
    {
        var selected = ResolveModel(_db.GetSetting(ModelKey));
        return new
        {
            enabled = IsEnabled,
            state = _state.ToString().ToLowerInvariant(),
            selectedModel = selected.Id,
            modelInstalled = File.Exists(ModelPath(selected)),
            modelsDir = ModelsDirectory,
            models = GetModels(),
        };
    }

    public List<object> GetModels()
    {
        var selected = ResolveModel(_db.GetSetting(ModelKey)).Id;
        var list = new List<object>();
        foreach (var m in Models)
        {
            var path = ModelPath(m);
            long size = m.ApproxBytes;
            var installed = false;
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists) { installed = true; size = fi.Length; }
            }
            catch { }
            bool downloading;
            long received = 0, total = 0;
            lock (_dlLock)
            {
                downloading = _downloads.TryGetValue(m.Id, out var d);
                if (downloading) { received = d.Received; total = d.Total; }
            }
            list.Add(new
            {
                id = m.Id,
                label = m.Label,
                note = m.Note,
                sizeBytes = size,
                installed,
                selected = m.Id == selected,
                downloading,
                received,
                total = total > 0 ? total : m.ApproxBytes,
            });
        }
        return list;
    }

    private void PromptModelDownload(ModelDef model)
    {
        bool downloading;
        lock (_dlLock) downloading = _downloads.ContainsKey(model.Id);
        if (downloading)
        {
            Notify("Speech model downloading",
                $"The {model.Label} model is still downloading. Dictation will be ready when it finishes.",
                () => _openSettings("dictation"));
            return;
        }
        Notify("Dictation needs a speech model",
            $"Click to download the {model.Label} model ({FormatSize(model.ApproxBytes)}). It runs fully offline on this PC.",
            () =>
            {
                _ = DownloadModelAsync(model.Id);
                _openSettings("dictation");
            },
            fallback: () => _openSettings("dictation"));
    }

    public async Task<(bool Ok, string Message)> DownloadModelAsync(string id)
    {
        var m = ResolveModel(id);
        if (!string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return (false, $"Unknown model \"{id}\"");
        var path = ModelPath(m);
        if (File.Exists(path)) return (true, $"{m.Label} is already downloaded");

        var cts = new CancellationTokenSource();
        lock (_dlLock)
        {
            if (_downloads.ContainsKey(m.Id)) return (true, $"{m.Label} is already downloading");
            _downloads[m.Id] = (cts, 0, 0);
        }

        var part = path + ".part";
        var url = $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{m.FileName}";
        try
        {
            Directory.CreateDirectory(ModelsDirectory);
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? m.ApproxBytes;
            await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buf = new byte[1 << 17];
                long received = 0;
                var lastReport = Stopwatch.StartNew();
                int n;
                while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), cts.Token);
                    received += n;
                    if (lastReport.ElapsedMilliseconds >= 250)
                    {
                        lastReport.Restart();
                        lock (_dlLock) _downloads[m.Id] = (cts, received, total);
                        _broadcast("dictation:modelProgress", new { id = m.Id, received, total, done = false });
                    }
                }
                if (total > 0 && received < total * 0.98)
                    throw new IOException("The download ended early. Please try again.");
            }
            File.Move(part, path, overwrite: true);
            lock (_dlLock) _downloads.Remove(m.Id);
            _broadcast("dictation:modelProgress", new { id = m.Id, done = true, ok = true });
            var hotkey = Setting(HotkeyKey, DefaultHotkey);
            Notify("Dictation is ready",
                $"The {m.Label} speech model is installed. Click into any text box and press {hotkey} to talk.");
            return (true, $"{m.Label} model downloaded");
        }
        catch (Exception ex)
        {
            lock (_dlLock) _downloads.Remove(m.Id);
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            var cancelled = ex is OperationCanceledException;
            var msg = cancelled ? "Download cancelled" : $"Couldn't download the {m.Label} model: {ex.Message}";
            _broadcast("dictation:modelProgress", new { id = m.Id, done = true, ok = false, error = msg });
            if (!cancelled) Notify("Speech model download failed", msg, () => _openSettings("dictation"));
            return (false, msg);
        }
    }

    public bool CancelDownload(string id)
    {
        lock (_dlLock)
        {
            if (!_downloads.TryGetValue(id, out var d)) return false;
            d.Cts.Cancel();
            return true;
        }
    }

    public async Task<(bool Ok, string Message)> DeleteModelAsync(string id)
    {
        var m = ResolveModel(id);
        var path = ModelPath(m);
        if (!File.Exists(path)) return (true, "Not downloaded");
        if (_state != DictationState.Idle && string.Equals(_modelPath, path, StringComparison.OrdinalIgnoreCase))
            return (false, "This model is in use right now");
        await _engineLock.WaitAsync();
        try
        {
            if (string.Equals(_factoryPath, path, StringComparison.OrdinalIgnoreCase))
            {
                DisposeProcessor();
                _factory?.Dispose();
                _factory = null;
                _factoryPath = null;
            }
            File.Delete(path);
            return (true, $"Deleted the {m.Label} model");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public static string FormatSize(long bytes) =>
        bytes >= 1_000_000_000 ? $"{bytes / 1_000_000_000.0:0.0} GB" : $"{Math.Max(1, bytes / 1_000_000)} MB";

    // =============================================================================================
    // Sounds (synthesized, no asset files)
    // =============================================================================================

    private enum SoundKind { Start, Stop, Cancel }
    private static byte[]? _startWav, _stopWav, _cancelWav;

    private void PlaySound(SoundKind kind)
    {
        if (Setting(SoundsKey, "true") == "false") return;
        try
        {
            var wav = kind switch
            {
                SoundKind.Start => _startWav ??= BuildChime(new[] { 587.33, 880.0 }),
                SoundKind.Stop => _stopWav ??= BuildChime(new[] { 880.0, 587.33 }),
                _ => _cancelWav ??= BuildChime(new[] { 392.0 }),
            };
            new SoundPlayer(new MemoryStream(wav)).Play();
        }
        catch { }
    }

    /// <summary>Soft sine blips (~75 ms each) with a quick attack and exponential decay.</summary>
    private static byte[] BuildChime(double[] freqs)
    {
        const int rate = 44100;
        var noteLen = (int)(rate * 0.075);
        var samples = new short[noteLen * freqs.Length + rate / 50];
        for (var n = 0; n < freqs.Length; n++)
        {
            for (var i = 0; i < noteLen; i++)
            {
                var t = i / (double)rate;
                var attack = Math.Min(1, i / (rate * 0.006));
                var env = attack * Math.Exp(-t / 0.035);
                var v = 0.16 * env * (Math.Sin(2 * Math.PI * freqs[n] * t) + 0.25 * Math.Sin(4 * Math.PI * freqs[n] * t));
                samples[n * noteLen + i] = (short)Math.Clamp(v * short.MaxValue, short.MinValue, short.MaxValue);
            }
        }
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        var dataLen = samples.Length * 2;
        bw.Write("RIFF"u8.ToArray()); bw.Write(36 + dataLen); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
        bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8.ToArray()); bw.Write(dataLen);
        foreach (var s in samples) bw.Write(s);
        bw.Flush();
        return ms.ToArray();
    }

    // =============================================================================================

    /// <summary>
    /// Errors and prompts go to Nova. When Nova is turned off, <paramref name="fallback"/> runs instead
    /// (by default: the Settings page when the note had an action), so the user isn't left without feedback.
    /// </summary>
    private void Notify(string title, string body, Action? onOpen = null, Action? fallback = null)
    {
        if (TipsAssistantService.Current?.Notify(title, body, onOpen) == true) return;
        Debug.WriteLine($"Dictation: {title}: {body}");
        (fallback ?? (onOpen != null ? () => _openSettings("dictation") : null))?.Invoke();
    }

    private static void Ui(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        if (d.CheckAccess()) a();
        else d.BeginInvoke(a);
    }

    public void Dispose()
    {
        try { Cancel(); } catch { }
        _idleTimer.Dispose();
        lock (_dlLock)
            foreach (var d in _downloads.Values) d.Cts.Cancel();
        try
        {
            DisposeProcessor();
            _factory?.Dispose();
            _factory = null;
        }
        catch { }
        try { _popup?.Close(); } catch { }
    }
}
