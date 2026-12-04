using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace RaycastPersonal.Services;

/// <summary>
/// Downloads Stack (https://github.com/nirli-439/DownloadsStack): a Mac-style Downloads stack for Windows,
/// shipped with nstart77 as a default companion app. It is a single self-contained <c>DownloadsStack.exe</c>
/// tray app: single instance (launching it again toggles the popup), <c>--background</c> starts it hidden,
/// Ctrl+Alt+D is its own global hotkey, and its tray "Start with Windows" item is the HKCU Run value
/// <c>DownloadsStack</c> = <c>"&lt;exe&gt;" --background</c> (we write exactly that so the checkbox stays in sync).
///
/// nstart77 installs it ~20s after startup when <c>downloadsStackEnabled</c> (default on) and it's missing,
/// adopts an existing install instead of duplicating it, and checks GitHub for a newer release at most once a
/// day. An update only replaces the exe while the app isn't running (it has no clean remote "exit"), except
/// when the user clicks Update, which restarts it.
///
/// Taskbar: its popup is a WS_EX_TOOLWINDOW with ShowInTaskbar = false, so it never gets a taskbar button,
/// and Windows 11 refuses programmatic pinning. After the first install we try the pin anyway, and otherwise
/// Nova explains how to pin it from Start (right-click "Downloads Stack" → Pin to taskbar). A pinned icon
/// works well with this app: clicking it relaunches the exe, which toggles the stack.
/// </summary>
public sealed class DownloadsStackService
{
    public const string EnabledKey = "downloadsStackEnabled";
    public const string PinHintShownKey = "downloadsStackPinHintShown";
    private const string VersionKey = "downloadsStackVersion";          // tag we installed (empty = adopted / unknown)
    private const string AdoptedKey = "downloadsStackAdopted";          // first-run setup done for this install
    private const string LastCheckKey = "downloadsStackLastUpdateCheck"; // ISO UTC
    private const string LatestKey = "downloadsStackLatestVersion";
    private const string UpdateNotifiedKey = "downloadsStackUpdateNotified";

    public const string Hotkey = "Ctrl+Alt+D";
    public const string ExeName = "DownloadsStack.exe";
    public const string DisplayName = "Downloads Stack";
    private const string ProcessName = "DownloadsStack";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DownloadsStack";
    private const string LatestReleaseApi = "https://api.github.com/repos/nirli-439/DownloadsStack/releases/latest";
    public const string RepoUrl = "https://github.com/nirli-439/DownloadsStack";
    /// <summary>Installer opt-out: Setup writes this file next to nstart77.exe when "Include Downloads Stack" is unchecked.</summary>
    public const string OptOutMarker = "downloadsstack.optout";

    public static DownloadsStackService? Current { get; set; }

    private static readonly HttpClient ApiHttp = CreateClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadHttp = CreateClient(TimeSpan.FromMinutes(10));

    private readonly DatabaseService _db;
    private readonly Action<string, object?>? _broadcast;
    private readonly SemaphoreSlim _installLock = new(1, 1);
    private string _busy = "";
    private string? _lastError;
    private System.Threading.Timer? _dailyTimer;

    public DownloadsStackService(DatabaseService db, Action<string, object?>? broadcast = null)
    {
        _db = db;
        _broadcast = broadcast;
        ConsumeInstallerOptOut();
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.TryParseAdd("nstart77");
        c.DefaultRequestHeaders.Accept.TryParseAdd("application/vnd.github+json");
        return c;
    }

    // ---------------------------------------------------------------- settings / paths

    public bool Enabled => !string.Equals((_db.GetSetting(EnabledKey) ?? "true").Trim(), "false", StringComparison.OrdinalIgnoreCase);

    private bool Flag(string key) => string.Equals((_db.GetSetting(key) ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DownloadsStack");

    public static string DefaultExe => Path.Combine(InstallDir, ExeName);

    private static string StartMenuLnk => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), DisplayName + ".lnk");

    private void ConsumeInstallerOptOut()
    {
        try
        {
            var marker = Path.Combine(AppContext.BaseDirectory, OptOutMarker);
            if (!File.Exists(marker)) return;
            _db.SetSetting(EnabledKey, "false");
            File.Delete(marker);
        }
        catch { }
    }

    /// <summary>The installed exe: our default location, else the HKCU Run value's path, else a running process.</summary>
    public static string? FindExe()
    {
        try { if (File.Exists(DefaultExe)) return DefaultExe; } catch { }
        var run = RunValuePath();
        if (run != null && File.Exists(run)) return run;
        try
        {
            foreach (var p in Process.GetProcessesByName(ProcessName))
            {
                using (p)
                {
                    try
                    {
                        var path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return null;
    }

    private static string? RunValue()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return k?.GetValue(RunValueName) as string;
        }
        catch { return null; }
    }

    /// <summary>Exe path out of the Run value (<c>"C:\...\DownloadsStack.exe" --background</c>).</summary>
    private static string? RunValuePath()
    {
        var v = RunValue()?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.StartsWith('"'))
        {
            var end = v.IndexOf('"', 1);
            return end > 1 ? v[1..end] : null;
        }
        var exe = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? v[..(exe + 4)] : v;
    }

    private static void SetAutostart(string exe, bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            // Same value name and format DownloadsStack's own "Start with Windows" uses.
            if (on) k.SetValue(RunValueName, $"\"{exe}\" --background");
            else k.DeleteValue(RunValueName, false);
        }
        catch { }
    }

    public static bool IsRunning()
    {
        try
        {
            var ps = Process.GetProcessesByName(ProcessName);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
        catch { return false; }
    }

    private static string? FileVersionOf(string exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            var s = (v.ProductVersion ?? v.FileVersion ?? "").Split('+')[0].Trim();
            return s.Length > 0 ? s : null;
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- status

    public object GetStatus(IEnumerable<(string Label, string Hotkey)>? extraHotkeys = null)
    {
        var exe = FindExe();
        var recorded = (_db.GetSetting(VersionKey) ?? "").Trim();
        var latest = (_db.GetSetting(LatestKey) ?? "").Trim();
        var version = recorded.Length > 0 ? recorded : (exe != null ? FileVersionOf(exe) : null);
        bool pinned = false;
        if (exe != null) pinned = WithTimeout(() => TaskbarPinService.IsPathPinned(exe, null), TimeSpan.FromSeconds(4), false);
        var conflicts = HotkeyConflicts(extraHotkeys);
        return new
        {
            enabled = Enabled,
            installed = exe != null,
            path = exe ?? "",
            defaultPath = DefaultExe,
            running = IsRunning(),
            version = version ?? "",
            managed = recorded.Length > 0,
            latestVersion = latest,
            updateAvailable = exe != null && recorded.Length > 0 && latest.Length > 0 && IsNewer(latest, recorded),
            autostart = RunValue() != null,
            pinned,
            pinHintShown = Flag(PinHintShownKey),
            hotkey = Hotkey,
            hotkeyConflicts = conflicts,
            busy = _busy,
            lastError = _lastError ?? "",
            repoUrl = RepoUrl,
        };
    }

    /// <summary>nstart77 hotkeys that are bound to Ctrl+Alt+D (Downloads Stack's own global hotkey).</summary>
    public List<string> HotkeyConflicts(IEnumerable<(string Label, string Hotkey)>? extra = null)
    {
        var want = NormalizeHotkey(Hotkey);
        var found = new List<string>();
        void Check(string label, string? hk)
        {
            if (string.IsNullOrWhiteSpace(hk)) return;
            if (NormalizeHotkey(hk) == want && !found.Contains(label)) found.Add(label);
        }
        try
        {
            Check("Launcher hotkey", _db.GetSetting("launcherHotkey") ?? "Alt+Space");
            Check("Notes hotkey", _db.GetSetting("notesHotkey") ?? "Alt+Shift+N");
            Check("Clipboard History hotkey", _db.GetSetting("clipboardHotkey") ?? "Alt+Shift+V");
            if ((_db.GetSetting(DictationService.EnabledKey) ?? "true") != "false")
                Check("Dictation hotkey", _db.GetSetting(DictationService.HotkeyKey) ?? DictationService.DefaultHotkey);
            foreach (var ov in _db.GetCommandOverrides())
                if (ov.Enabled) Check($"Command \"{ov.CommandId}\"", ov.Hotkey);
            if (extra != null) foreach (var (label, hk) in extra) Check(label, hk);
        }
        catch { }
        return found;
    }

    /// <summary>"Ctrl+Alt+D", "alt + control + d" → "alt+ctrl+d" (modifiers sorted, aliases folded).</summary>
    internal static string NormalizeHotkey(string? hk)
    {
        if (string.IsNullOrWhiteSpace(hk)) return "";
        var mods = new SortedSet<string>(StringComparer.Ordinal);
        var keys = new List<string>();
        foreach (var raw in hk.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = raw.ToLowerInvariant();
            switch (t)
            {
                case "ctrl": case "control": case "ctl": mods.Add("ctrl"); break;
                case "alt": case "option": case "menu": mods.Add("alt"); break;
                case "shift": mods.Add("shift"); break;
                case "win": case "windows": case "meta": case "super": case "cmd": mods.Add("win"); break;
                default: keys.Add(t); break;
            }
        }
        return string.Join("+", mods.Concat(keys));
    }

    private static bool IsNewer(string latest, string current)
    {
        static Version? Parse(string s)
        {
            s = s.Trim().TrimStart('v', 'V').Split('-', '+')[0];
            if (!s.Contains('.')) s += ".0";
            return Version.TryParse(s, out var v) ? v : null;
        }
        var a = Parse(latest);
        var b = Parse(current);
        if (a == null || b == null) return !string.Equals(latest.Trim(), current.Trim(), StringComparison.OrdinalIgnoreCase);
        return a > b;
    }

    // ---------------------------------------------------------------- startup / background

    /// <summary>Call once at nstart77 startup: installs or adopts ~20s later, then checks for updates daily.</summary>
    public void StartBackground(TimeSpan delay)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay);
                await EnsureAsync();
            }
            catch (Exception ex) { _lastError = ex.Message; }
        });
        _dailyTimer = new System.Threading.Timer(_ => _ = SafeDailyCheck(), null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
    }

    private async Task SafeDailyCheck()
    {
        try { if (Enabled && FindExe() != null) await CheckForUpdateAsync(auto: true); } catch { }
    }

    /// <summary>Install when missing, adopt an existing install, and run the daily update check.</summary>
    public async Task EnsureAsync()
    {
        if (!Enabled) return;
        var exe = FindExe();
        if (exe == null)
        {
            await InstallOrUpdateAsync(userInitiated: false);
            return;
        }
        if (!Flag(AdoptedKey)) AdoptExisting(exe);
        await CheckForUpdateAsync(auto: true);
    }

    /// <summary>
    /// Found an install nstart77 didn't make (e.g. the user already had it): keep it where it is, make sure the
    /// Start menu shortcut exists, turn on start-with-Windows once, start it, and show the pin hint once.
    /// </summary>
    private void AdoptExisting(string exe)
    {
        try
        {
            if (!File.Exists(StartMenuLnk)) CreateStartMenuShortcut(exe);
            if (RunValue() == null) SetAutostart(exe, true);
            _db.SetSetting(AdoptedKey, "true");
            if (!Flag(PinHintShownKey)) _ = Task.Run(() => PinFlow(exe, firstRun: true));
            else if (!IsRunning()) Launch(exe, background: true);
            Changed();
        }
        catch (Exception ex) { _lastError = ex.Message; }
    }

    // ---------------------------------------------------------------- install / update / uninstall

    public sealed record ReleaseInfo(string Tag, string Url, long Size);

    private static async Task<ReleaseInfo> GetLatestReleaseAsync()
    {
        using var resp = await ApiHttp.GetAsync(LatestReleaseApi);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                if (!string.Equals(name, ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                var url = a.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                var size = a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0;
                if (!string.IsNullOrEmpty(url) && size > 0) return new ReleaseInfo(tag, url, size);
            }
        }
        throw new InvalidOperationException($"The latest Downloads Stack release has no {ExeName} asset.");
    }

    /// <summary>
    /// Auto: at most once a day; installs a newer release only for installs nstart77 made and only while the app
    /// isn't running (otherwise Nova mentions the update once). Manual: always asks GitHub.
    /// </summary>
    public async Task<(bool Ok, string Message)> CheckForUpdateAsync(bool auto)
    {
        if (auto && DateTime.TryParse(_db.GetSetting(LastCheckKey), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
            && DateTime.UtcNow - last < TimeSpan.FromHours(23))
            return (true, "Checked recently");

        ReleaseInfo rel;
        try { rel = await GetLatestReleaseAsync(); }
        catch (Exception ex) { return (false, $"Couldn't check for Downloads Stack updates: {ex.Message}"); }
        _db.SetSetting(LastCheckKey, DateTime.UtcNow.ToString("o"));
        _db.SetSetting(LatestKey, rel.Tag);

        var recorded = (_db.GetSetting(VersionKey) ?? "").Trim();
        var exe = FindExe();
        Changed();
        if (exe == null) return (true, $"Latest Downloads Stack is {rel.Tag}");
        if (recorded.Length == 0) return (true, $"Latest release is {rel.Tag} (this install wasn't made by nstart77; use Update to replace it)");
        if (!IsNewer(rel.Tag, recorded)) return (true, $"Downloads Stack {recorded} is up to date");
        if (!auto) return (true, $"Downloads Stack {rel.Tag} is available");

        if (IsRunning())
        {
            if (_db.GetSetting(UpdateNotifiedKey) != rel.Tag)
            {
                _db.SetSetting(UpdateNotifiedKey, rel.Tag);
                Notify("Downloads Stack update", $"Downloads Stack {rel.Tag} is available. Open nstart77 Settings → Downloads Stack → Update (it restarts the app).");
            }
            return (true, $"Downloads Stack {rel.Tag} is available");
        }
        return await InstallOrUpdateAsync(userInitiated: false, release: rel);
    }

    /// <summary>Download the latest release exe to %LOCALAPPDATA%\Programs\DownloadsStack and set it up.</summary>
    public async Task<(bool Ok, string Message)> InstallOrUpdateAsync(bool userInitiated, ReleaseInfo? release = null)
    {
        if (!await _installLock.WaitAsync(0)) return (false, "Downloads Stack is already being installed");
        var part = DefaultExe + ".part";
        try
        {
            var before = FindExe();
            var firstInstall = before == null;
            _busy = firstInstall ? "Installing" : "Updating";
            _lastError = null;
            Changed();

            var rel = release ?? await GetLatestReleaseAsync();
            Directory.CreateDirectory(InstallDir);

            // 1. Download to .part and verify the size against the release asset.
            try { File.Delete(part); } catch { }
            using (var resp = await DownloadHttp.GetAsync(rel.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                await src.CopyToAsync(dst);
            }
            var got = new FileInfo(part).Length;
            if (got != rel.Size) throw new IOException($"Download was incomplete ({got:N0} of {rel.Size:N0} bytes).");

            // 2. Replace the exe. It can't be overwritten while running: only a user-initiated update closes it.
            var wasRunning = IsRunning();
            if (wasRunning)
            {
                if (!userInitiated) throw new IOException("Downloads Stack is running; the update will be applied later.");
                StopProcesses();
            }
            await MoveIntoPlaceAsync(part, DefaultExe);
            // A framework-dependent dev build may have left its side files; the release exe is self-contained.
            foreach (var stale in new[] { "DownloadsStack.dll", "DownloadsStack.deps.json", "DownloadsStack.runtimeconfig.json", "DownloadsStack.pdb" })
                try { File.Delete(Path.Combine(InstallDir, stale)); } catch { }

            // 3. Start menu shortcut, start with Windows (same Run value the app's tray checkbox uses).
            CreateStartMenuShortcut(DefaultExe);
            var runPath = RunValuePath();
            if (firstInstall || runPath == null || !string.Equals(runPath, DefaultExe, StringComparison.OrdinalIgnoreCase))
            {
                // First install: on by default. Update of another install: re-point an existing Run value here.
                if (firstInstall || runPath != null) SetAutostart(DefaultExe, true);
            }

            _db.SetSetting(VersionKey, rel.Tag);
            _db.SetSetting(AdoptedKey, "true");
            _db.SetSetting(LatestKey, rel.Tag);
            _db.SetSetting(LastCheckKey, DateTime.UtcNow.ToString("o"));

            // 4. Start it (first install also shows it once and offers the taskbar pin).
            if (firstInstall && !Flag(PinHintShownKey)) _ = Task.Run(() => PinFlow(DefaultExe, firstRun: true));
            else if (wasRunning || firstInstall) Launch(DefaultExe, background: true);

            var msg = firstInstall ? $"Installed Downloads Stack {rel.Tag} ({Hotkey})" : $"Updated Downloads Stack to {rel.Tag}";
            if (!firstInstall && userInitiated) Notify("Downloads Stack", msg + ".");
            return (true, msg);
        }
        catch (Exception ex)
        {
            try { File.Delete(part); } catch { }
            _lastError = ex.Message;
            return (false, $"Downloads Stack: {ex.Message}");
        }
        finally
        {
            _busy = "";
            _installLock.Release();
            Changed();
        }
    }

    private static async Task MoveIntoPlaceAsync(string part, string exe)
    {
        for (var i = 0; ; i++)
        {
            try { File.Move(part, exe, overwrite: true); return; }
            catch (IOException) when (i < 20) { await Task.Delay(250); }
            catch (UnauthorizedAccessException) when (i < 20) { await Task.Delay(250); }
        }
    }

    private static void StopProcesses()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName(ProcessName))
            {
                using (p)
                {
                    try { p.Kill(); p.WaitForExit(5000); } catch { }
                }
            }
        }
        catch { }
    }

    public (bool Ok, string Message) Uninstall()
    {
        try
        {
            var exe = FindExe();
            StopProcesses();
            Thread.Sleep(300);
            if (exe != null)
            {
                if (WithTimeout(() => TaskbarPinService.IsPathPinned(exe, null), TimeSpan.FromSeconds(4), false))
                    WithTimeout(() => TaskbarPinService.Unpin(exe, null), TimeSpan.FromSeconds(8), TaskbarPinService.PinOutcome.Manual);
            }
            // Remove our folder entirely; for an install elsewhere (e.g. a dev build) only its exe.
            try { if (Directory.Exists(InstallDir)) Directory.Delete(InstallDir, true); } catch { }
            if (exe != null && !exe.StartsWith(InstallDir, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(exe); } catch { }
            try { File.Delete(StartMenuLnk); } catch { }
            SetAutostart("", false);
            foreach (var k in new[] { VersionKey, AdoptedKey, PinHintShownKey, UpdateNotifiedKey })
                _db.SetSetting(k, "");
            var left = FindExe();
            Changed();
            return left == null
                ? (true, "Uninstalled Downloads Stack")
                : (false, $"Couldn't remove {left} (is it still running?)");
        }
        catch (Exception ex) { return (false, $"Uninstall failed: {ex.Message}"); }
    }

    private static void CreateStartMenuShortcut(string exe)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StartMenuLnk)!);
            BridgeDispatcher.CreateShortcut(StartMenuLnk, exe, Path.GetDirectoryName(exe) ?? "", "Downloads Stack — your Downloads folder as a stack (Ctrl+Alt+D)");
        }
        catch { }
    }

    // ---------------------------------------------------------------- open / pin

    /// <summary>Launches the exe; when it's already running this toggles the stack (single-instance handoff).</summary>
    public static bool Launch(string exe, bool background)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
            if (background) psi.ArgumentList.Add("--background");
            using var _ = Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    public (bool Ok, string Message) Toggle()
    {
        var exe = FindExe();
        if (exe == null) return (false, "Downloads Stack isn't installed");
        return Launch(exe, background: false) ? (true, "Toggled Downloads Stack") : (false, "Couldn't start Downloads Stack");
    }

    /// <summary>
    /// Try the shell pin (refused on Windows 11 today); if that doesn't work, show the stack and let Nova explain how
    /// to pin it. <paramref name="firstRun"/> = the once-only intro after install (skipped quietly when already pinned).
    /// </summary>
    public (bool Ok, bool Pinned, string Message) PinFlow(string? exe = null, bool firstRun = false)
    {
        exe ??= FindExe();
        if (exe == null) return (false, false, "Downloads Stack isn't installed");

        var outcome = TryPin(exe);

        if (firstRun) _db.SetSetting(PinHintShownKey, "true");
        var wasRunning = IsRunning();

        if (outcome is TaskbarPinService.PinOutcome.Pinned or TaskbarPinService.PinOutcome.AlreadyPinned)
        {
            if (!wasRunning) Launch(exe, background: true);
            var m = outcome == TaskbarPinService.PinOutcome.Pinned
                ? "Downloads Stack is pinned to the taskbar. Click it (or press Ctrl+Alt+D) to open your Downloads."
                : "Downloads Stack is already on the taskbar.";
            if (!firstRun || outcome == TaskbarPinService.PinOutcome.Pinned) Notify("Downloads Stack", m);
            Changed();
            return (true, true, m);
        }

        // Show it: the first start without --background opens the popup; when running, a relaunch toggles it.
        Launch(exe, background: false);
        var inTaskbar = WaitForTaskbarWindow(TimeSpan.FromSeconds(3));
        var msg = inTaskbar
            ? "Downloads Stack is ready — right-click its icon on the taskbar → Pin to taskbar. Ctrl+Alt+D opens it anytime."
            : "Downloads Stack is ready — it lives in the tray, so pin it from Start: right-click \"Downloads Stack\" in the Start menu → Pin to taskbar. Ctrl+Alt+D opens it anytime.";
        Notify(firstRun ? "Downloads Stack is ready" : "Pin Downloads Stack to the taskbar", msg);
        Changed();
        return (false, false, msg);
    }

    /// <summary>
    /// The shell pin attempt, bounded: invoking shell context-menu verbs can block indefinitely on some machines
    /// (seen on build 26200 from a non-UI process), so a stuck attempt counts as "pin it yourself".
    /// </summary>
    public static TaskbarPinService.PinOutcome TryPin(string exe) =>
        WithTimeout(() => TaskbarPinService.Pin(exe, null), TimeSpan.FromSeconds(8), TaskbarPinService.PinOutcome.Manual);

    private static T WithTimeout<T>(Func<T> work, TimeSpan timeout, T fallback)
    {
        try
        {
            var t = Task.Run(work);
            return t.Wait(timeout) ? t.Result : fallback;
        }
        catch { return fallback; }
    }

    /// <summary>True if a Downloads Stack window would get a taskbar button (visible, unowned, not a tool window).</summary>
    public static bool WaitForTaskbarWindow(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        do
        {
            var r = HasTaskbarWindow();
            if (r == true) return true;
            if (r == false) return false; // a visible window exists but it's a tool window
            Thread.Sleep(200);
        } while (DateTime.UtcNow < until);
        return false;
    }

    /// <summary>null = no visible window yet; else whether one of them shows in the taskbar.</summary>
    private static bool? HasTaskbarWindow()
    {
        var pids = new HashSet<uint>();
        try
        {
            foreach (var p in Process.GetProcessesByName(ProcessName)) using (p) pids.Add((uint)p.Id);
        }
        catch { }
        if (pids.Count == 0) return null;
        bool? result = null;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            var ex = GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64();
            const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
            bool shows = (ex & WS_EX_APPWINDOW) != 0 || ((ex & WS_EX_TOOLWINDOW) == 0 && GetWindow(h, 4 /* GW_OWNER */) == IntPtr.Zero);
            if (shows) { result = true; return false; }
            result ??= false;
            return true;
        }, IntPtr.Zero);
        return result;
    }

    // ---------------------------------------------------------------- helpers

    private void Changed()
    {
        try { _broadcast?.Invoke("downloadsStack:changed", null); } catch { }
    }

    private static void Notify(string title, string body)
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(() =>
            {
                if (TipsAssistantService.Current?.Notify(title, body) == true) return;
                try { new RaycastPersonal.Windows.NotificationToastWindow(title, body, "info", () => { }).Show(); } catch { }
            });
        }
        catch { }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
}
