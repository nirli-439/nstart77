using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Services;
using RaycastPersonal.Windows;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using Application = System.Windows.Application;

namespace RaycastPersonal;

public partial class App : Application
{
    /// <summary>Isolated test instance (NSTART77_DATA_DIR set): own single-instance names, no global hooks, no toasts.</summary>
    internal static readonly bool IsIsolated = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NSTART77_DATA_DIR"));
    private static readonly string InstanceSuffix = IsIsolated ? "_" + Environment.ProcessId : "";
    private static readonly string SingleInstanceMutexName = "nstart77_SingleInstance_Mutex" + InstanceSuffix;
    private static readonly string ShowLauncherEventName = "nstart77_ShowLauncher_Event" + InstanceSuffix;

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _showEventCts;
    private NotifyIcon? _trayIcon;
    private Icon? _trayIconGraphic;
    private System.Threading.Timer? _updatePollTimer;
    private string? _lastNotifiedUpdateVersion;
    private string _lastBalloonAction = "launcher";
    private bool _notifiedReady;

    private DatabaseService? _db;
    private HotkeyService? _hotkeys;
    private WindowManagerService? _windowManager;
    private AppScannerService? _apps;
    private ClipboardMonitorService? _clipboard;
    private SnippetExpansionService? _snippets;
    private FileSearchService? _files;
    private SystemCommandService? _system;
    private ScriptCommandService? _scripts;
    private ColorPickerService? _colorPicker;
    private WinKeyInterceptorService? _winKey;
    private ChromeExtensionService? _chrome;
    private ExtensionService? _extensions;
    private ScreenCaptureService? _capture;
    private AppControlService? _appControl;
    private PackageManagerService? _packages;
    private GoogleDriveService? _gdrive;
    private UpdateService? _update;
    private GeminiDesktopService? _gemini;
    private BridgeDispatcher? _dispatcher;
    private TipsAssistantService? _tips;
    private ToolStripMenuItem? _tipsMenuItem;
    private DictationService? _dictation;
    internal static bool SimpleMode { get; private set; } = true;

    private MainWindow? _mainWindow;
    private NotesWindow? _notesWindow;
    private SettingsWindow? _settingsWindow;

    // Created the first time they are opened; most sessions never need them.
    private NotesWindow? Notes => _notesWindow ??= _dispatcher != null && _db != null && _webEnv != null ? new NotesWindow(_dispatcher, _db, _webEnv) : null;
    private SettingsWindow? Settings => _settingsWindow ??= _dispatcher != null && _db != null && _webEnv != null ? new SettingsWindow(_dispatcher, _db, _webEnv) : null;
    private NotificationToastWindow? _activeToast;
    private CoreWebView2Environment? _webEnv;
    private readonly Dictionary<string, AddonWindow> _addonWindows = new();
    private AddonService? _addons;
    private KeepAwakeService? _keepAwake;
    private string? _pendingAddonOpen;
    private static readonly string AddonEventPrefix = "nstart77_OpenAddon_" + InstanceSuffix;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var addonArg = GetAddonArg(e.Args);
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                if (addonArg != null && EventWaitHandle.TryOpenExisting(AddonEventPrefix + addonArg, out var addonEvent))
                {
                    using (addonEvent) addonEvent.Set();
                }
                else if (EventWaitHandle.TryOpenExisting(ShowLauncherEventName, out var existingEvent))
                {
                    using (existingEvent)
                        existingEvent.Set();
                }
            }
            catch { }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowLauncherEventName);
        _showEventCts = new CancellationTokenSource();
        var showToken = _showEventCts.Token;
        var showListener = new Thread(() =>
        {
            var handles = new WaitHandle[] { _showEvent, showToken.WaitHandle };
            while (!showToken.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled != 0) break;
                try { Dispatcher.BeginInvoke(() => ShowLauncherWithRoute(null)); } catch { }
            }
        })
        {
            IsBackground = true,
            Name = "SingleInstanceWakeListener"
        };
        showListener.Start();
        _pendingAddonOpen = addonArg;
        StartAddonEventListeners(showToken);

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogError("UnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        try
        {
            _db = new DatabaseService();
        // The browser process takes a while to start: launch it first, build the services meanwhile.
        var wv2Data = Path.Combine(_db.DataDirectory, "WebView2");
        Directory.CreateDirectory(wv2Data);
        var envTask = CoreWebView2Environment.CreateAsync(null, wv2Data, RaycastPersonal.Windows.MainWindow.CreateWebViewOptions());
        // Simple mode (default): only search + clipboard + calculator + window tools; background extras stay off.
        SimpleMode = (_db.GetSetting("simpleMode") ?? "true") != "false";
        _windowManager = new WindowManagerService(_db);
        _apps = new AppScannerService(_db);
        _apps.WarmupAsync();
        _clipboard = new ClipboardMonitorService(_db, _windowManager);
        _snippets = new SnippetExpansionService(_db, _clipboard);
        _files = new FileSearchService(_db);
        _system = new SystemCommandService();
        _scripts = new ScriptCommandService(_db);
        _colorPicker = new ColorPickerService(_db, _clipboard);
        _winKey = new WinKeyInterceptorService(_db);
        _chrome = new ChromeExtensionService();
        _extensions = new ExtensionService(_db);
        _capture = new ScreenCaptureService(_db, _clipboard, _windowManager);
        _appControl = new AppControlService(_db, _apps);
        _packages = new PackageManagerService();
        _gdrive = new GoogleDriveService(_db);
        _update = new UpdateService();
        _gemini = new GeminiDesktopService(_db, _clipboard);
        _hotkeys = new HotkeyService(_db);

        var env = await envTask;
        _webEnv = env;

        _dispatcher = new BridgeDispatcher(
            _db, _hotkeys, _windowManager, _apps, _clipboard, _snippets, _files, _system, _scripts, _colorPicker, _winKey,
            _chrome, _extensions, _capture, _appControl, _packages, _gdrive, _update, _gemini,
            getMainHandle: () => _mainWindow != null ? new WindowInteropHelper(_mainWindow).Handle : 0,
            showLauncher: ToggleOrShowLauncher,
            hideLauncher: () =>
            {
                _winKey?.CancelAltTabSession();
                _mainWindow?.SetSuppressDeactivate(false);
                _mainWindow?.HideLauncher();
            },
            setLauncherHeight: h => _mainWindow?.SetLauncherHeight(h),
            toggleNotes: noteId => Notes?.Toggle(noteId),
            hideNotes: () => _notesWindow?.Hide(),
            setNotesTopmost: top => { if (_notesWindow != null) _notesWindow.Topmost = top; },
            setNotesOpacity: op => { if (_notesWindow != null) _notesWindow.Opacity = op; },
            openSettings: tab => Settings?.OpenTab(tab),
            setTrayStatus: status =>
            {
                if (_trayIcon == null) return;
                _trayIcon.Text = status.Length > 63 ? status[..63] : status;
            },
            setTrayVisible: visible =>
            {
                if (_trayIcon != null) _trayIcon.Visible = visible;
            },
            broadcastEvent: BroadcastEvent,
            quitApp: QuitApp,
            onLauncherReady: OnLauncherReady
        );

        _mainWindow = new MainWindow(_dispatcher, _db, env);
        ProductivityBridge.Current = new ProductivityBridge(_db, _clipboard, BroadcastEvent, () => _mainWindow?.HideLauncher(), env, _dispatcher);
        try { ProductivityBridge.Current.Widgets.RestoreOnStartup(); } catch (Exception wex) { LogError("RestoreWidgets", wex); }

        _clipboard.ItemCaptured += item => BroadcastEvent("clipboard:updated", item);
        if (!IsIsolated) _clipboard.Initialize();
        if (!IsIsolated && !SimpleMode) _snippets.Start();
        _files.IndexProgressChanged += status => BroadcastProgress("files:indexProgress", status, status.IsIndexing);
        _gdrive.IndexProgressChanged += status => BroadcastProgress("gdrive:indexProgress", status, status.IsIndexing);
        _ = Task.Run(async () =>
        {
            _files?.StartScheduler();
            await Task.Delay(1500);
            if (!SimpleMode) _gdrive?.StartIndexing();
        });
        _winKey.StartMenuTriggered += ToggleLauncherAtStart;
        _winKey.EnabledChanged += SetStartButtonOverlay;
        if (!IsIsolated) SetStartButtonOverlay(_winKey.IsEnabledSetting);
        _winKey.SnippingTriggered += () =>
        {
            _mainWindow?.HideLauncher();
            _ = _capture?.CaptureAreaAsync();
        };
        _winKey.AddonTakeoverTriggered += id => OpenAddonWindow(id, popup: true);
        _winKey.AltTabTriggered += reverse =>
        {
            _mainWindow?.SetSuppressDeactivate(true);
            ShowLauncherWithRoute(reverse ? "alttab:prev" : "alttab:next");
        };
        _winKey.AltTabStepped += delta => _mainWindow?.SendEvent("switcher:step", new { delta });
        _winKey.AltTabSelectIndex += index =>
        {
            _mainWindow?.SetSuppressDeactivate(false);
            _mainWindow?.SendEvent("switcher:selectIndex", new { index });
        };
        _winKey.AltTabCommitted += () =>
        {
            _mainWindow?.SetSuppressDeactivate(false);
            _mainWindow?.SendEvent("switcher:commit", null);
        };
        _winKey.AltTabCancelled += () =>
        {
            _mainWindow?.SetSuppressDeactivate(false);
            _mainWindow?.HideLauncher();
        };
        _winKey.RemapAppAction += action =>
        {
            switch (action)
            {
                case "toggle-launcher":
                    ToggleLauncher();
                    break;
                case "task-switcher":
                    ShowLauncherWithRoute("run:cmd:switch-windows");
                    break;
                case "open-notes":
                    Notes?.Toggle();
                    break;
                case "open-clipboard":
                    ShowLauncherWithRoute("clipboard");
                    break;
            }
        };
        _winKey.KeyCaptured += (key, cancelled) => BroadcastEvent("keyboard:capturedKey", new { key, cancelled });
        if (!IsIsolated) _winKey.Start();

        _hotkeys.HotkeyPressed += OnHotkeyPressed;
        _hotkeys.StatusChanged += status => BroadcastEvent("hotkey:status", status);
        if (!IsIsolated) _hotkeys.Initialize();

        _dictation = new DictationService(_db, _clipboard, _windowManager, _hotkeys, BroadcastEvent,
            tab => Dispatcher.BeginInvoke(() => Settings?.OpenTab(tab)));
        DictationService.Current = _dictation;

        _tips = new TipsAssistantService(
            _db,
            openLauncher: ShowLauncherWithRoute,
            isLauncherVisible: () => _mainWindow != null && _mainWindow.IsVisible && !_mainWindow.IsPrewarming,
            getLauncherHotkey: () => _hotkeys?.CurrentStatus.ActiveLauncherHotkey ?? "Alt+Space");
        TipsAssistantService.Current = _tips;
        _tips.EnabledChanged += enabled => BroadcastEvent("settings:changed", new { key = TipsAssistantService.EnabledSettingKey, value = enabled ? "true" : "false", all = _db?.GetAllSettings(), systemAppearance = BridgeDispatcher.GetWindowsAppearance() });
        _tips.SettingChanged += (key, value) => BroadcastEvent("settings:changed", new { key, value, all = _db?.GetAllSettings(), systemAppearance = BridgeDispatcher.GetWindowsAppearance() });
        if (!IsTempSmokeRun() && !SimpleMode) _tips.Start();

        // Add-ons (Settings > Add-ons): Task Manager / Clipboard Manager windows, Keep Awake, Downloads Stack, Mister DM.
        try
        {
            _keepAwake = new KeepAwakeService(_db, BroadcastEvent);
            KeepAwakeService.Current = _keepAwake;
            _keepAwake.Changed += () => Dispatcher.BeginInvoke(() => UpdateTrayKeepAwake(updateTooltip: true));
            _addons = new AddonService(_db, BroadcastEvent)
            {
                OpenWindow = (id, popup) => OpenAddonWindow(id, popup),
                HideWindow = id => { if (_addonWindows.TryGetValue(id, out var w)) w.HideWindow(); },
                ReplaceChanged = () => Dispatcher.BeginInvoke(ApplyAddonTakeovers),
            };
            AddonService.Current = _addons;
            _addons.ApplySetupSelections();
            ApplyAddonTakeovers();
            if (!IsTempSmokeRun()) _ = Task.Run(() => _addons.SyncShortcuts());
        }
        catch (Exception adx) { LogError("Addons", adx); }

        // Nova's notification chat: Windows notifications as chat bubbles next to Nova (replaces the Windows pop-ups).
        try
        {
            var tips = _tips;
            NotificationChatService.Current = new NotificationChatService(
                _db,
                isQuiet: () => tips.IsEnabled ? tips.IsQuietForChat : TipsAssistantService.UserBusy(),
                novaRect: () => tips.NovaScreenRect(),
                setUnread: n => tips.SetChatUnread(n),
                nudgeNova: () => tips.Nudge());
            if (!IsTempSmokeRun() && !SimpleMode) NotificationChatService.Current.Apply();
        }
        catch (Exception ncx) { LogError("NotificationChat", ncx); }

        // Downloads Stack: default companion app, installed/adopted in the background ~20s after launch.
        try
        {
            DownloadsStackService.Current ??= new DownloadsStackService(_db, BroadcastEvent);
            if (!IsTempSmokeRun() && !SimpleMode) DownloadsStackService.Current.StartBackground(TimeSpan.FromSeconds(20));
        }
        catch (Exception dsx) { LogError("DownloadsStack", dsx); }

        SetupTrayIcon();

        // Sync Windows autorun on boot when running from a non-temporary location
        try
        {
            if (!IsTempSmokeRun() && (_db.GetSetting("launchAtStartup") ?? "true") == "true")
                BridgeDispatcher.SetWindowsStartup(true);
        }
        catch { }

        _apps.AppsUpdated += list => BroadcastEvent("apps:changed", list);
        _apps.NewAppsDetected += added =>
        {
            BroadcastEvent("apps:newDetected", added);
            if ((_db?.GetSetting("notifyNewApps") ?? "true") != "true") return;

            string title = added.Count == 1
                ? "New Software Detected — nstart77"
                : $"{added.Count} New Apps Detected — nstart77";
            string body = added.Count == 1
                ? $"{added[0].Name} is ready to run. Click to configure a shortcut."
                : $"{string.Join(", ", added.Take(2).Select(a => a.Name))}{(added.Count > 2 ? $" (+{added.Count - 2} more)" : "")} added to nstart77. Click to set shortcuts.";
            ShowWindowsNotification(title, body, "new-apps");
        };
        _ = Task.Run(async () =>
        {
            await Task.Delay(2500);
            _apps?.StartWatching();
        });

        // Startup leaves a lot of garbage behind (index parsing, XAML, JSON): hand it back once things are quiet.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            MemoryTrim.AfterLargeRelease();
        });

        // Background GitHub update check 5s after startup + every 4 hours
        _ = Task.Run(async () =>
        {
            await Task.Delay(5000);
            await CheckForUpdatesAndNotifyAsync();
        });
        _updatePollTimer = new System.Threading.Timer(_ => _ = CheckForUpdatesAndNotifyAsync(), null, TimeSpan.FromHours(4), TimeSpan.FromHours(4));

        // Start minimized in the tray only when launched with --minimized (e.g. Windows boot autorun) or smoke-test;
        // otherwise open the launcher immediately so manual launches visibly appear.
        var settingsArgument = e.Args.FirstOrDefault(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--settings=", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = IsTempSmokeRun() || _pendingAddonOpen != null || e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (settingsArgument != null)
            Settings?.OpenTab(settingsArgument.Contains('=') ? settingsArgument.Split('=', 2)[1] : null);
        else if (startMinimized)
            _mainWindow.PrewarmOffscreen();
        else
            ShowLauncherWithRoute(null);
        if (_pendingAddonOpen != null)
        {
            OpenAddonWindow(_pendingAddonOpen, popup: false);
            _pendingAddonOpen = null;
        }
        }
        catch (Exception ex)
        {
            LogError("OnStartup", ex);
        }
    }

    private void OnHotkeyPressed(string actionKey)
    {
        if (actionKey == "launcher:toggle")
        {
            ToggleLauncher();
        }
        else if (actionKey == "notes:toggle")
        {
            Notes?.Toggle();
        }
        else if (actionKey == "clipboard:open")
        {
            ShowLauncherWithRoute("clipboard");
        }
        else if (actionKey == DictationService.HotkeyAction)
        {
            _dictation?.OnHotkey();
        }
        else if (actionKey == DictationService.CancelAction)
        {
            _dictation?.Cancel();
        }
        else if (actionKey.StartsWith("cmd:", StringComparison.Ordinal))
        {
            var cmdId = actionKey[4..];
            if (cmdId.StartsWith("wm:", StringComparison.Ordinal))
            {
                _windowManager?.CaptureForegroundWindow(GetOwnHandles());
                _windowManager?.ExecuteLayout(cmdId[3..]);
            }
            else if (cmdId.StartsWith("app:", StringComparison.Ordinal) || cmdId.StartsWith("game:", StringComparison.Ordinal))
            {
                var app = _apps?.GetAppById(cmdId);
                if (app != null)
                {
                    var mode = _db?.GetSetting("appHotkeyAction") ?? "launch";
                    if (mode == "toggle" && !app.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && app.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        var procName = Path.GetFileNameWithoutExtension(app.Path);
                        var hwnd = Win32Native.FindVisibleWindowByProcessName(procName);
                        if (hwnd != 0)
                        {
                            if (Win32Native.GetForegroundWindow() == hwnd)
                                Win32Native.ShowWindow(hwnd, Win32Native.SW_MINIMIZE);
                            else
                                Win32Native.ForceForeground(hwnd);
                            return;
                        }
                    }
                    _apps?.LaunchApp(app.Path, app.Arguments, app.WorkingDirectory);
                }
            }
            else
            {
                ShowLauncherWithRoute($"run:{cmdId}");
            }
        }
    }

    private void OnLauncherReady()
    {
        _mainWindow?.CompletePrewarm();
        if (IsIsolated)
        {
            var elapsed = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            try { File.AppendAllText(Path.Combine(_db!.DataDirectory, "ready.log"), $"{elapsed:0}\n"); } catch { }
        }
        if (_notifiedReady) return;
        _notifiedReady = true;
        if (IsTempSmokeRun()) return;

        var hotkey = _hotkeys?.CurrentStatus.ActiveLauncherHotkey ?? "Alt+Space";
        ShowWindowsNotification(
            "nstart77 is ready to use",
            $"Minimized in your tray. Press {hotkey} (or Win) anytime, or click here to open.",
            "launcher");
    }

    private static bool IsTempSmokeRun()
    {
        if (IsIsolated) return true;
        var exePath = Environment.ProcessPath ?? "";
        var tempRoot = Path.GetTempPath();
        return !string.IsNullOrEmpty(exePath) && exePath.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase);
    }

    private void ToggleLauncher()
    {
        if (_mainWindow == null) return;
        if (_mainWindow.IsVisible && !_mainWindow.IsPrewarming)
            _mainWindow.HideLauncher();
        else
            ShowLauncherWithRoute(null);
    }

    private StartButtonOverlay? _startOverlay;

    private void ToggleLauncherAtStart()
    {
        if (_mainWindow == null || _windowManager == null) return;
        if (_mainWindow.IsVisible && !_mainWindow.IsPrewarming)
        {
            _mainWindow.HideLauncher();
            return;
        }
        _windowManager.CaptureForegroundWindow(GetOwnHandles());
        _mainWindow.ShowLauncher(null, atStart: true);
    }

    private void SetStartButtonOverlay(bool on)
    {
        if (IsIsolated) return;
        try
        {
            if (on)
            {
                _startOverlay ??= new StartButtonOverlay(ToggleLauncherAtStart);
                _startOverlay.Enable();
            }
            else _startOverlay?.Disable();
        }
        catch { }
    }

    private void ToggleOrShowLauncher()
    {
        if (_mainWindow == null) return;
        if (!_mainWindow.IsVisible)
            ShowLauncherWithRoute(null);
    }

    private void ShowLauncherWithRoute(string? route)
    {
        if (_mainWindow == null || _windowManager == null) return;
        _windowManager.CaptureForegroundWindow(GetOwnHandles());
        _mainWindow.ShowLauncher(route);
    }

    private nint[] GetOwnHandles()
    {
        var list = new List<nint>();
        if (_mainWindow != null) list.Add(new WindowInteropHelper(_mainWindow).Handle);
        if (_notesWindow != null) list.Add(new WindowInteropHelper(_notesWindow).Handle);
        if (_settingsWindow != null) list.Add(new WindowInteropHelper(_settingsWindow).Handle);
        foreach (var w in _addonWindows.Values) list.Add(new WindowInteropHelper(w).Handle);
        return list.ToArray();
    }

    /// <summary>Progress arrives several times a second; hidden windows only get the final state instead of re-rendering for each step.</summary>
    private void BroadcastProgress(string name, object payload, bool inProgress)
    {
        if (!inProgress) { BroadcastEvent(name, payload); return; }
        Dispatcher.BeginInvoke(() =>
        {
            if (_mainWindow is { IsVisible: true }) _mainWindow.SendEvent(name, payload);
            if (_settingsWindow is { IsVisible: true }) _settingsWindow.SendEvent(name, payload);
        });
    }

    private void BroadcastEvent(string name, object? payload)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainWindow?.SendEvent(name, payload);
            _notesWindow?.SendEvent(name, payload);
            _settingsWindow?.SendEvent(name, payload);
            foreach (var w in _addonWindows.Values) w.SendEvent(name, payload);
            ProductivityBridge.Current?.Widgets.Broadcast(name, payload);
        });
    }

    private void SetupTrayIcon()
    {
        _trayIconGraphic = LoadBrandIcon();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Launcher", null, (_, _) => ShowLauncherWithRoute(null));
        menu.Items.Add("Clipboard History", null, (_, _) => ShowLauncherWithRoute("clipboard"));
        menu.Items.Add("Floating Notes", null, (_, _) => Notes?.Toggle());
        var taskMgrItem = new ToolStripMenuItem("Task Manager", null, (_, _) => OpenAddonWindow("task-manager", false));
        menu.Items.Add(taskMgrItem);
        _keepAwakeMenu = new ToolStripMenuItem("Keep Awake");
        void AddAwake(string label, Action act) => _keepAwakeMenu.DropDownItems.Add(label, null, (_, _) => act());
        AddAwake("Until I turn it off", () => _keepAwake?.Start());
        AddAwake("For 30 minutes", () => _keepAwake?.Start(30));
        AddAwake("For 1 hour", () => _keepAwake?.Start(60));
        AddAwake("For 2 hours", () => _keepAwake?.Start(120));
        AddAwake("For 4 hours", () => _keepAwake?.Start(240));
        _keepAwakeMenu.DropDownItems.Add(new ToolStripSeparator());
        _keepAwakeDisplayItem = new ToolStripMenuItem("Keep the screen on too") { CheckOnClick = false };
        _keepAwakeDisplayItem.Click += (_, _) =>
        {
            if (_keepAwake == null || _db == null) return;
            var on = !string.Equals(_db.GetSetting("keepAwake.keepDisplay"), "true", StringComparison.OrdinalIgnoreCase);
            _keepAwake.SetKeepDisplay(on);
            _keepAwakeDisplayItem.Checked = on;
        };
        _keepAwakeMenu.DropDownItems.Add(_keepAwakeDisplayItem);
        _keepAwakeOffItem = new ToolStripMenuItem("Turn off", null, (_, _) => _keepAwake?.Stop());
        _keepAwakeMenu.DropDownItems.Add(_keepAwakeOffItem);
        menu.Items.Add(_keepAwakeMenu);
        menu.Items.Add("Add-ons...", null, (_, _) => Settings?.OpenTab("addons"));
        menu.Items.Add("Settings & Themes...", null, (_, _) => Settings?.OpenTab("general"));
        menu.Items.Add("Indexing & Ignored Folders...", null, (_, _) => Settings?.OpenTab("file-search"));
        menu.Items.Add("Quick Guide (5 Steps)...", null, (_, _) => ShowLauncherWithRoute("tour"));
        menu.Items.Add("Check for Updates...", null, (_, _) => Settings?.OpenTab("about"));
        menu.Items.Add(new ToolStripSeparator());
        _tipsMenuItem = new ToolStripMenuItem("Show Nova assistant") { CheckOnClick = false };
        _tipsMenuItem.Click += (_, _) =>
        {
            if (_tips == null) return;
            var enable = !_tips.IsEnabled;
            _tips.SetEnabled(enable);
            _tipsMenuItem.Checked = enable;
            BroadcastEvent("settings:changed", new { key = TipsAssistantService.EnabledSettingKey, value = enable ? "true" : "false", all = _db?.GetAllSettings(), systemAppearance = BridgeDispatcher.GetWindowsAppearance() });
        };
        menu.Items.Add(_tipsMenuItem);
        menu.Items.Add("Show a tip now", null, (_, _) => _tips?.ShowNow());
        var voiceItem = new ToolStripMenuItem("Nova reads notifications aloud") { CheckOnClick = false };
        voiceItem.Click += (_, _) =>
        {
            if (_tips == null) return;
            var on = !_tips.VoiceEnabled;
            _tips.SetVoiceEnabled(on);
            voiceItem.Checked = on;
            BroadcastEvent("settings:changed", new { key = TipsAssistantService.VoiceSettingKey, value = on ? "true" : "false", all = _db?.GetAllSettings(), systemAppearance = BridgeDispatcher.GetWindowsAppearance() });
        };
        menu.Items.Add(voiceItem);
        menu.Items.Add(new ToolStripSeparator());
        var dictationItem = new ToolStripMenuItem("Dictation") { CheckOnClick = false };
        dictationItem.Click += (_, _) =>
        {
            if (_db == null) return;
            var on = (_db.GetSetting(DictationService.EnabledKey) ?? "true") == "false";
            _db.SetSetting(DictationService.EnabledKey, on ? "true" : "false");
            dictationItem.Checked = on;
            if (!on) _dictation?.Cancel();
            _hotkeys?.ReloadAllHotkeys();
            BroadcastEvent("settings:changed", new { key = DictationService.EnabledKey, value = on ? "true" : "false", all = _db.GetAllSettings(), systemAppearance = BridgeDispatcher.GetWindowsAppearance() });
        };
        menu.Items.Add(dictationItem);
        menu.Opening += (_, _) =>
        {
            if (_db != null)
            {
                var enabled = (_db.GetSetting(DictationService.EnabledKey) ?? "true") != "false";
                var hk = _hotkeys?.CurrentStatus.DictationHotkey;
                dictationItem.Checked = enabled;
                dictationItem.Text = enabled && !string.IsNullOrWhiteSpace(hk) && hk != "None"
                    ? $"Dictation ({hk})"
                    : "Dictation";
            }
            if (_tipsMenuItem != null && _tips != null) _tipsMenuItem.Checked = _tips.IsEnabled;
            if (_addons != null)
            {
                taskMgrItem.Visible = _addons.IsEnabled("task-manager");
                if (_keepAwakeMenu != null) _keepAwakeMenu.Visible = _addons.IsEnabled(KeepAwakeService.AddonId);
            }
            UpdateTrayKeepAwake(updateTooltip: false);
            if (_tips != null) { voiceItem.Checked = _tips.VoiceEnabled; voiceItem.Enabled = _tips.IsEnabled; }
        };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => QuitApp());

        _trayIcon = new NotifyIcon
        {
            Icon = _trayIconGraphic,
            Text = "nstart77",
            ContextMenuStrip = menu
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
                ToggleLauncher();
        };
        _trayIcon.BalloonTipClicked += (_, _) =>
        {
            if (_lastBalloonAction == "update")
                Settings?.OpenTab("about");
            else if (_lastBalloonAction == "new-apps")
                Settings?.OpenTab("applications");
            else
                ShowLauncherWithRoute(null);
        };

        // Set Visible = true strictly AFTER Icon, Text, and ContextMenuStrip are assigned
        _trayIcon.Visible = (_db?.GetSetting("showInTray") ?? "true") == "true";

        // Ensure Windows 11 shows the icon directly in the tray rather than hiding it in overflow
        if (!IsIsolated) _ = PromoteTrayIconInWindows11Async();
    }

    private static Icon LoadBrandIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("RaycastPersonal.app.ico");
            if (stream != null)
                return new Icon(stream);
        }
        catch { }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return extracted;
            }
        }
        catch { }

        return SystemIcons.Application;
    }

    /// <summary>
    /// Windows 11 hides new tray icons in the overflow. Explorer writes our
    /// NotifyIconSettings entry some time after the icon first appears, so keep
    /// retrying (and re-check periodically, e.g. after Explorer restarts or an
    /// update changes the exe) until it is promoted to the visible tray.
    /// </summary>
    private static async Task PromoteTrayIconInWindows11Async()
    {
        int[] delaysMs = { 600, 3000, 10000, 30000, 120000 };
        foreach (var d in delaysMs)
        {
            await Task.Delay(d);
            if (TryPromoteTrayIcon()) break;
        }
        while (true)
        {
            await Task.Delay(TimeSpan.FromMinutes(10));
            TryPromoteTrayIcon();
        }
    }

    private static bool TryPromoteTrayIcon()
    {
        var found = false;
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: false);
            if (root == null) return false;
            foreach (var subName in root.GetSubKeyNames())
            {
                using var sub = Registry.CurrentUser.OpenSubKey($@"Control Panel\NotifyIconSettings\{subName}", writable: true);
                var exe = sub?.GetValue("ExecutablePath") as string;
                if (!string.IsNullOrEmpty(exe) && exe.EndsWith("nstart77.exe", StringComparison.OrdinalIgnoreCase))
                {
                    if (sub?.GetValue("IsPromoted") is not int v || v != 1)
                        sub?.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    found = true;
                }
            }
        }
        catch { }
        return found;
    }

    private async Task CheckForUpdatesAndNotifyAsync()
    {
        try
        {
            if (_update == null || (_db?.GetSetting("autoCheckUpdates") ?? "true") != "true") return;
            var info = await _update.CheckForUpdatesAsync();
            if (info.UpdateAvailable)
            {
                BroadcastEvent("update:available", info);
                if ((_db?.GetSetting("notifyUpdates") ?? "true") == "true" &&
                    !string.Equals(_lastNotifiedUpdateVersion, info.LatestVersion, StringComparison.OrdinalIgnoreCase))
                {
                    _lastNotifiedUpdateVersion = info.LatestVersion;
                    ShowWindowsNotification(
                        "nstart77 Update Available",
                        $"Version v{info.LatestVersion} is available on GitHub. Click to install.",
                        "update");
                }
            }
        }
        catch { }
    }

    private void ShowWindowsNotification(string title, string body, string clickAction)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _lastBalloonAction = clickAction;
                Action onClick = () =>
                {
                    if (clickAction == "update")
                        Settings?.OpenTab("about");
                    else if (clickAction == "new-apps")
                        Settings?.OpenTab("applications");
                    else
                        ShowLauncherWithRoute(null);
                };
                // Nova speaks notifications when the assistant is on; otherwise use the regular toast.
                if (_tips != null && _tips.Notify(title, body, onClick)) return;
                _activeToast?.Dismiss();
                _activeToast = new NotificationToastWindow(title, body, clickAction, onClick);
                _activeToast.Show();
            }
            catch { }
        });
    }

    private void LogError(string context, Exception ex)
    {
        try
        {
            var dir = _db?.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nstart77");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] {context}: {ex}\n\n");
        }
        catch { }
    }

    // ------------------------------------------------------------------ add-ons

    private ToolStripMenuItem? _keepAwakeMenu;
    private ToolStripMenuItem? _keepAwakeDisplayItem;
    private ToolStripMenuItem? _keepAwakeOffItem;

    private static string? GetAddonArg(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (!args[i].Equals("--addon", StringComparison.OrdinalIgnoreCase)) continue;
            var id = args[i + 1].Trim().ToLowerInvariant();
            return AddonService.Catalog.Any(a => a.Id == id && a.Kind == "window") ? id : null;
        }
        return null;
    }

    /// <summary>A second "nstart77.exe --addon id" (Start menu shortcut / pinned taskbar icon) signals us to open it.</summary>
    private void StartAddonEventListeners(CancellationToken token)
    {
        foreach (var a in AddonService.Catalog.Where(x => x.Kind == "window"))
        {
            var id = a.Id;
            EventWaitHandle ev;
            try { ev = new EventWaitHandle(false, EventResetMode.AutoReset, AddonEventPrefix + id); }
            catch { continue; }
            new Thread(() =>
            {
                var handles = new WaitHandle[] { ev, token.WaitHandle };
                while (!token.IsCancellationRequested)
                {
                    if (WaitHandle.WaitAny(handles) != 0) break;
                    try { Dispatcher.BeginInvoke(() => OpenAddonWindow(id, popup: false)); } catch { }
                }
                try { ev.Dispose(); } catch { }
            }) { IsBackground = true, Name = "AddonWake:" + id }.Start();
        }
    }

    private void OpenAddonWindow(string id, bool popup)
    {
        if (_dispatcher == null || _db == null || _webEnv == null) { _pendingAddonOpen = id; return; }
        var def = AddonService.Get(id);
        if (def == null || def.Kind != "window") return;
        if (!_addonWindows.TryGetValue(id, out var w))
        {
            w = id == "clipboard-manager"
                ? new AddonWindow(id, "Clipboard Manager", 760, 520, _dispatcher, _db, _webEnv) { PopupWhenHotkey = true }
                : new AddonWindow(id, "Task Manager", 900, 620, _dispatcher, _db, _webEnv);
            _addonWindows[id] = w;
        }
        // Paste targets the app that was in front before the clipboard window opened.
        if (id == "clipboard-manager") _windowManager?.CaptureForegroundWindow(GetOwnHandles());
        _mainWindow?.HideLauncher();
        if (popup && w.IsVisible && w.IsActive) w.HideWindow();
        else w.ShowWindow(popup);
    }

    private void ApplyAddonTakeovers()
    {
        if (_winKey == null || _addons == null) return;
        // Simple mode hides the Task Manager add-on, so Ctrl+Shift+Esc goes back to Windows. Win+V stays: clipboard is kept.
        _winKey.SetAddonTakeovers(!SimpleMode && _addons.IsReplacing("task-manager"), _addons.IsReplacing("clipboard-manager"));
    }

    private void UpdateTrayKeepAwake(bool updateTooltip)
    {
        if (_keepAwake == null) return;
        var active = _keepAwake.IsActive;
        if (_keepAwakeMenu != null)
        {
            _keepAwakeMenu.Checked = active;
            _keepAwakeMenu.Text = active ? "Keep Awake (on)" : "Keep Awake";
            _keepAwakeMenu.ToolTipText = _keepAwake.Describe();
        }
        if (_keepAwakeOffItem != null) _keepAwakeOffItem.Enabled = active;
        if (_keepAwakeDisplayItem != null && _db != null)
            _keepAwakeDisplayItem.Checked = string.Equals(_db.GetSetting("keepAwake.keepDisplay"), "true", StringComparison.OrdinalIgnoreCase);
        if (updateTooltip && _trayIcon != null)
            _trayIcon.Text = active ? "nstart77 · Keep Awake on" : "nstart77";
    }

    private void QuitApp()
    {
        try { _showEventCts?.Cancel(); } catch { }
        try { _showEvent?.Set(); } catch { }
        try { _showEvent?.Dispose(); } catch { }
        try { _showEventCts?.Dispose(); } catch { }
        try { _updatePollTimer?.Dispose(); } catch { }
        try { _apps?.Dispose(); } catch { }
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _trayIconGraphic?.Dispose();
        _appControl?.Dispose();
        try { _dictation?.Dispose(); } catch { }
        try { _keepAwake?.Dispose(); } catch { }
        try { NotificationChatService.Current?.Dispose(); } catch { }
        _hotkeys?.Dispose();
        try { _startOverlay?.Disable(); _startOverlay?.Close(); } catch { }
        _winKey?.Dispose();
        _snippets?.Dispose();
        _clipboard?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
