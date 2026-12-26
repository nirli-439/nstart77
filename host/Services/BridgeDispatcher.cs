using Microsoft.Win32;
using RaycastPersonal.Models;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class BridgeDispatcher
{
    public event Action? SettingsReady;
    public event Action<int, string>? SettingsLoading;
    private readonly DatabaseService _db;
    private readonly HotkeyService _hotkeys;
    private readonly WindowManagerService _windowManager;
    private readonly AppScannerService _apps;
    private readonly ClipboardMonitorService _clipboard;
    private readonly SnippetExpansionService _snippets;
    private readonly FileSearchService _files;
    private readonly SystemCommandService _system;
    private readonly ScriptCommandService _scripts;
    private readonly ColorPickerService _colorPicker;
    private readonly WinKeyInterceptorService _winKey;
    private readonly ChromeExtensionService _chrome;
    private readonly ExtensionService _extensions;
    private readonly ScreenCaptureService _capture;
    private readonly AppControlService _appControl;
    private readonly PackageManagerService _packages;
    private readonly GoogleDriveService _gdrive;
    private readonly UpdateService _update;
    private readonly GeminiDesktopService _gemini;
    private PasswordManagerService? _passwordsSvc;
    private PasswordManagerService Passwords => _passwordsSvc ??= new PasswordManagerService(_db, _clipboard);
    private readonly AppPackService _appPacks = new();
    private RequiredToolsService? _toolsSvc;
    private RequiredToolsService Tools => _toolsSvc ??= new RequiredToolsService(_appPacks);
    private HerdrService? _herdrSvc;
    private HerdrService Herdr => _herdrSvc ??= new HerdrService(_db);

    private readonly Func<nint> _getMainHandle;
    private readonly Action _showLauncher;
    private readonly Action _hideLauncher;
    private readonly Action<double> _setLauncherHeight;
    private readonly Action _toggleNotes_unused = () => { };
    private readonly Action<long?> _toggleNotes;
    private readonly Action _hideNotes;
    private readonly Action<bool> _setNotesTopmost;
    private readonly Action<double> _setNotesOpacity;
    private readonly Action<string?> _openSettings;
    private readonly Action<string> _setTrayStatus;
    private readonly Action<bool> _setTrayVisible;
    private readonly Action<string, object?> _broadcastEvent;
    private readonly Action _quitApp;
    private readonly Action _onLauncherReady;

    private static readonly HttpClient _ratesHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public BridgeDispatcher(
        DatabaseService db,
        HotkeyService hotkeys,
        WindowManagerService windowManager,
        AppScannerService apps,
        ClipboardMonitorService clipboard,
        SnippetExpansionService snippets,
        FileSearchService files,
        SystemCommandService system,
        ScriptCommandService scripts,
        ColorPickerService colorPicker,
        WinKeyInterceptorService winKey,
        ChromeExtensionService chrome,
        ExtensionService extensions,
        ScreenCaptureService capture,
        AppControlService appControl,
        PackageManagerService packages,
        GoogleDriveService gdrive,
        UpdateService update,
        GeminiDesktopService gemini,
        Func<nint> getMainHandle,
        Action showLauncher,
        Action hideLauncher,
        Action<double> setLauncherHeight,
        Action<long?> toggleNotes,
        Action hideNotes,
        Action<bool> setNotesTopmost,
        Action<double> setNotesOpacity,
        Action<string?> openSettings,
        Action<string> setTrayStatus,
        Action<bool> setTrayVisible,
        Action<string, object?> broadcastEvent,
        Action quitApp,
        Action onLauncherReady)
    {
        _db = db;
        _hotkeys = hotkeys;
        _windowManager = windowManager;
        _apps = apps;
        _clipboard = clipboard;
        _snippets = snippets;
        _files = files;
        _system = system;
        _scripts = scripts;
        _colorPicker = colorPicker;
        _winKey = winKey;
        _chrome = chrome;
        _extensions = extensions;
        _capture = capture;
        _appControl = appControl;
        _packages = packages;
        _gdrive = gdrive;
        _update = update;
        _gemini = gemini;
        _getMainHandle = getMainHandle;
        _showLauncher = showLauncher;
        _hideLauncher = hideLauncher;
        _setLauncherHeight = setLauncherHeight;
        _toggleNotes = toggleNotes;
        _hideNotes = hideNotes;
        _setNotesTopmost = setNotesTopmost;
        _setNotesOpacity = setNotesOpacity;
        _openSettings = openSettings;
        _setTrayStatus = setTrayStatus;
        _setTrayVisible = setTrayVisible;
        _broadcastEvent = broadcastEvent;
        _extensions.ExtensionsChanged += () =>
        {
            _broadcastEvent("extensions:changed", new
            {
                states = _extensions.GetInstallStates(),
                local = _extensions.ListLocalExtensions()
            });
        };
        _quitApp = quitApp;
        _onLauncherReady = onLauncherReady;
    }

    public async Task<string> HandleMessageAsync(string rawJson)
    {
        BridgeRequest? req = null;
        try
        {
            req = JsonSerializer.Deserialize<BridgeRequest>(rawJson, JsonOpts);
            if (req == null) throw new InvalidOperationException("Invalid request");
            var result = await DispatchAsync(req.Method, req.Params);
            return JsonSerializer.Serialize(new BridgeResponse { Id = req.Id, Result = result }, JsonOpts);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new BridgeResponse
            {
                Id = req?.Id ?? "",
                Error = new BridgeError { Code = "ERR_BRIDGE", Message = ex.Message }
            }, JsonOpts);
        }
    }

    private async Task<object?> DispatchAsync(string method, JsonElement? p)
    {
        switch (method)
        {
            // Launcher / Window host
            case "window.hide":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                return true;

            case "window.show":
                System.Windows.Application.Current.Dispatcher.Invoke(_showLauncher);
                return true;

            case "window.setHeight":
                var h = GetDouble(p, "height", 475);
                System.Windows.Application.Current.Dispatcher.Invoke(() => _setLauncherHeight(h));
                return true;

            case "window.startDrag":
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    var hwnd = _getMainHandle();
                    if (hwnd != 0)
                    {
                        Win32Native.ReleaseCapture();
                        Win32Native.SendMessage(hwnd, Win32Native.WM_NCLBUTTONDOWN, Win32Native.HTCAPTION, 0);
                    }
                });
                return true;

            case "window.openNotes":
                {
                    var rawNoteId = GetLong(p, "noteId", 0);
                    long? nid = rawNoteId > 0 ? rawNoteId : null;
                    System.Windows.Application.Current.Dispatcher.Invoke(() => _toggleNotes(nid));
                    return true;
                }

            case "window.hideNotes":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideNotes);
                return true;

            case "window.setNotesTopmost":
                var top = GetBool(p, "topmost", true);
                _db.SetSetting("notesAlwaysOnTop", top ? "true" : "false");
                System.Windows.Application.Current.Dispatcher.Invoke(() => _setNotesTopmost(top));
                return true;

            case "window.setNotesOpacity":
                var op = Math.Clamp(GetDouble(p, "opacity", 0.96), 0.4, 1.0);
                _db.SetSetting("notesOpacity", op.ToString(System.Globalization.CultureInfo.InvariantCulture));
                System.Windows.Application.Current.Dispatcher.Invoke(() => _setNotesOpacity(op));
                return true;

            case "window.openSettings":
                var tab = GetString(p, "tab");
                System.Windows.Application.Current.Dispatcher.Invoke(() => _openSettings(tab));
                return true;

            case "app.quit":
                System.Windows.Application.Current.Dispatcher.Invoke(_quitApp);
                return true;

            case "app.launcherReady":
                if (Environment.GetCommandLineArgs().Contains("--debug-startup"))
                {
                    var line = $"[{DateTimeOffset.Now:O}] Search interactive after {GetInt(p, "elapsedMs", 0)} ms of frontend initialization; cached apps={GetInt(p, "cachedApps", 0)}{Environment.NewLine}";
                    _ = Task.Run(() => { try { File.AppendAllText(Path.Combine(_db.DataDirectory, "search-startup.log"), line); } catch { } });
                }
                System.Windows.Application.Current.Dispatcher.Invoke(_onLauncherReady);
                return true;

            case "app.createShortcuts":
                {
                    bool startMenu = GetBool(p, "startMenu", true);
                    bool desktop = GetBool(p, "desktop", true);
                    var (ok, message) = CreateAppShortcuts(startMenu, desktop);
                    return new { ok, message };
                }

            // Bootstrap / Settings
            case "settings.loading":
                SettingsLoading?.Invoke(Math.Clamp(GetInt(p, "percent", 0), 0, 95), GetString(p, "stage") ?? "Loading Settings…");
                return true;

            case "settings.ready":
                SettingsReady?.Invoke();
                return true;

            case "settings.bootstrap":
                return new
                {
                    settings = _db.GetAllSettings(),
                    systemAppearance = GetWindowsAppearance(),
                    hotkeyStatus = _hotkeys.CurrentStatus,
                    overrides = _db.GetCommandOverrides(),
                    customThemes = _db.GetCustomThemes(),
                    extensionStates = _extensions.GetInstallStates(),
                    dataDir = _db.DataDirectory
                };

            case "bootstrap.get":
                return new
                {
                    settings = _db.GetAllSettings(),
                    systemAppearance = GetWindowsAppearance(),
                    hotkeyStatus = _hotkeys.CurrentStatus,
                    frecency = _db.GetFrecency(),
                    overrides = _db.GetCommandOverrides(),
                    customThemes = _db.GetCustomThemes(),
                    extensionStates = _extensions.GetInstallStates(),
                    localExtensions = _extensions.ListLocalExtensions(),
                    dataDir = _db.DataDirectory
                };

            case "settings.set":
                {
                    var key = GetString(p, "key") ?? "";
                    var val = GetString(p, "value") ?? "";
                    _db.SetSetting(key, val);

                    if (key is "launcherHotkey" or "notesHotkey" or "clipboardHotkey" or DictationService.HotkeyKey or DictationService.EnabledKey)
                        System.Windows.Application.Current.Dispatcher.Invoke(() =>
                        {
                            if (key == DictationService.EnabledKey && val == "false") DictationService.Current?.Cancel();
                            _hotkeys.ReloadAllHotkeys();
                        });
                    else if (key == "replaceStartMenu")
                        _winKey.SetEnabled(val == "true");
                    else if (key == TipsAssistantService.EnabledSettingKey)
                        TipsAssistantService.Current?.ApplyEnabled(val != "false");
                    else if (key is NotificationChatService.EnabledKey or NotificationChatService.HideBannersKey)
                        NotificationChatService.Current?.Apply();
                    else if (key is TipsAssistantService.SizeSettingKey or TipsAssistantService.PositionSettingKey)
                        TipsAssistantService.Current?.ApplyAppearance();
                    else if (key.StartsWith(Services.Activity.ActivityHub.EnabledKey, StringComparison.Ordinal) || key == "herdrEnabled")
                        Services.Activity.ActivityHub.Current?.ReconcileSoon();
                    else if (key == "replaceAltTab")
                        _winKey.SetAltTabEnabled(val == "true");
                    else if (key == "replaceSnippingTool")
                        _winKey.SetSnippingEnabled(val != "false");
                    else if (key == "keyRemaps")
                        _winKey.RestartHook();
                    else if (key == "showInTray")
                        System.Windows.Application.Current.Dispatcher.Invoke(() => _setTrayVisible(val == "true"));
                    else if (key == "notesAlwaysOnTop")
                        System.Windows.Application.Current.Dispatcher.Invoke(() => _setNotesTopmost(val == "true"));
                    else if (key == "notesOpacity" && double.TryParse(val, System.Globalization.CultureInfo.InvariantCulture, out var nOp))
                        System.Windows.Application.Current.Dispatcher.Invoke(() => _setNotesOpacity(Math.Clamp(nOp, 0.4, 1.0)));
                    else if (key == "snippetAutoExpand")
                        _snippets.ReloadSnippets();
                    else if (key == "launchAtStartup")
                        SetWindowsStartup(val == "true");
                    else if (key is "appSearchScopes" or "appDeepSearch")
                    {
                        _ = Task.Run(() =>
                        {
                            var refreshed = _apps.GetApps(true);
                            _apps.RestartWatchers();
                            _broadcastEvent("apps:changed", refreshed);
                        });
                    }
                    else if (key is "fileSearchScopes" or "fileSearchExcludedFolders")
                    {
                        _files.StartIndexing(force: true);
                    }
                    else if (key is "googleDrivePaths" or "googleDriveExcludedFolders" or "googleDriveIgnoredDrives")
                    {
                        _gdrive.StartIndexing(force: true);
                    }

                    _broadcastEvent("settings:changed", new { key, value = val, all = _db.GetAllSettings(), systemAppearance = GetWindowsAppearance() });
                    return _hotkeys.CurrentStatus;
                }

            case "tips.status":
                return TipsAssistantService.Current?.GetStatus() ?? new { enabled = false, visible = false, totalTips = 0, seenTips = 0, currentTipId = (string?)null };

            case "tips.setEnabled":
                {
                    var enabled = GetBool(p, "enabled", true);
                    var tips = TipsAssistantService.Current;
                    if (tips != null) tips.SetEnabled(enabled);
                    else _db.SetSetting(TipsAssistantService.EnabledSettingKey, enabled ? "true" : "false");
                    _broadcastEvent("settings:changed", new { key = TipsAssistantService.EnabledSettingKey, value = enabled ? "true" : "false", all = _db.GetAllSettings(), systemAppearance = GetWindowsAppearance() });
                    return TipsAssistantService.Current?.GetStatus() ?? new { enabled };
                }

            case "tips.notify":
                {
                    var title = GetString(p, "title") ?? "nLaunch";
                    var body = GetString(p, "body") ?? "";
                    return new { ok = TipsAssistantService.Current?.Notify(title, body) == true };
                }

            case "tips.setVoice":
                {
                    var on = GetBool(p, "enabled", true);
                    if (TipsAssistantService.Current != null) TipsAssistantService.Current.SetVoiceEnabled(on);
                    else _db.SetSetting(TipsAssistantService.VoiceSettingKey, on ? "true" : "false");
                    return new { ok = true };
                }

            case "tips.showNow":
                TipsAssistantService.Current?.ShowNow();
                return new { ok = TipsAssistantService.Current != null };

            // App activity (Nova celebrates when a recognized app finishes something): kind = done | needsInput | failed | multi
            case "tips.previewActivity":
                TipsAssistantService.Current?.PreviewActivity(GetString(p, "kind"));
                return new { ok = TipsAssistantService.Current?.IsEnabled == true };

            // Nova's notification chat (Windows notifications as chat bubbles)
            case "notifChat.status":
                return NotificationChatService.Current?.GetStatus() ?? new { enabled = false, access = "unavailable" };

            case "notifChat.list":
                return NotificationChatService.Current?.List(GetInt(p, "limit", 50)) ?? (object)Array.Empty<object>();

            case "notifChat.open":
                NotificationChatService.Current?.ShowHistory();
                return new { ok = NotificationChatService.Current?.IsEnabled == true };

            case "notifChat.preview":
                NotificationChatService.Current?.Preview();
                return new { ok = NotificationChatService.Current != null };

            case "notifChat.openItem":
            case "notifChat.dismiss":
                {
                    var svc = NotificationChatService.Current;
                    var id = (uint)Math.Max(0, GetInt(p, "id", 0));
                    var item = svc?.Find(id);
                    if (svc == null || item == null) return new { ok = false };
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        if (method == "notifChat.openItem") svc.Open(item); else svc.Dismiss(item);
                    });
                    return new { ok = true };
                }

            case "notifChat.clear":
                System.Windows.Application.Current.Dispatcher.Invoke(() => NotificationChatService.Current?.ClearAll());
                return new { ok = true };

            case "notifChat.unmute":
                NotificationChatService.Current?.Unmute(GetString(p, "appId") ?? "");
                return NotificationChatService.Current?.GetStatus() ?? new { ok = false };

            case "tips.activityStatus":
                return Services.Activity.ActivityHub.Current?.GetStatus() ?? new { enabled = false, sources = Array.Empty<object>() };

            case "themes.upsert":
                {
                    var theme = Deserialize<CustomThemeDto>(p);
                    if (theme != null)
                    {
                        _db.UpsertCustomTheme(theme);
                        _broadcastEvent("themes:changed", _db.GetCustomThemes());
                    }
                    return _db.GetCustomThemes();
                }

            case "overrides.upsert":
                {
                    var ov = Deserialize<CommandOverrideDto>(p);
                    if (ov != null)
                    {
                        _db.UpsertCommandOverride(ov);
                        System.Windows.Application.Current.Dispatcher.Invoke(_hotkeys.ReloadAllHotkeys);
                        _broadcastEvent("overrides:changed", _db.GetCommandOverrides());
                    }
                    return _db.GetCommandOverrides();
                }

            case "frecency.record":
                {
                    var id = GetString(p, "itemId");
                    if (!string.IsNullOrEmpty(id)) _db.RecordFrecency(id);
                    return true;
                }

            // Applications & Games
            case "apps.snapshot":
                return _apps.GetCachedApps();

            case "apps.list":
                return await Task.Run(() => _apps.GetApps(GetBool(p, "refresh", false)));

            case "games.list":
                return await Task.Run(() => _apps.DiscoverGames());

            case "apps.launch":
                {
                    var path = GetString(p, "path") ?? "";
                    var args = GetString(p, "arguments");
                    var wd = GetString(p, "workingDirectory");
                    var admin = GetBool(p, "asAdmin", false);
                    var hide = GetBool(p, "hide", true);
                    var ok = _apps.LaunchApp(path, args, wd, admin);
                    if (ok && hide) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "apps.uninstall":
                {
                    var name = GetString(p, "name") ?? "";
                    var path = GetString(p, "path") ?? "";
                    var source = GetString(p, "source") ?? "desktop";
                    System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    var (ok, message) = await Task.Run(() => _apps.UninstallApp(name, path, source));
                    if (ok)
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(2500);
                            _broadcastEvent("apps:changed", _apps.GetApps(true));
                        });
                    }
                    return new { ok, message };
                }

            case "apps.taskbarPinned":
                return await Task.Run(() => TaskbarPinService.GetPinnedAppIds(_apps.GetApps()));

            case "apps.taskbarPin":
            case "apps.taskbarUnpin":
                {
                    var pin = method == "apps.taskbarPin";
                    var name = GetString(p, "name") ?? "this app";
                    var path = GetString(p, "path") ?? "";
                    var args = GetString(p, "arguments");
                    var wd = GetString(p, "workingDirectory");
                    TaskbarPinService.PinOutcome outcome;
                    try
                    {
                        // The shell pin call can hang on some Windows builds: give up after 8s and show the manual hint.
                        outcome = await Task.Run(() => pin ? TaskbarPinService.Pin(path, args) : TaskbarPinService.Unpin(path, args))
                            .WaitAsync(TimeSpan.FromSeconds(8));
                    }
                    catch (TimeoutException) { outcome = TaskbarPinService.PinOutcome.Manual; }

                    string title, message;
                    var ok = true;
                    switch (outcome)
                    {
                        case TaskbarPinService.PinOutcome.Pinned: title = "Pinned to taskbar"; message = $"{name} is now pinned to the taskbar."; break;
                        case TaskbarPinService.PinOutcome.AlreadyPinned: title = "Already pinned"; message = $"{name} is already on the taskbar."; break;
                        case TaskbarPinService.PinOutcome.Unpinned: title = "Unpinned from taskbar"; message = $"{name} was removed from the taskbar."; break;
                        case TaskbarPinService.PinOutcome.NotPinned: title = "Not pinned"; message = $"{name} isn't pinned to the taskbar."; break;
                        default:
                            ok = false;
                            if (pin)
                            {
                                // Windows only lets the user pin: open the app so its icon is on the taskbar, then explain.
                                _apps.LaunchApp(path, args, wd);
                                title = $"Pin {name} to the taskbar";
                                message = $"Windows only lets you pin apps yourself. I opened {name}: right-click its icon on the taskbar and choose \"Pin to taskbar\".";
                            }
                            else
                            {
                                title = $"Unpin {name}";
                                message = $"Windows blocked unpinning {name} from here. Right-click its icon on the taskbar and choose \"Unpin from taskbar\".";
                            }
                            break;
                    }

                    if (!ok)
                    {
                        System.Windows.Application.Current.Dispatcher.Invoke(() =>
                        {
                            _hideLauncher();
                            if (TipsAssistantService.Current?.Notify(title, message) != true)
                            {
                                try { new RaycastPersonal.Windows.NotificationToastWindow(title, message, "info", () => { }).Show(); } catch { }
                            }
                        });
                    }
                    else if (outcome is TaskbarPinService.PinOutcome.Pinned or TaskbarPinService.PinOutcome.Unpinned)
                    {
                        TipsAssistantService.Current?.Notify(title, message);
                    }

                    var pinnedNow = outcome is TaskbarPinService.PinOutcome.Pinned or TaskbarPinService.PinOutcome.AlreadyPinned
                        || (!pin && outcome == TaskbarPinService.PinOutcome.Manual);
                    return new { ok, manual = !ok, pinned = pinnedNow, message };
                }

            // Clipboard
            case "clipboard.list":
                return _db.GetClipboardItems(GetString(p, "query"), GetString(p, "kind"), GetInt(p, "limit", 250));

            case "clipboard.copy":
                return System.Windows.Application.Current.Dispatcher.Invoke(() => _clipboard.CopyItemToClipboard(GetLong(p, "id")));

            case "clipboard.copyText":
                return System.Windows.Application.Current.Dispatcher.Invoke(() => _clipboard.CopyTextToClipboard(GetString(p, "text") ?? ""));

            case "clipboard.readText":
                return System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");

            case "clipboard.paste":
                return await await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    _clipboard.PasteItemAsync(GetLong(p, "id"), PasteHider(p)));

            case "clipboard.pasteText":
                return await await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    _clipboard.PasteTextAsync(GetString(p, "text") ?? "", PasteHider(p)));

            case "clipboard.pasteSequential":
                return await await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    _clipboard.PasteSequentialAsync(_hideLauncher));

            case "clipboard.resetSequence":
                _clipboard.ResetPasteSequence();
                return true;

            case "clipboard.togglePin":
                _db.ToggleClipboardPin(GetLong(p, "id"));
                return true;

            case "clipboard.delete":
                _db.DeleteClipboardItem(GetLong(p, "id"));
                return true;

            case "clipboard.clear":
                _db.ClearClipboardHistory(GetBool(p, "includePinned", false));
                return true;

            // Snippets
            case "snippets.list":
                return _db.GetSnippets();

            case "snippets.upsert":
                {
                    var dto = Deserialize<SnippetDto>(p) ?? throw new InvalidOperationException("Invalid snippet");
                    var id = _db.UpsertSnippet(dto);
                    _snippets.ReloadSnippets();
                    return id;
                }

            case "snippets.delete":
                _db.DeleteSnippet(GetLong(p, "id"));
                _snippets.ReloadSnippets();
                return true;

            case "snippets.resolve":
                {
                    var content = GetString(p, "content") ?? "";
                    var (text, _) = System.Windows.Application.Current.Dispatcher.Invoke(() => SnippetExpansionService.ResolvePlaceholders(content));
                    return text;
                }

            // Quicklinks
            case "quicklinks.list":
                return _db.GetQuicklinks();

            case "quicklinks.upsert":
                return _db.UpsertQuicklink(Deserialize<QuicklinkDto>(p) ?? throw new InvalidOperationException("Invalid quicklink"));

            case "quicklinks.delete":
                _db.DeleteQuicklink(GetLong(p, "id"));
                return true;

            case "quicklinks.open":
                {
                    var url = GetString(p, "url") ?? "";
                    var openWith = GetString(p, "openWith");
                    if (url.Contains("{clipboard}", StringComparison.Ordinal))
                    {
                        var clip = System.Windows.Application.Current.Dispatcher.Invoke(() =>
                            System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");
                        url = url.Replace("{clipboard}", Uri.EscapeDataString(clip));
                    }
                    var ok = _apps.LaunchApp(string.IsNullOrWhiteSpace(openWith) ? url : openWith!, string.IsNullOrWhiteSpace(openWith) ? null : url);
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            // Notes
            case "notes.list":
                return _db.GetNotes();

            case "notes.upsert":
                {
                    var note = Deserialize<NoteDto>(p) ?? throw new InvalidOperationException("Invalid note");
                    var saved = _db.UpsertNote(note);
                    _broadcastEvent("notes:changed", _db.GetNotes());
                    return saved;
                }

            case "notes.delete":
                _db.DeleteNote(GetLong(p, "id"));
                _broadcastEvent("notes:changed", _db.GetNotes());
                return true;

            // File Search
            case "files.search":
                return await Task.Run(() => _files.Search(GetString(p, "query") ?? "", GetInt(p, "limit", 60)));

            case "files.indexStatus":
                return _files.GetIndexStatus();

            case "files.reindex":
                _files.StartIndexing(force: true);
                return _files.GetIndexStatus();

            case "files.resetScopes":
                {
                    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    var scopes = Directory.Exists(home) ? new[] { home } : Array.Empty<string>();
                    var val = JsonSerializer.Serialize(scopes);
                    _db.SetSetting("fileSearchScopes", val);
                    _files.StartIndexing(force: true);
                    _broadcastEvent("settings:changed", new { key = "fileSearchScopes", value = val, all = _db.GetAllSettings(), systemAppearance = GetWindowsAppearance() });
                    return scopes;
                }

            case "files.pickFolder":
                return System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    var dlg = new Microsoft.Win32.OpenFolderDialog
                    {
                        Title = GetString(p, "title") ?? "Select Folder to Ignore from Indexing",
                        Multiselect = false
                    };
                    return dlg.ShowDialog() == true ? dlg.FolderName : null;
                });

            case "files.ignoreFolder":
                {
                    var (ok, message, excluded) = _files.IgnoreFolder(GetString(p, "path") ?? "");
                    _broadcastEvent("settings:changed", new
                    {
                        key = "fileSearchExcludedFolders",
                        value = _db.GetSetting("fileSearchExcludedFolders") ?? "[]",
                        all = _db.GetAllSettings(),
                        systemAppearance = GetWindowsAppearance()
                    });
                    return new { ok, message, excluded };
                }

            case "files.preview":
                return await Task.Run(() => _files.GetPreview(GetString(p, "path") ?? ""));

            case "files.open":
                {
                    var ok = _files.OpenPath(GetString(p, "path") ?? "");
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "files.reveal":
                {
                    var ok = _files.RevealInExplorer(GetString(p, "path") ?? "");
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "files.terminal":
                {
                    var ok = _files.OpenInTerminal(GetString(p, "path") ?? "");
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            // Window Management
            case "wm.execute":
                {
                    var layout = GetString(p, "layout") ?? "";
                    var hwndVal = GetLong(p, "hwnd");
                    nint? overrideHwnd = hwndVal > 0 ? new nint(hwndVal) : null;
                    return System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        _hideLauncher();
                        return _windowManager.ExecuteLayout(layout, overrideHwnd);
                    });
                }

            case "wm.listWindows":
                {
                    var mainHwnd = System.Windows.Application.Current.Dispatcher.Invoke(_getMainHandle);
                    return await Task.Run(() => _windowManager.ListOpenWindowsDetailed(_apps, mainHwnd));
                }

            case "wm.focusWindow":
                {
                    var hwndVal = GetLong(p, "hwnd");
                    if (hwndVal <= 0) return false;
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        _hideLauncher();
                        Win32Native.ForceForeground(new nint(hwndVal));
                    });
                    return true;
                }

            case "wm.closeWindow":
                return _windowManager.CloseWindow(new nint(GetLong(p, "hwnd")));

            case "wm.minimizeWindow":
                return _windowManager.MinimizeWindow(new nint(GetLong(p, "hwnd")));

            case "wm.toggleTopmost":
                {
                    var hwndVal = GetLong(p, "hwnd");
                    var target = hwndVal > 0 ? new nint(hwndVal) : _windowManager.LastTargetWindow;
                    return _windowManager.ToggleAlwaysOnTop(target);
                }

            // System & Processes
            case "system.execute":
                {
                    var action = GetString(p, "action") ?? "";
                    var arg = GetString(p, "argument");
                    if ((_db.GetSetting("confirmDestructive") ?? "true") == "true" &&
                        action is "shutdown" or "restart" or "sign-out" or "empty-trash")
                    {
                        var label = action switch
                        {
                            "shutdown" => "Shut down computer now?",
                            "restart" => "Restart computer now?",
                            "sign-out" => "Sign out of Windows now?",
                            _ => "Permanently empty the Recycle Bin?"
                        };
                        var confirm = System.Windows.Application.Current.Dispatcher.Invoke(() =>
                            System.Windows.MessageBox.Show(
                                label,
                                "Confirm Action",
                                System.Windows.MessageBoxButton.YesNo,
                                System.Windows.MessageBoxImage.Warning));
                        if (confirm != System.Windows.MessageBoxResult.Yes)
                            return new { ok = false, message = "Cancelled" };
                    }
                    var (ok, msg) = await Task.Run(() => _system.Execute(action, arg));
                    if (ok && GetBool(p, "hide", true) && action != "my-ip")
                        System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message = msg };
                }

            case "system.processes":
                return await Task.Run(() => _system.GetProcesses());

            case "system.killProcess":
                return _system.KillProcess(GetInt(p, "pid", 0));

            // AppControl Extension
            case "appcontrol.snapshot":
                return await Task.Run(() => _appControl.GetSnapshot());

            case "appcontrol.events":
                return await Task.Run(() => _appControl.GetEvents());

            case "appcontrol.rules":
                return await Task.Run(() => _appControl.GetRules());

            case "appcontrol.startup":
                return await Task.Run(() => _appControl.GetStartupApps());

            case "appcontrol.suspend":
                {
                    var (ok, message) = await Task.Run(() => _appControl.SuspendOrResume(GetIntArray(p, "pids"), true));
                    return new { ok, message };
                }

            case "appcontrol.resume":
                {
                    var (ok, message) = await Task.Run(() => _appControl.SuspendOrResume(GetIntArray(p, "pids"), false));
                    return new { ok, message };
                }

            case "appcontrol.setPriority":
                {
                    var prio = GetString(p, "priority") ?? "Normal";
                    var (ok, message) = await Task.Run(() => _appControl.SetPriority(GetIntArray(p, "pids"), prio));
                    return new { ok, message };
                }

            case "appcontrol.setEcoMode":
                {
                    var enable = GetBool(p, "enable", true);
                    var (ok, message) = await Task.Run(() => _appControl.SetEfficiencyMode(GetIntArray(p, "pids"), enable));
                    return new { ok, message };
                }

            case "appcontrol.setFirewallBlock":
                {
                    var name = GetString(p, "name") ?? "";
                    var exePath = GetString(p, "executablePath") ?? "";
                    var block = GetBool(p, "block", true);
                    var (ok, message) = await Task.Run(() => _appControl.SetFirewallBlock(name, exePath, block));
                    return new { ok, message };
                }

            case "appcontrol.kill":
                return await Task.Run(() => _appControl.KillApp(GetIntArray(p, "pids")));

            case "appcontrol.removeStartup":
                {
                    var loc = GetString(p, "location") ?? "HKCU";
                    var name = GetString(p, "name") ?? "";
                    var (ok, message) = await Task.Run(() => _appControl.RemoveStartupApp(loc, name));
                    return new { ok, message };
                }

            case "dictionary.define":
                return await _system.DefineWordAsync(GetString(p, "word") ?? "");

            // Scripts
            case "scripts.list":
                return await Task.Run(() => _scripts.ListScripts());

            case "scripts.run":
                {
                    var path = GetString(p, "path") ?? "";
                    List<string>? args = null;
                    if (p.HasValue && p.Value.TryGetProperty("args", out var argsEl) && argsEl.ValueKind == JsonValueKind.Array)
                        args = argsEl.EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                    return await _scripts.RunScriptAsync(path, args);
                }

            case "scripts.openFolder":
                return _files.RevealInExplorer(_db.ScriptsDirectory);

            // Color Picker & History
            case "color.pick":
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    await Task.Delay(120);
                    var picked = await _colorPicker.PickColorAsync();
                    System.Windows.Application.Current.Dispatcher.Invoke(_showLauncher);
                    return picked;
                }

            case "color.history":
                return _db.GetColorHistory();

            // Calculator History
            case "calc.history":
                return _db.GetCalculatorHistory();

            case "calc.addHistory":
                _db.AddCalculatorHistory(GetString(p, "expression") ?? "", GetString(p, "result") ?? "", GetString(p, "kind") ?? "math");
                return true;

            case "calc.currencyRates":
                {
                    var res = await GetCurrencyRatesAsync(GetBool(p, "force", false));
                    _broadcastEvent("currency:ratesUpdated", res);
                    return res;
                }

            // Gemini Desktop Popup
            case "gemini.status":
                return await Task.Run(() => _gemini.GetStatus());

            case "gemini.ask":
                {
                    bool? autoSubmitOverride = null;
                    if (p.HasValue && p.Value.TryGetProperty("autoSubmit", out var asEl) &&
                        (asEl.ValueKind == JsonValueKind.True || asEl.ValueKind == JsonValueKind.False))
                    {
                        autoSubmitOverride = asEl.GetBoolean();
                    }
                    var (ok, message) = await _gemini.AskAsync(GetString(p, "prompt"), autoSubmitOverride, _hideLauncher);
                    return new { ok, message };
                }

            // Local dictation (Whisper)
            case "dictation.status":
                return DictationService.Current?.GetStatus();

            case "dictation.toggle":
                {
                    var dict = DictationService.Current;
                    if (dict == null) return new { ok = false, message = "Dictation isn't available" };
                    if (GetBool(p, "fromLauncher"))
                    {
                        System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => dict.StartFromLauncherAsync()).Task.Unwrap();
                    }
                    else
                    {
                        System.Windows.Application.Current.Dispatcher.Invoke(() => dict.Toggle());
                    }
                    return new { ok = true, message = "" };
                }

            case "dictation.cancel":
                System.Windows.Application.Current.Dispatcher.Invoke(() => DictationService.Current?.Cancel());
                return new { ok = true };

            case "dictation.models":
                return DictationService.Current?.GetModels() ?? new List<object>();

            case "dictation.microphones":
                return await Task.Run(() => DictationService.Current?.GetMicrophones() ?? new List<object>());

            case "dictation.downloadModel":
                {
                    var dict = DictationService.Current;
                    if (dict == null) return new { ok = false, message = "Dictation isn't available" };
                    var id = GetString(p, "id") ?? DictationService.DefaultModel;
                    // Runs in the background; progress arrives as dictation:modelProgress events.
                    _ = Task.Run(() => dict.DownloadModelAsync(id));
                    return new { ok = true, message = "Downloading…" };
                }

            case "dictation.cancelDownload":
                return new { ok = DictationService.Current?.CancelDownload(GetString(p, "id") ?? "") ?? false };

            case "dictation.deleteModel":
                {
                    var dict = DictationService.Current;
                    if (dict == null) return new { ok = false, message = "Dictation isn't available" };
                    var (ok, message) = await dict.DeleteModelAsync(GetString(p, "id") ?? "");
                    return new { ok, message };
                }

            case "dictation.openModelsFolder":
                {
                    var dict = DictationService.Current;
                    if (dict == null) return false;
                    System.IO.Directory.CreateDirectory(dict.ModelsDirectory);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dict.ModelsDirectory, UseShellExecute = true });
                    return true;
                }

            // Add-ons (AddonService.cs): catalog, enable, install, replace a Windows shortcut, open
            case "addons.list":
                return await Task.Run(() => AddonService.Current?.List() ?? Array.Empty<object>());

            case "addons.setEnabled":
                {
                    if (AddonService.Current == null) return new { ok = false, message = "Add-ons aren't ready yet" };
                    var (ok, message) = await AddonService.Current.SetEnabledAsync(GetString(p, "id") ?? "", GetBool(p, "enabled", true));
                    return new { ok, message };
                }

            case "addons.setReplace":
                {
                    if (AddonService.Current == null) return new { ok = false, message = "Add-ons aren't ready yet" };
                    var (ok, message) = await AddonService.Current.SetReplaceAsync(GetString(p, "id") ?? "", GetBool(p, "on", true));
                    return new { ok, message };
                }

            case "addons.install":
                {
                    if (AddonService.Current == null) return new { ok = false, message = "Add-ons aren't ready yet" };
                    var (ok, message) = await AddonService.Current.InstallAsync(GetString(p, "id") ?? "");
                    return new { ok, message };
                }

            case "addons.uninstall":
                {
                    if (AddonService.Current == null) return new { ok = false, message = "Add-ons aren't ready yet" };
                    var (ok, message) = await AddonService.Current.UninstallAsync(GetString(p, "id") ?? "");
                    return new { ok, message };
                }

            case "addons.open":
                {
                    if (AddonService.Current == null) return new { ok = false, message = "Add-ons aren't ready yet" };
                    var id = GetString(p, "id") ?? "";
                    if (AddonService.Get(id)?.Kind is "companion" or "external") _hideLauncher();
                    var (ok, message) = AddonService.Current.Open(id);
                    return new { ok, message };
                }

            case "addons.hide":
                AddonService.Current?.HideWindow?.Invoke(GetString(p, "id") ?? "");
                return true;

            // Keep Awake add-on (KeepAwakeService.cs)
            case "keepAwake.status":
                return KeepAwakeService.Current?.GetStatus() ?? new { active = false, mode = "off", description = "Keep Awake isn't ready yet" };

            case "keepAwake.start":
                {
                    var ka = KeepAwakeService.Current;
                    if (ka == null) return new { ok = false, message = "Keep Awake isn't ready yet" };
                    if (AddonService.Current != null && !AddonService.Current.IsEnabled(KeepAwakeService.AddonId))
                        await AddonService.Current.SetEnabledAsync(KeepAwakeService.AddonId, true);
                    bool? display = p.HasValue && p.Value.TryGetProperty("keepDisplay", out var kd) && kd.ValueKind is JsonValueKind.True or JsonValueKind.False ? kd.GetBoolean() : null;
                    var (ok, message) = ka.Start(GetInt(p, "minutes", 0), GetString(p, "app"), display);
                    return new { ok, message };
                }

            case "keepAwake.stop":
                {
                    var ka = KeepAwakeService.Current;
                    if (ka == null) return new { ok = false, message = "Keep Awake isn't ready yet" };
                    var (ok, message) = ka.Stop();
                    return new { ok, message };
                }

            case "keepAwake.setDisplay":
                KeepAwakeService.Current?.SetKeepDisplay(GetBool(p, "on", false));
                return true;

            // Task Manager add-on window (TaskManagerService.cs)
            case "taskmgr.snapshot":
                return await Task.Run(() => TaskManagerService.Current.GetSnapshot());

            case "taskmgr.endTask":
                {
                    var (ok, message) = await Task.Run(() => TaskManagerService.Current.EndTask(GetInt(p, "pid", 0), GetBool(p, "tree", false)));
                    return new { ok, message };
                }

            case "taskmgr.openLocation":
                {
                    var (ok, message) = TaskManagerService.Current.OpenLocation(GetInt(p, "pid", 0));
                    return new { ok, message };
                }

            case "taskmgr.openWindows":
                {
                    var (ok, message) = TaskManagerService.OpenWindowsTaskManager();
                    return new { ok, message };
                }

            // Downloads Stack (default companion app, DownloadsStackService.cs)
            case "downloadsStack.status":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    if (GetBool(p, "checkUpdate")) await ds.CheckForUpdateAsync(auto: false);
                    var active = _hotkeys.CurrentStatus.ActiveLauncherHotkey;
                    return await Task.Run(() => ds.GetStatus(new[] { ("Launcher hotkey (active)", active ?? "") }));
                }

            case "downloadsStack.install":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    var (ok, message) = await ds.InstallOrUpdateAsync(userInitiated: true);
                    return new { ok, message };
                }

            case "downloadsStack.checkUpdate":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    var (ok, message) = await ds.CheckForUpdateAsync(auto: false);
                    return new { ok, message };
                }

            case "downloadsStack.uninstall":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    var (ok, message) = await Task.Run(() => ds.Uninstall());
                    return new { ok, message };
                }

            case "downloadsStack.open":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    _hideLauncher();
                    var (ok, message) = ds.Toggle();
                    return new { ok, message };
                }

            case "downloadsStack.pin":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcastEvent);
                    _hideLauncher();
                    var (ok, pinned, message) = await Task.Run(() => ds.PinFlow());
                    return new { ok, pinned, manual = !ok, message };
                }

            // Herdr (terminal workspaces for AI coding agents)
            case "herdr.status":
                return await Task.Run(() => Herdr.GetStatus());

            case "herdr.list":
                return await Herdr.ListAsync(GetBool(p, "force"));

            case "herdr.open":
                {
                    var (ok, message) = await Herdr.OpenAsync(_hideLauncher);
                    return new { ok, message };
                }

            case "herdr.selectSpace":
                {
                    var (ok, message) = await Herdr.SelectSpaceAsync(GetString(p, "id") ?? "", _hideLauncher);
                    return new { ok, message };
                }

            case "herdr.focusAgent":
                {
                    var (ok, message) = await Herdr.FocusAgentAsync(GetString(p, "terminal") ?? "", _hideLauncher);
                    return new { ok, message };
                }

            case "herdr.prompt":
                {
                    var (ok, message) = await Herdr.SendPromptAsync(GetString(p, "terminal") ?? "", GetString(p, "text") ?? "");
                    return new { ok, message };
                }

            case "herdr.newSpace":
                {
                    var agent = (GetString(p, "agent") ?? _db.GetSetting("herdrDefaultAgent") ?? "claude").Trim().ToLowerInvariant();
                    var (ok, message) = await Herdr.NewSpaceAsync(GetString(p, "name"), GetString(p, "folder"), agent, GetString(p, "task"), _hideLauncher);
                    return new { ok, message };
                }

            case "gemini.pickExe":
                return System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = "Select Gemini Desktop Executable",
                        Filter = "Executable (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
                        CheckFileExists = true
                    };
                    return dlg.ShowDialog() == true ? dlg.FileName : null;
                });

            // Focus Timer
            case "focus.sessions":
                return _db.GetFocusSessions();

            case "focus.addSession":
                _db.AddFocusSession(GetString(p, "label") ?? "Focus", GetInt(p, "durationMinutes", 25), GetBool(p, "completed", true));
                return _db.GetFocusSessions();

            // Backup & Data folder
            case "data.openFolder":
                return _files.OpenPath(_db.DataDirectory);

            case "data.exportBackup":
                return _db.ExportBackupJson();

            case "data.importBackup":
                _db.ImportBackupJson(GetString(p, "json") ?? "{}");
                System.Windows.Application.Current.Dispatcher.Invoke(_hotkeys.ReloadAllHotkeys);
                _snippets.ReloadSnippets();
                _broadcastEvent("settings:changed", new { all = _db.GetAllSettings() });
                return true;

            // Extension System & Store
            case "extensions.list":
                return new
                {
                    states = _extensions.GetInstallStates(),
                    local = _extensions.ListLocalExtensions(),
                    directory = _extensions.ExtensionsDirectory
                };

            case "extensions.setInstalled":
                {
                    var id = GetString(p, "id") ?? "";
                    var inst = GetBool(p, "installed", true);
                    if (!string.IsNullOrWhiteSpace(id))
                        _extensions.SetInstalled(id, inst);
                    var states = _extensions.GetInstallStates();
                    _broadcastEvent("extensions:changed", new { states, local = _extensions.ListLocalExtensions() });
                    return states;
                }

            case "extensions.createSample":
                {
                    var template = GetString(p, "template");
                    var openFolder = GetBool(p, "openFolder", true);
                    var dir = _extensions.CreateSampleExtension(template);
                    if (openFolder) _files.OpenPath(dir);
                    var states = _extensions.GetInstallStates();
                    var local = _extensions.ListLocalExtensions();
                    _broadcastEvent("extensions:changed", new { states, local });
                    return new { dir, states, local };
                }

            case "extensions.installFromUrl":
                {
                    var url = GetString(p, "url") ?? "";
                    var (ok, message, ext) = await _extensions.InstallFromUrlAsync(url);
                    var states = _extensions.GetInstallStates();
                    var local = _extensions.ListLocalExtensions();
                    if (ok) _broadcastEvent("extensions:changed", new { states, local });
                    return new { ok, message, extension = ext, states, local };
                }

            case "extensions.deleteLocal":
                {
                    var id = GetString(p, "id") ?? "";
                    var ok = _extensions.DeleteLocalExtension(id);
                    var states = _extensions.GetInstallStates();
                    var local = _extensions.ListLocalExtensions();
                    if (ok) _broadcastEvent("extensions:changed", new { states, local });
                    return new { ok, states, local };
                }

            case "extensions.openFolder":
                return _files.OpenPath(_extensions.ExtensionsDirectory);

            case "extensions.runCustom":
                {
                    var folder = GetString(p, "folderPath") ?? "";
                    var cmd = Deserialize<CustomExtensionCommandDto>(p?.TryGetProperty("command", out var cEl) == true ? cEl : null);
                    var arg = GetString(p, "argument");
                    if (cmd == null) throw new InvalidOperationException("Invalid custom command");
                    string clip = "";
                    try
                    {
                        clip = System.Windows.Application.Current.Dispatcher.Invoke(() =>
                            System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");
                    }
                    catch { }
                    return await _extensions.RunCustomCommandAsync(folder, cmd, arg, clip);
                }

            // Network & Ports Inspector
            case "network.overview":
                return await Task.Run(() =>
                {
                    var (ports, interfaces) = NetworkAndServicesHelper.GetNetworkOverview();
                    return new { ports, interfaces };
                });

            case "network.publicIp":
                return await NetworkAndServicesHelper.GetPublicIpAsync();

            // Windows Services Manager
            case "services.list":
                return await NetworkAndServicesHelper.ListWindowsServicesAsync();

            case "services.control":
                {
                    var name = GetString(p, "name") ?? "";
                    var action = GetString(p, "action") ?? "";
                    var (ok, message) = await Task.Run(() => NetworkAndServicesHelper.ControlWindowsService(name, action));
                    return new { ok, message };
                }

            case "extensions.saveCustom":
                {
                    var ext = Deserialize<CustomExtensionDto>(p);
                    if (ext == null) return new { ok = false, message = "Invalid plugin payload" };
                    var (ok, message, saved) = _extensions.SaveCustomExtension(ext);
                    var states = _extensions.GetInstallStates();
                    var local = _extensions.ListLocalExtensions();
                    if (ok) _broadcastEvent("extensions:changed", new { states, local });
                    return new { ok, message, extension = saved, states, local };
                }

            case "projects.list":
                return await Task.Run(() => PowerFeaturesHelper.DiscoverProjects());

            case "projects.open":
                {
                    var path = GetString(p, "path") ?? "";
                    var editor = GetString(p, "editor") ?? "code";
                    var ok = PowerFeaturesHelper.OpenProject(path, editor);
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "system.dashboard":
                return await Task.Run(() => PowerFeaturesHelper.GetSystemDashboard());

            case "media.control":
                return PowerFeaturesHelper.SendMediaKey(GetString(p, "action") ?? "play-pause");

            case "shell.openCmd":
                {
                    var start = PowerFeaturesHelper.CommandPromptStartInfo(GetString(p, "command") ?? "");
                    using var process = System.Diagnostics.Process.Start(start);
                    if (process == null) return false;
                    System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return true;
                }

            case "shell.run":
                return await PowerFeaturesHelper.RunQuickShellAsync(GetString(p, "command") ?? "");

            // Docker & WSL Manager
            case "docker.list":
                {
                    var (containers, error) = await DevOpsHelper.ListDockerContainersAsync();
                    var distros = await DevOpsHelper.ListWslDistrosAsync();
                    return new { containers, error, distros };
                }

            case "docker.control":
                {
                    var id = GetString(p, "id") ?? "";
                    var action = GetString(p, "action") ?? "";
                    var (ok, message) = await DevOpsHelper.ControlDockerContainerAsync(id, action);
                    if (ok && action == "shell") System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            case "wsl.control":
                {
                    var name = GetString(p, "name") ?? "";
                    var action = GetString(p, "action") ?? "open";
                    var ok = await Task.Run(() => DevOpsHelper.ControlWsl(name, action));
                    if (ok && action == "open") System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            // Password managers (Bitwarden CLI / KeePassXC CLI)
            case "passwords.status":
                return await Passwords.GetStatusAsync();

            case "passwords.unlock":
                {
                    var (ok, message) = await Passwords.UnlockAsync(GetString(p, "provider") ?? "", GetString(p, "password") ?? "");
                    return new { ok, message };
                }

            case "passwords.unlockAndCopy":
                {
                    var (ok, message) = await Passwords.UnlockAndCopyAsync(GetString(p, "id") ?? "", GetString(p, "field") ?? "password", GetString(p, "password") ?? "");
                    return new { ok, message };
                }

            case "passwords.clearIndex":
                Passwords.ClearIndex();
                return true;

            case "passwords.useSession":
                {
                    var (ok, message) = await Passwords.UseSessionKeyAsync(GetString(p, "session") ?? "");
                    return new { ok, message };
                }

            case "passwords.bwLogin":
                {
                    var (ok, message, next) = await Passwords.LoginAsync(
                        GetString(p, "server") ?? "", GetString(p, "email") ?? "", GetString(p, "password") ?? "",
                        GetString(p, "code"), GetInt(p, "method", 0), GetString(p, "clientId"), GetString(p, "clientSecret"));
                    return new { ok, message, next };
                }

            case "passwords.lock":
                {
                    var provider = GetString(p, "provider");
                    if (string.IsNullOrEmpty(provider)) Passwords.LockAll(); else Passwords.Lock(provider);
                    return true;
                }

            // Required external tools (detect + install from inside nLaunch)
            case "tools.list":
                {
                    List<string>? ids = null;
                    if (p.HasValue && p.Value.ValueKind == System.Text.Json.JsonValueKind.Object &&
                        p.Value.TryGetProperty("ids", out var idsEl) && idsEl.ValueKind == System.Text.Json.JsonValueKind.Array)
                        ids = idsEl.EnumerateArray().Select(e => e.GetString() ?? "").Where(x => x.Length > 0).ToList();
                    return await Task.Run(() => Tools.List(ids));
                }

            case "tools.install":
                return await Tools.InstallAsync(GetString(p, "id") ?? "", _broadcastEvent);

            case "passwords.rootSearch":
                {
                    var (unlocked, items) = Passwords.RootSearch(GetString(p, "query") ?? "");
                    return new { unlocked, items };
                }

            case "passwords.search":
                return Passwords.Search(GetString(p, "query") ?? "");

            case "passwords.reveal":
                return await Passwords.GetFieldAsync(GetString(p, "id") ?? "", GetString(p, "field") ?? "password");

            case "passwords.copy":
                {
                    var (ok, message) = await Passwords.CopyFieldAsync(GetString(p, "id") ?? "", GetString(p, "field") ?? "password");
                    return new { ok, message };
                }

            case "passwords.sync":
                {
                    var (ok, message) = await Passwords.SyncBitwardenAsync();
                    return new { ok, message };
                }

            case "passwords.login":
                {
                    var ok = Passwords.OpenBitwardenLogin();
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "passwords.installCli":
                {
                    var id = GetString(p, "provider") == "keepass" ? "KeePassXCTeam.KeePassXC" : "Bitwarden.CLI";
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = $"/k winget install --id {id} --exact --accept-source-agreements --accept-package-agreements && echo. && echo Done. Return to nLaunch and press Refresh.",
                            UseShellExecute = true
                        });
                        System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                        return true;
                    }
                    catch { return false; }
                }

            case "passwords.pickDatabase":
                return System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    var keyFile = GetBool(p, "keyFile", false);
                    var dlg = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = keyFile ? "Select KeePass Key File" : "Select KeePass Database",
                        Filter = keyFile ? "Key files (*.key;*.keyx)|*.key;*.keyx|All files (*.*)|*.*" : "KeePass database (*.kdbx)|*.kdbx|All files (*.*)|*.*",
                        CheckFileExists = true
                    };
                    if (dlg.ShowDialog() != true) return null;
                    _db.SetSetting(keyFile ? "keepassKeyFile" : "keepassDbPath", dlg.FileName);
                    Passwords.Lock("keepass");
                    return dlg.FileName;
                });

            // WSL Distros (WslHelper.cs)
            case "wsl.overview":
                return await WslHelper.GetOverviewAsync();

            case "wsl.list":
                return await WslHelper.ListDistrosAsync();

            case "wsl.action":
                {
                    var action = GetString(p, "action") ?? "open";
                    var (ok, message) = await WslHelper.RunActionAsync(GetString(p, "name") ?? "", action);
                    if (ok && action is "open" or "explorer" or "vscode") System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            // AI coding CLIs in a folder (AiCliLauncher.cs)
            case "ai.cliStatus":
                return await Task.Run(() => AiCliLauncher.Detect(GetBool(p, "refresh")));

            case "ai.openCliInFolder":
                {
                    var (ok, message) = await Task.Run(() => AiCliLauncher.OpenCliInFolder(GetString(p, "cli") ?? "", GetString(p, "folder") ?? ""));
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            // Smart answers in root search (SmartAnswerService.cs)
            case "smart.weather":
                return await SmartAnswerService.WeatherAsync(GetStringList(p, "names", "city"), GetString(p, "lang") ?? "en");

            case "smart.geocode":
                return await SmartAnswerService.GeocodeForBridgeAsync(GetStringList(p, "names", "name"), GetString(p, "lang") ?? "en");

            case "smart.ask":
                return await SmartAnswerService.AskAsync(
                    GetString(p, "cli") ?? "claude",
                    GetString(p, "prompt") ?? "",
                    GetString(p, "requestId") ?? "",
                    GetInt(p, "timeoutSeconds", 60));

            case "smart.cancel":
                return SmartAnswerService.Cancel(GetString(p, "requestId") ?? "");

            case "smart.continueInTerminal":
                {
                    var (ok, message) = await Task.Run(() => SmartAnswerService.ContinueInTerminal(GetString(p, "cli") ?? "claude"));
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            // SSH Quick Connect
            case "ssh.list":
                return await Task.Run(() => DevOpsHelper.ListSshHosts());

            case "ssh.connect":
                {
                    var alias = GetString(p, "alias") ?? "";
                    var ok = DevOpsHelper.ConnectSsh(alias);
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "ssh.openConfig":
                {
                    var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
                    Directory.CreateDirectory(sshDir);
                    var cfg = Path.Combine(sshDir, "config");
                    if (!File.Exists(cfg)) File.WriteAllText(cfg, "# SSH Config — Add Host entries here\n# Host my-server\n#   HostName 192.168.1.10\n#   User root\n");
                    return _files.OpenPath(cfg);
                }

            // Environment Variables & PATH Explorer
            case "env.list":
                return await Task.Run(() => DevOpsHelper.ListEnvironmentVariables());

            // Google Chrome Extension
            case "chrome.search":
                return await Task.Run(() => _chrome.Search(GetString(p, "query") ?? "", GetString(p, "kind") ?? "all", GetInt(p, "limit", 150)));

            case "chrome.open":
                {
                    var ok = _chrome.OpenInChrome(GetString(p, "url") ?? "");
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "chrome.focusTab":
                {
                    var hwnd = GetLong(p, "windowHandle");
                    var tabIdx = GetInt(p, "tabIndex", -1);
                    var title = GetString(p, "title") ?? "";
                    var ok = await Task.Run(() => _chrome.FocusTab(hwnd, tabIdx, title));
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "chrome.closeTab":
                return await Task.Run(() => _chrome.CloseTab(GetLong(p, "windowHandle"), GetInt(p, "tabIndex", -1), GetString(p, "title") ?? ""));

            case "chrome.newTab":
                {
                    var ok = _chrome.OpenNewTab();
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            case "chrome.readPage":
                return await Task.Run(() => _chrome.ReadPageContent(GetLong(p, "windowHandle"), GetString(p, "url")));

            case "chrome.openIncognito":
                {
                    var ok = _chrome.OpenInChromeIncognito(GetString(p, "url") ?? "");
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return ok;
                }

            // Google Search Suggestions & Translate
            case "google.suggest":
                return await _system.GoogleSuggestAsync(GetString(p, "query") ?? "");

            case "translate.run":
                return await _system.TranslateAsync(GetString(p, "text") ?? "", GetString(p, "sourceLang") ?? "auto", GetString(p, "targetLang") ?? "es");

            // Screen Capture
            case "capture.fullScreen":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                await Task.Delay(160);
                return System.Windows.Application.Current.Dispatcher.Invoke(() => _capture.CaptureFullScreen());

            case "capture.activeWindow":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                await Task.Delay(160);
                return System.Windows.Application.Current.Dispatcher.Invoke(() => _capture.CaptureActiveWindow());

            case "capture.area":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                await Task.Delay(160);
                return await _capture.CaptureAreaAsync(false);

            case "capture.ocrArea":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                await Task.Delay(160);
                return await _capture.CaptureAreaAsync(true);

            case "capture.ocrImage":
                {
                    var imgPath = GetString(p, "path") ?? "";
                    var text = await ScreenCaptureService.ExtractOcrTextAsync(imgPath);
                    if (!string.IsNullOrWhiteSpace(text))
                        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Clipboard.SetText(text));
                    return text;
                }

            case "capture.copyImage":
                return _capture.CopyImageToClipboard(GetString(p, "path") ?? "");

            case "capture.annotate":
                System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                return _capture.OpenAnnotator(GetString(p, "path") ?? "");

            case "capture.delete":
                return _capture.DeleteCapture(GetString(p, "path") ?? "");

            case "capture.list":
                return await Task.Run(() => _capture.ListCaptures());

            // Tray status (e.g. Pomodoro live countdown)
            case "tray.setStatus":
                {
                    var status = GetString(p, "status") ?? "nLaunch";
                    System.Windows.Application.Current.Dispatcher.Invoke(() => _setTrayStatus(status));
                    return true;
                }

            // GitHub Updates
            case "update.check":
                return await _update.CheckForUpdatesAsync();

            case "update.status":
                return _update.LastCheck ?? new UpdateCheckDto
                {
                    CurrentVersion = _update.CurrentVersion,
                    IsSelfContained = _update.IsSelfContained,
                    ReleaseUrl = UpdateService.ReleasesUrl
                };

            case "update.install":
                {
                    var (ok, message) = await _update.DownloadAndInstallAsync(
                        () => System.Windows.Application.Current.Dispatcher.BeginInvoke(_quitApp),
                        _broadcastEvent);
                    return new { ok, message };
                }

            case "update.openReleases":
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = UpdateService.ReleasesUrl,
                        UseShellExecute = true
                    });
                    return true;
                }
                catch
                {
                    return false;
                }

            // Package Manager (Winget & Chocolatey)
            case "packages.status":
                return _packages.GetStatus();

            case "packages.search":
                return await _packages.SearchAsync(
                    GetString(p, "query") ?? "",
                    GetString(p, "source") ?? "all",
                    GetInt(p, "limit", 24));

            case "packages.install":
                {
                    var mgr = GetString(p, "manager") ?? "winget";
                    var id = GetString(p, "id") ?? "";
                    var name = GetString(p, "name");
                    var asAdmin = GetBool(p, "asAdmin", false);
                    var (ok, message) = _packages.InstallPackage(mgr, id, name, asAdmin);
                    if (ok)
                    {
                        System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(5000);
                            _broadcastEvent("apps:changed", _apps.GetApps(true));
                        });
                    }
                    return new { ok, message };
                }

            case "packages.upgrade":
                {
                    var mgr = GetString(p, "manager") ?? "winget";
                    var id = GetString(p, "id") ?? "";
                    var (ok, message) = _packages.UpgradePackage(mgr, id);
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            case "packages.uninstall":
                {
                    var mgr = GetString(p, "manager") ?? "winget";
                    var id = GetString(p, "id") ?? "";
                    var (ok, message) = _packages.UninstallPackage(mgr, id);
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            case "packages.installChoco":
                {
                    var (ok, message) = _packages.InstallChocolatey();
                    if (ok) System.Windows.Application.Current.Dispatcher.Invoke(_hideLauncher);
                    return new { ok, message };
                }

            // Recommended App Packs (sequential winget/choco installs)
            case var appPackMethod when appPackMethod.StartsWith("apppacks.", StringComparison.Ordinal):
                {
                    var res = await _appPacks.HandleAsync(appPackMethod, p, _broadcastEvent);
                    if (appPackMethod == "apppacks.install")
                        _ = Task.Run(() => { try { _broadcastEvent("apps:changed", _apps.GetApps(true)); } catch { } });
                    return res;
                }

            // Keyboard Remapper
            case "keyboard.setRemapPaused":
                _winKey.SetRemapsPaused(GetBool(p, "paused", false));
                return true;

            case "keyboard.setCaptureMode":
                _winKey.SetCaptureMode(GetBool(p, "capturing", false));
                return true;

            case "keyboard.resetRemaps":
                {
                    var def = DatabaseService.DefaultKeyRemapsJson();
                    _db.SetSetting("keyRemaps", def);
                    _winKey.ReloadRemaps();
                    _broadcastEvent("settings:changed", new { key = "keyRemaps", value = def, all = _db.GetAllSettings(), systemAppearance = GetWindowsAppearance() });
                    return true;
                }

            case "keyboard.switchLanguage":
                Win32Native.SwitchInputLanguage();
                return true;

            // Google Drive Synced Search
            case "gdrive.status":
                return _gdrive.GetIndexStatus();

            case "gdrive.reindex":
                _gdrive.StartIndexing(force: true);
                return _gdrive.GetIndexStatus();

            case "gdrive.search":
                return await Task.Run(() => _gdrive.Search(
                    GetString(p, "query") ?? "",
                    GetString(p, "kind") ?? "all",
                    GetString(p, "drive") ?? "all",
                    GetInt(p, "limit", 80)));

            case "gdrive.resolveLink":
                return _gdrive.ResolveWebUrl(GetString(p, "path") ?? "");

            case "gdrive.preview":
                return await Task.Run(() => _gdrive.GetSafePreview(GetString(p, "path") ?? ""));

            case "gdrive.ignoreFolder":
                {
                    var (ok, message, excluded) = _gdrive.IgnoreFolder(GetString(p, "path") ?? "");
                    _broadcastEvent("settings:changed", new
                    {
                        key = "googleDriveExcludedFolders",
                        value = _db.GetSetting("googleDriveExcludedFolders") ?? "[]",
                        all = _db.GetAllSettings(),
                        systemAppearance = GetWindowsAppearance()
                    });
                    return new { ok, message, excluded };
                }

            case "gdrive.setDriveIgnored":
                {
                    var (ok, message, ignored) = _gdrive.SetDriveIgnored(
                        GetString(p, "rootPath") ?? "",
                        GetBool(p, "ignored", true));
                    _broadcastEvent("settings:changed", new
                    {
                        key = "googleDriveIgnoredDrives",
                        value = _db.GetSetting("googleDriveIgnoredDrives") ?? "[]",
                        all = _db.GetAllSettings(),
                        systemAppearance = GetWindowsAppearance()
                    });
                    return new { ok, message, ignored, status = _gdrive.GetIndexStatus() };
                }

            default:
                if (ProductivityBridge.Current != null && ProductivityBridge.Current.TryHandle(method, p, out var productivityResult))
                    return await productivityResult;
                throw new InvalidOperationException($"Unknown bridge method: {method}");
        }
    }

    private async Task<object> GetCurrencyRatesAsync(bool force)
    {
        var cachedRates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        long cachedAt = 0;

        var raw = _db.GetSetting("currencyRatesCache");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("updatedAt", out var uEl))
                    cachedAt = uEl.GetInt64();
                if (doc.RootElement.TryGetProperty("rates", out var rEl) && rEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in rEl.EnumerateObject())
                    {
                        if (prop.Value.TryGetDouble(out var v) && v > 0)
                            cachedRates[prop.Name.ToUpperInvariant()] = v;
                    }
                }
            }
            catch { }
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bool cacheFresh = !force && cachedRates.Count > 0 && cachedAt > 0 && (nowMs - cachedAt) < 6L * 3600L * 1000L;
        if (cacheFresh)
            return new { rates = cachedRates, updatedAt = cachedAt, source = "cached" };

        try
        {
            var json = await _ratesHttp.GetStringAsync("https://open.er-api.com/v6/latest/USD");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("rates", out var ratesEl) && ratesEl.ValueKind == JsonValueKind.Object)
            {
                var fresh = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in ratesEl.EnumerateObject())
                {
                    if (prop.Value.TryGetDouble(out var v) && v > 0)
                        fresh[prop.Name.ToUpperInvariant()] = v;
                }
                if (fresh.Count > 0)
                {
                    fresh["USD"] = 1.0;
                    _db.SetSetting("currencyRatesCache", JsonSerializer.Serialize(new { updatedAt = nowMs, rates = fresh }));
                    return new { rates = fresh, updatedAt = nowMs, source = "live" };
                }
            }
        }
        catch { }

        if (cachedRates.Count > 0)
            return new { rates = cachedRates, updatedAt = cachedAt, source = "cached" };

        return new { rates = cachedRates, updatedAt = 0L, source = "offline" };
    }

    internal static string GetWindowsAppearance()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i && i == 1) return "light";
        }
        catch { }
        return "dark";
    }

    internal static void SetWindowsStartup(bool enable)
    {
        try
        {
            const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            using var key = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
            if (key == null) return;
            if (enable)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue("nstart77", $"\"{exe}\" --minimized");
                key.DeleteValue("RaycastPersonal", throwOnMissingValue: false);
            }
            else
            {
                key.DeleteValue("nstart77", throwOnMissingValue: false);
                key.DeleteValue("RaycastPersonal", throwOnMissingValue: false);
            }
        }
        catch { }
    }

    internal static (bool Ok, string Message) CreateAppShortcuts(bool startMenu, bool desktop)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return (false, "Could not locate nLaunch executable.");

            var workDir = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
            int created = 0;

            if (startMenu)
            {
                var smFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    "nLaunch");
                Directory.CreateDirectory(smFolder);
                var smLnk = Path.Combine(smFolder, "nLaunch.lnk");
                if (CreateShortcut(smLnk, exe, workDir, "nLaunch — Personal Launcher & Task Switcher"))
                    created++;
            }

            if (desktop)
            {
                var deskLnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "nLaunch.lnk");
                if (CreateShortcut(deskLnk, exe, workDir, "nLaunch — Personal Launcher & Task Switcher"))
                    created++;
            }

            return created > 0
                ? (true, $"Created Start Menu & Desktop shortcuts ({created})")
                : (false, "No shortcuts created.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>Pasting from the Clipboard Manager window (surface "addon") hides that window instead of the launcher.</summary>
    private Action PasteHider(JsonElement? p) =>
        GetString(p, "surface") == "addon"
            ? () => AddonService.Current?.HideWindow?.Invoke("clipboard-manager")
            : _hideLauncher;

    internal static bool CreateShortcut(string lnkPath, string targetExe, string workingDir, string description, string arguments = "")
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return false;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = targetExe;
            shortcut.WorkingDirectory = workingDir;
            shortcut.Description = description;
            shortcut.IconLocation = targetExe + ",0";
            if (!string.IsNullOrEmpty(arguments))
                shortcut.Arguments = arguments;
            shortcut.Save();
            return File.Exists(lnkPath);
        }
        catch
        {
            return false;
        }
    }

    private static string? GetString(JsonElement? p, string name)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return null;
        return p.Value.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
    }

    private static bool GetBool(JsonElement? p, string name, bool def = false)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        if (!p.Value.TryGetProperty(name, out var el)) return def;
        return el.ValueKind == JsonValueKind.True || (el.ValueKind == JsonValueKind.String && el.GetString() == "true");
    }

    private static int GetInt(JsonElement? p, string name, int def = 0)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        return p.Value.TryGetProperty(name, out var el) && el.TryGetInt32(out var v) ? v : def;
    }

    private static long GetLong(JsonElement? p, string name, long def = 0)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        return p.Value.TryGetProperty(name, out var el) && el.TryGetInt64(out var v) ? v : def;
    }

    private static double GetDouble(JsonElement? p, string name, double def = 0)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        return p.Value.TryGetProperty(name, out var el) && el.TryGetDouble(out var v) ? v : def;
    }

    private static T? Deserialize<T>(JsonElement? p)
    {
        if (!p.HasValue) return default;
        return JsonSerializer.Deserialize<T>(p.Value.GetRawText(), JsonOpts);
    }

    /// <summary>String array param `arrayName`, falling back to a single string param `singleName`.</summary>
    private static List<string> GetStringList(JsonElement? p, string arrayName, string singleName)
    {
        var list = new List<string>();
        if (p.HasValue && p.Value.ValueKind == JsonValueKind.Object &&
            p.Value.TryGetProperty(arrayName, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())) list.Add(item.GetString()!);
        }
        var single = GetString(p, singleName);
        if (!string.IsNullOrWhiteSpace(single)) list.Add(single);
        return list;
    }

    private static int[] GetIntArray(JsonElement? p, string name)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return Array.Empty<int>();
        if (!p.Value.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array) return Array.Empty<int>();
        var list = new List<int>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.TryGetInt32(out int v)) list.Add(v);
        }
        return list.ToArray();
    }
}
