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
using Whisper.net.LibraryLoader;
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
/// Live transcription re-runs Whisper over the not-yet-committed tail of the audio (never overlapping; the next
/// pass is scheduled at max(1.2 s, 1.5 × the last pass) so big models on a CPU never pile up). Once the tail is
/// long, finished segments are committed and only the remainder is re-transcribed, so long dictations stay fast.
/// The final pass only covers the uncommitted tail (or reuses the last live pass when nothing was said since).
/// GPU acceleration: Vulkan runtime first, CPU fallback (works with no GPU).
/// All public members must be called on the UI thread (or they marshal themselves there).
/// </summary>
public sealed class DictationService : IDisposable
{
    public static DictationService? Current { get; set; }

    public const string EnabledKey = "dictationEnabled";
    public const string HotkeyKey = "dictationHotkey";
    public const string ModeKey = "dictationMode";          // toggle | push
    public const string LanguageKey = "dictationLanguage";  // auto | Whisper language code (he, en, ar, ...)
    public const string ModelKey = "dictationModel";        // model id (see Models)
    public const string MicKey = "dictationMic";            // device product name, "" = system default
    public const string SoundsKey = "dictationSounds";
    public const string LiveTypingKey = "dictationLiveTyping";
    public const string PromptKey = "dictationPrompt";      // custom words (names, terms) appended to the initial prompt
    public const string HebrewHintKey = "dictationHebrewHintShown";
    public const string AutoStopKey = "dictationAutoStopSilence"; // off | 2 | 3 | 5 (seconds)
    public const string VoiceCommandsKey = "dictationVoiceCommands";
    public const string GpuKey = "dictationGpu";            // Vulkan GPU acceleration (applies on next app start)
    public const string DefaultHotkey = "Alt+H";
    public const string DefaultModel = "ivrit-large-v3-turbo";
    public const string HebrewModel = "ivrit-large-v3-turbo";
    public const string SmallFallbackModel = "base";
    public const string DefaultLanguage = "he";

    public const string HotkeyAction = "dictation:toggle";
    public const string CancelAction = "dictation:cancel";

    private const string GgmlBase = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    public sealed record ModelDef(
        string Id, string Label, string FileName, long ApproxBytes, string Note, string Url,
        bool IsLarge = false, string? Badge = null, string? Credit = null);

    public static readonly ModelDef[] Models =
    {
        new("ivrit-large-v3-turbo", "Hebrew – ivrit.ai (best for Hebrew)", "ggml-ivrit-large-v3-turbo.bin", 1_624_555_275,
            "Whisper large-v3-turbo fine-tuned on thousands of hours of Hebrew. By far the most accurate for Hebrew.",
            "https://huggingface.co/ivrit-ai/whisper-large-v3-turbo-ggml/resolve/main/ggml-model.bin",
            IsLarge: true, Badge: "Recommended for Hebrew", Credit: "ivrit.ai · Apache-2.0"),
        new("large-v3-turbo-q5_0", "Turbo (compact)", "ggml-large-v3-turbo-q5_0.bin", 574_041_195,
            "Quantized large-v3-turbo: near-Large accuracy in all languages at a third of the size.",
            GgmlBase + "ggml-large-v3-turbo-q5_0.bin", IsLarge: true),
        new("large-v3-turbo", "Large v3 Turbo", "ggml-large-v3-turbo.bin", 1_624_555_275,
            "Most accurate multilingual model. Best with a GPU or a fast CPU.", GgmlBase + "ggml-large-v3-turbo.bin", IsLarge: true),
        new("small-q5_1", "Small (compact)", "ggml-small-q5_1.bin", 190_085_487,
            "Quantized Small: more accurate than Base at a similar size.", GgmlBase + "ggml-small-q5_1.bin"),
        new("small", "Small", "ggml-small.bin", 487_601_967, "More accurate, slower live preview", GgmlBase + "ggml-small.bin"),
        new("base", "Base", "ggml-base.bin", 147_951_465, "Fast and good for English", GgmlBase + "ggml-base.bin"),
        new("tiny", "Tiny", "ggml-tiny.bin", 77_691_713, "Fastest, least accurate", GgmlBase + "ggml-tiny.bin"),
    };

    /// <summary>Initial prompts bias Whisper toward the language's punctuation and spelling.</summary>
    private const string HebrewPrompt = "שלום, זהו תמלול בעברית עם פיסוק תקין.";
    private const string EnglishPrompt = "Hello, this is a dictation in English with proper punctuation.";

    private const int SampleRate = 16000;
    private const int FrameSamples = 480;              // 30 ms VAD frames
    private const int MinLiveIntervalMs = 1200;
    private const int StopTailMs = 350;                // keep recording this long after stop so the last word isn't cut
    private static readonly TimeSpan IdleUnload = TimeSpan.FromMinutes(4);
    private static readonly Regex LanguageCode = new("^[a-z]{2,3}$", RegexOptions.Compiled);
    private static bool _runtimeConfigured;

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
    private CancellationTokenSource? _sessionCts;   // cancelled only by Cancel(): aborts in-flight transcription
    private Task? _liveTask;
    private bool _liveTyping;
    private bool _voiceCommands = true;
    private string _modelPath = "";
    private ModelDef _model = Models[0];
    private volatile string _language = DefaultLanguage;
    private string _customWords = "";
    private DispatcherTimer? _autoStopTimer;
    private bool _heardVoice;

    // Joining with the text box: text before the caret when dictation started (null = unknown), what this session
    // typed so far, and the last insert (fallback when the caret context can't be read).
    private string? _contextBefore;
    private string _insertedThisSession = "";
    private nint _lastInsertTarget;
    private string _lastInsertTail = "";
    private DateTime _lastInsertAt;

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
    private int _partialStart;        // the last live pass covered samples [_partialStart, _partialEnd)
    private int _partialEnd;
    private double _lastPassMs;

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

    private void SaveSetting(string key, string value)
    {
        _db.SetSetting(key, value);
        _broadcast("settings:changed", new { key, value, all = _db.GetAllSettings() });
    }

    /// <summary>
    /// The model to use: the stored choice wins. With nothing stored, the Hebrew default, unless only an older
    /// model is installed (users from before the default changed keep working without a 1.6 GB download).
    /// </summary>
    public ModelDef SelectedModel()
    {
        var stored = _db.GetSetting(ModelKey);
        if (!string.IsNullOrWhiteSpace(stored)) return ResolveModel(stored);
        var def = ResolveModel(DefaultModel);
        if (File.Exists(ModelPath(def))) return def;
        return Models.FirstOrDefault(m => File.Exists(ModelPath(m))) ?? def;
    }

    /// <summary>Stored language → Whisper code ("auto" = detect). Accepts legacy values (english / hebrew / iw).</summary>
    public static string ResolveLanguage(string? stored)
    {
        var v = (stored ?? "").Trim().ToLowerInvariant();
        return v switch
        {
            "" => DefaultLanguage,
            "auto" or "detect" => "auto",
            "english" => "en",
            "hebrew" or "iw" => "he",
            _ => LanguageCode.IsMatch(v) ? v : "auto",
        };
    }

    public string CurrentLanguage() => ResolveLanguage(_db.GetSetting(LanguageKey));

    /// <summary>Whisper runtimes: Vulkan (GPU) first, then CPU. Must run before the first factory is created.</summary>
    private void ConfigureRuntime()
    {
        if (_runtimeConfigured) return;
        _runtimeConfigured = true;
        try
        {
            RuntimeOptions.RuntimeLibraryOrder = Setting(GpuKey, "true") == "false"
                ? new List<RuntimeLibrary> { RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx }
                : new List<RuntimeLibrary> { RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Dictation: couldn't set the runtime order: {ex.Message}");
        }
    }

    /// <summary>"vulkan" / "cpu" once a model has been loaded this run; null before.</summary>
    public static string? ActiveBackend()
    {
        try
        {
            return RuntimeOptions.LoadedLibrary switch
            {
                null => null,
                RuntimeLibrary.Vulkan => "vulkan",
                RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => "cuda",
                _ => "cpu",
            };
        }
        catch { return null; }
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
        _sessionCts?.Cancel();
        _autoStopTimer?.Stop();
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

        var model = SelectedModel();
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
        _model = model;
        _language = CurrentLanguage();
        _liveTyping = Setting(LiveTypingKey, "false") == "true";
        _voiceCommands = Setting(VoiceCommandsKey, "true") != "false";
        var words = Setting(PromptKey, "").Replace('\r', ' ').Replace('\n', ' ');
        _customWords = words.Length > 300 ? words[..300] : words;

        lock (_audioLock) _samples.Clear();
        lock (_textLock)
        {
            _committedSamples = 0;
            _committedPieces.Clear();
            _typedPieces = 0;
            _partial = "";
            _partialStart = _partialEnd = 0;
        }
        _lastPassMs = 0;
        _level = 0;
        _heardVoice = false;
        _insertedThisSession = "";
        _contextBefore = null;
        var ctxTarget = _target;
        var ctxSession = _session + 1;
        _ = ReadTextBeforeCaretAsync().ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && _session == ctxSession && _target == ctxTarget) _contextBefore = t.Result;
        }, TaskScheduler.Default);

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
        _popup.SetLanguage(LanguageChipLabel(_language));

        if (!_hotkeys.RegisterTransient(CancelAction, 0, Win32Native.VK_ESCAPE))
            Debug.WriteLine("Dictation: Esc is held by another app; use the ✕ button to cancel.");

        if (fromHotkey && Setting(ModeKey, "toggle") == "push")
            StartPushToTalkWatch(sessionId);
        StartAutoStopWatch(sessionId);

        // Preload the model now so the first partial is ready quickly.
        _liveCts = new CancellationTokenSource();
        _sessionCts = new CancellationTokenSource();
        var ct = _liveCts.Token;
        _liveTask = Task.Run(() => LiveLoopAsync(sessionId, ct));
    }

    private DictationPopupWindow CreatePopup()
    {
        var p = new DictationPopupWindow();
        p.DoneRequested += () => { if (_state == DictationState.Recording) _ = StopAsync(insert: true); };
        p.CancelRequested += Cancel;
        p.LanguageRequested += CycleLanguage;
        return p;
    }

    private static readonly string[] ChipCycle = { "he", "en", "auto" };

    private static string LanguageChipLabel(string lang) => lang == "auto" ? "AUTO" : lang.ToUpperInvariant();

    /// <summary>Language chip in the pill: HE → EN → AUTO. Applies from the next live pass and is saved.</summary>
    private void CycleLanguage()
    {
        if (_state != DictationState.Recording) return;
        var i = Array.IndexOf(ChipCycle, _language);
        var next = ChipCycle[(i + 1) % ChipCycle.Length];
        _language = next;
        SaveSetting(LanguageKey, next);
        _popup?.SetLanguage(LanguageChipLabel(next));
    }

    /// <summary>Optional auto-stop after N seconds of silence (once the user has said something).</summary>
    private void StartAutoStopWatch(int sessionId)
    {
        _autoStopTimer?.Stop();
        var seconds = Setting(AutoStopKey, "off") switch { "2" => 2, "3" => 3, "5" => 5, _ => 0 };
        if (seconds == 0) return;
        _autoStopTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _autoStopTimer.Tick += (_, _) =>
        {
            if (_session != sessionId || _state != DictationState.Recording) { _autoStopTimer?.Stop(); return; }
            float[] recent, window;
            lock (_audioLock)
            {
                var n = _samples.Count;
                var recentLen = Math.Min(n, SampleRate);
                recent = new float[recentLen];
                _samples.CopyTo(n - recentLen, recent, 0, recentLen);
                var windowLen = seconds * SampleRate;
                if (n < windowLen) { window = Array.Empty<float>(); }
                else
                {
                    window = new float[windowLen];
                    _samples.CopyTo(n - windowLen, window, 0, windowLen);
                }
            }
            if (!_heardVoice && HasVoice(recent, out _)) _heardVoice = true;
            if (!_heardVoice || window.Length == 0) return;
            if (HasVoice(window, out _)) return;
            _autoStopTimer?.Stop();
            _ = StopAsync(insert: true);
        };
        _autoStopTimer.Start();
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
        _autoStopTimer?.Stop();
        _hotkeys.UnregisterTransient(CancelAction);
        _elapsed.Stop();
        _popup?.SetTranscribing();
        // No new live passes; one already running finishes (and is reused when nothing was said after it).
        _liveCts?.Cancel();

        // Esc still cancels while the final pass runs.
        _hotkeys.RegisterTransient(CancelAction, 0, Win32Native.VK_ESCAPE);

        // Keep the mic open a moment so the last word isn't clipped, then play the chime (so it isn't recorded).
        try { await Task.Delay(StopTailMs); } catch { }
        if (_session != sessionId) return;
        StopCapture();
        PlaySound(SoundKind.Stop);

        try { if (_liveTask != null) await _liveTask; } catch { }
        if (_session != sessionId) return;

        var ct = _sessionCts?.Token ?? CancellationToken.None;
        string toInsert;
        try
        {
            toInsert = await Task.Run(() => FinalPassAsync(ct), ct);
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

        // Show the final text for a beat while the pill fades out.
        lock (_textLock) _popup?.SetTranscript(DictationTextFormatter.Join(_committedPieces.Take(_typedPieces).Append(toInsert)));
        _popup?.HideAnimated();
        try
        {
            await WaitForKeysReleasedAsync(1500);
            var text = DictationTextFormatter.PrepareForInsert(toInsert, InsertContext());
            await InsertTextAsync(text);
            RecordInserted(text);
            _broadcast("dictation:result", new { text });
            MaybeShowHebrewHint();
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

    /// <summary>
    /// Text before the caret for joining: what this session already typed (live typing) on top of the caret context
    /// read at start; falls back to the previous dictation into the same window (within 10 min). Null = unknown.
    /// </summary>
    private string? InsertContext()
    {
        var before = _contextBefore;
        if (_insertedThisSession.Length > 0) return (before ?? "") + _insertedThisSession;
        if (before != null) return before;
        if (_target != 0 && _target == _lastInsertTarget && DateTime.UtcNow - _lastInsertAt < TimeSpan.FromMinutes(10))
            return _lastInsertTail;
        return null;
    }

    private void RecordInserted(string text)
    {
        if (text.Length == 0) return;
        _insertedThisSession += text;
        if (_insertedThisSession.Length > 64) _insertedThisSession = _insertedThisSession[^64..];
        _lastInsertTarget = _target;
        _lastInsertTail = _insertedThisSession;
        _lastInsertAt = DateTime.UtcNow;
    }

    /// <summary>Once: after a Hebrew dictation with a small model, suggest the ivrit.ai model.</summary>
    private void MaybeShowHebrewHint()
    {
        if (_language != "he" || _model.IsLarge) return;
        if (Setting(HebrewHintKey, "false") == "true") return;
        SaveSetting(HebrewHintKey, "true");
        var heb = ResolveModel(HebrewModel);
        Notify("Better Hebrew dictation",
            $"For much better Hebrew, download the ivrit.ai model ({FormatSize(heb.ApproxBytes)}). Click to download it and switch to it.",
            () =>
            {
                SaveSetting(ModelKey, heb.Id);
                _ = DownloadModelAsync(heb.Id);
                _openSettings("dictation");
            });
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

    /// <summary>Start committing once the tail is this long. Big models commit sooner so each pass stays short.</summary>
    private double CommitAfterSeconds => _model.IsLarge ? 5 : 9;
    /// <summary>Whisper works on 30 s windows; never let the tail reach that.</summary>
    private double ForceCommitSeconds => _model.IsLarge ? 14 : 22;

    private async Task LiveLoopAsync(int sessionId, CancellationToken liveCt)
    {
        // In-flight passes only stop on Cancel(); stopping recording lets the current pass finish so it can be reused.
        var ct = _sessionCts?.Token ?? CancellationToken.None;

        // Load (or reuse) the model immediately, in parallel with the user starting to talk.
        try
        {
            await _engineLock.WaitAsync(liveCt);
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

        while (!liveCt.IsCancellationRequested)
        {
            // Adaptive pacing: next pass starts max(1.2 s, 1.5 × last pass) after the previous one started.
            var waitMs = (int)Math.Max(MinLiveIntervalMs - _lastPassMs, _lastPassMs * 0.5);
            try { await Task.Delay(Math.Max(150, waitMs), liveCt); }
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
            var sw = Stopwatch.StartNew();
            try
            {
                segs = await TranscribeAsync(tail, PromptFor(), ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Debug.WriteLine($"Dictation live pass failed: {ex.Message}");
                continue;
            }
            finally
            {
                _lastPassMs = sw.Elapsed.TotalMilliseconds;
            }
            if (ct.IsCancellationRequested || _session != sessionId) return;

            segs = FilterSegments(segs, tail);

            // Sliding commit: freeze finished segments so only the tail is re-transcribed next time.
            // Not after stop: the final pass decides what's left (so nothing is committed twice).
            string? newlyCommitted = null;
            var commitStart = tailStart;
            if (!liveCt.IsCancellationRequested && segs.Count > 0 && tailSec >= CommitAfterSeconds)
            {
                var keep = segs.Count - 1;
                var commit = segs.Take(keep).Where(s => s.End <= tailSec - 1.0).ToList();
                if (commit.Count == 0 && tailSec >= ForceCommitSeconds)
                    commit = segs.Count > 1 ? segs.Take(segs.Count - 1).ToList() : segs.ToList();
                if (commit.Count > 0)
                {
                    var endSec = commit[^1].End;
                    var text = SegmentsToText(commit);
                    lock (_textLock)
                    {
                        if (text.Length > 0) { _committedPieces.Add(text); newlyCommitted = text; }
                        _committedSamples = tailStart + Math.Min(tail.Length, (int)(endSec * SampleRate));
                        commitStart = _committedSamples;
                    }
                    segs = segs.Skip(commit.Count).ToList();
                }
            }

            var partial = SegmentsToText(segs);
            string display;
            lock (_textLock)
            {
                _partial = partial;
                _partialStart = commitStart;
                _partialEnd = tailStart + tail.Length;
                display = DictationTextFormatter.Join(_committedPieces.Append(partial));
            }

            Ui(() =>
            {
                if (_session != sessionId) return;
                _popup?.SetTranscript(display);
                if (_state == DictationState.Recording && _liveTyping && newlyCommitted != null) TypeCommittedPieces();
            });
        }
    }

    /// <summary>Final pass over the uncommitted tail; returns the text still to insert (not yet adapted to the caret).</summary>
    private async Task<string> FinalPassAsync(CancellationToken ct)
    {
        int tailStart, partialStart, partialEnd;
        string partial;
        float[] all;
        lock (_textLock)
        {
            tailStart = _committedSamples;
            partial = _partial;
            partialStart = _partialStart;
            partialEnd = _partialEnd;
        }
        lock (_audioLock) all = _samples.ToArray();

        bool anyCommitted;
        lock (_textLock) anyCommitted = _committedPieces.Count > 0;
        // Voice-activity gate over the whole recording: silence inserts nothing.
        if (!anyCommitted && !HasVoice(all, out _))
            return "";

        var tailText = "";
        if (all.Length - tailStart > SampleRate / 4)
        {
            var tail = all.AsSpan(tailStart).ToArray();
            if (HasVoice(tail, out var voicedSec))
            {
                if (partialStart == tailStart && partialEnd > tailStart && partial.Length > 0 && SilentAfter(all, partialEnd))
                {
                    // The last live pass already covered everything that was said: reuse it (instant stop).
                    tailText = partial;
                }
                else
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
                    var segs = FilterSegments(await TranscribeAsync(tail, PromptFor(), ct), tail);
                    tailText = SegmentsToText(segs);
                }
                if (voicedSec < 0.7 && DictationTextFormatter.IsSilencePhrase(tailText)) tailText = "";
            }
        }

        lock (_textLock)
        {
            var pending = _committedPieces.Skip(_typedPieces).ToList();
            if (tailText.Length > 0) pending.Add(tailText);
            return DictationTextFormatter.Join(pending);
        }
    }

    /// <summary>True when there's no speech in the audio after <paramref name="from"/> (with a little overlap).</summary>
    private static bool SilentAfter(float[] all, int from)
    {
        var start = Math.Max(0, from - SampleRate * 3 / 10);
        if (all.Length - start < FrameSamples * 3) return true;
        HasVoice(all.AsSpan(start).ToArray(), out var voiced);
        return voiced < 0.1;
    }

    /// <summary>Initial prompt: language-specific punctuation primer + custom words + the recently committed text.</summary>
    private string PromptFor()
    {
        var lang = _language;
        var basePrompt = lang switch { "he" => HebrewPrompt, "en" => EnglishPrompt, _ => "" };
        var context = "";
        lock (_textLock)
        {
            if (_committedPieces.Count > 0)
            {
                var p = string.Join(" ", _committedPieces);
                var max = lang == "he" ? 120 : 200; // Hebrew costs more tokens per character
                context = p.Length > max ? p[^max..] : p;
            }
        }
        return string.Join(" ", new[] { basePrompt, _customWords, context }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
    }

    private async Task<List<Seg>> TranscribeAsync(float[] samples, string prompt, CancellationToken ct)
    {
        await _engineLock.WaitAsync(ct);
        try
        {
            EnsureFactory(_modelPath);
            var lang = _language;
            var key = lang + "\n" + prompt;
            if (_processor == null || _processorKey != key)
            {
                DisposeProcessor();
                // "auto" = whisper's per-pass language detection (WithLanguageDetection() would only detect, not transcribe).
                var b = _factory!.CreateBuilder()
                    .WithLanguage(lang)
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
        ConfigureRuntime();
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
    internal static bool HasVoice(float[] s, out double voicedSeconds)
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

    /// <summary>
    /// Drops segments over (nearly) silent audio, silence hallucinations ("תודה רבה", "Thanks for watching") over
    /// quiet audio, and echoes of the initial prompt: classic whisper artifacts.
    /// </summary>
    private static List<Seg> FilterSegments(List<Seg> segs, float[] audio)
    {
        if (segs.Count == 0) return segs;
        var result = new List<Seg>(segs.Count);
        foreach (var seg in segs)
        {
            if (IsPromptEcho(seg.Text)) continue;
            var a = Math.Clamp((int)(seg.Start * SampleRate), 0, audio.Length);
            var b = Math.Clamp((int)(seg.End * SampleRate), a, audio.Length);
            if (b - a < FrameSamples * 2) { result.Add(seg); continue; } // too short to judge
            var slice = audio.AsSpan(a, b - a).ToArray();
            HasVoice(slice, out var v);
            // Absolute check too: a segment over pure silence has no frame above ~-46 dBFS.
            var peak = 0f;
            foreach (var x in slice) { var ax = Math.Abs(x); if (ax > peak) peak = ax; }
            if (v < 0.1 && peak < 0.02) continue;
            if (v < 0.6 && DictationTextFormatter.IsSilencePhrase(seg.Text)) continue;
            result.Add(seg);
        }
        return result;
    }

    private static bool IsPromptEcho(string text)
    {
        var t = DictationTextFormatter.Normalize(text).Trim(' ', '.', ',');
        if (t.Length < 8) return false;
        return HebrewPrompt.Contains(t, StringComparison.Ordinal) || EnglishPrompt.Contains(t, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Segments → clean text: tags/credits removed, spoken commands applied, joined with proper spacing.</summary>
    private string SegmentsToText(IEnumerable<Seg> segs)
    {
        var voiceCommands = _voiceCommands;
        return DictationTextFormatter.Join(segs.Select(s =>
        {
            var t = DictationTextFormatter.CleanSegment(s.Text);
            return voiceCommands ? DictationTextFormatter.ApplyVoiceCommands(t) : t;
        }));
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
            chunk = DictationTextFormatter.Join(_committedPieces.Skip(_typedPieces));
            _typedPieces = _committedPieces.Count;
        }
        chunk = DictationTextFormatter.PrepareForInsert(chunk, InsertContext());
        TypeUnicode(chunk);
        RecordInserted(chunk);
    }

    /// <summary>
    /// The few characters before the caret in the focused control (UI Automation TextPattern), so dictated text can
    /// be joined with a space only when needed. "" = caret at the start of the field; null = unknown / unsupported.
    /// Runs on a background MTA thread with a short timeout (some apps answer UIA slowly).
    /// </summary>
    private static Task<string?> ReadTextBeforeCaretAsync()
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var el = System.Windows.Automation.AutomationElement.FocusedElement;
                if (el == null || !el.TryGetCurrentPattern(System.Windows.Automation.TextPattern.Pattern, out var pat)) { tcs.TrySetResult(null); return; }
                var tp = (System.Windows.Automation.TextPattern)pat;
                var sel = tp.GetSelection();
                if (sel == null || sel.Length == 0) { tcs.TrySetResult(null); return; }
                var range = sel[0].Clone();
                // Collapse to the selection start, then extend back a few characters.
                range.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, range,
                    System.Windows.Automation.Text.TextPatternRangeEndpoint.Start);
                range.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start,
                    System.Windows.Automation.Text.TextUnit.Character, -4);
                tcs.TrySetResult(range.GetText(8) ?? "");
            }
            catch
            {
                tcs.TrySetResult(null);
            }
        }) { IsBackground = true, Name = "dictation-caret-context" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return Task.WhenAny(tcs.Task, Task.Delay(400)).ContinueWith(t => t.Result == tcs.Task ? tcs.Task.Result : null, TaskScheduler.Default);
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
        var selected = SelectedModel();
        return new
        {
            enabled = IsEnabled,
            state = _state.ToString().ToLowerInvariant(),
            selectedModel = selected.Id,
            modelInstalled = File.Exists(ModelPath(selected)),
            language = CurrentLanguage(),
            backend = ActiveBackend(),
            gpuEnabled = Setting(GpuKey, "true") != "false",
            modelsDir = ModelsDirectory,
            models = GetModels(),
        };
    }

    public List<object> GetModels()
    {
        var selected = SelectedModel().Id;
        var list = new List<object>();
        foreach (var m in Models)
        {
            var path = ModelPath(m);
            long size = m.ApproxBytes;
            var installed = false;
            long partial = 0;
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists) { installed = true; size = fi.Length; }
                else
                {
                    var part = new FileInfo(path + ".part");
                    if (part.Exists) partial = part.Length;
                }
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
                badge = m.Badge,
                credit = m.Credit,
                isLarge = m.IsLarge,
                sizeBytes = size,
                installed,
                selected = m.Id == selected,
                downloading,
                received = downloading ? received : partial,
                total = total > 0 ? total : m.ApproxBytes,
                resumable = !downloading && partial > 0,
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
        var body = model.Id == HebrewModel
            ? $"Click to download the Hebrew speech model by ivrit.ai ({FormatSize(model.ApproxBytes)}, one time). It runs fully offline on this PC. " +
              "Prefer a smaller download? Pick another model in Settings → Dictation."
            : $"Click to download the {model.Label} model ({FormatSize(model.ApproxBytes)}). It runs fully offline on this PC.";
        Notify("Dictation needs a speech model", body,
            () =>
            {
                _ = DownloadModelAsync(model.Id);
                _openSettings("dictation");
            },
            fallback: () => _openSettings("dictation"));
    }

    /// <summary>
    /// Downloads a model into the models folder (resuming a previous partial download when the server supports
    /// ranges) and verifies the final size against the server's Content-Length.
    /// </summary>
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
            _downloads[m.Id] = (cts, 0, m.ApproxBytes);
        }

        var part = path + ".part";
        try
        {
            Directory.CreateDirectory(ModelsDirectory);
            long existing = 0;
            try { if (File.Exists(part)) existing = new FileInfo(part).Length; } catch { }

            using var req = new HttpRequestMessage(HttpMethod.Get, m.Url);
            if (existing > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);

            if (resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // The partial file is complete (or bogus): verify it below / restart.
                existing = 0;
                try { File.Delete(part); } catch { }
                throw new IOException("The partial download was invalid. Please try again.");
            }
            resp.EnsureSuccessStatusCode();

            var resumed = existing > 0 && resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
            if (!resumed) existing = 0;
            var contentLength = resp.Content.Headers.ContentLength;
            long total = resp.Content.Headers.ContentRange?.Length
                         ?? (contentLength.HasValue ? contentLength.Value + existing : 0);
            var expected = total > 0 ? total : m.ApproxBytes;

            await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token))
            await using (var dst = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buf = new byte[1 << 17];
                long received = existing;
                var lastReport = Stopwatch.StartNew();
                int n;
                while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), cts.Token);
                    received += n;
                    if (lastReport.ElapsedMilliseconds >= 250)
                    {
                        lastReport.Restart();
                        lock (_dlLock) _downloads[m.Id] = (cts, received, expected);
                        _broadcast("dictation:modelProgress", new { id = m.Id, received, total = expected, done = false });
                    }
                }
            }

            var finalSize = new FileInfo(part).Length;
            if (finalSize < expected)
                throw new IOException($"The download stopped early ({FormatSize(finalSize)} of {FormatSize(expected)}). Click Download to resume.");
            if (finalSize > expected)
            {
                try { File.Delete(part); } catch { }
                throw new IOException("The downloaded file has the wrong size. Please try again.");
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
            var cancelled = ex is OperationCanceledException && cts.IsCancellationRequested;
            // A cancelled download is discarded; a network failure keeps the partial file so Download resumes it.
            if (cancelled) { try { if (File.Exists(part)) File.Delete(part); } catch { } }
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
        try { if (File.Exists(path + ".part")) File.Delete(path + ".part"); } catch { }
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
    internal static byte[] BuildChime(double[] freqs)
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
