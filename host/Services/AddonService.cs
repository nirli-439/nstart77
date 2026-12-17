using System.IO;
using Microsoft.Win32;
using System.Diagnostics;
using System.Text;

namespace RaycastPersonal.Services;

/// <summary>
/// Add-ons: optional apps that ship with or install through nstart77, each one switchable in Settings → Add-ons,
/// in Setup and from root search.
///   • task-manager / clipboard-manager: built-in apps in their own windows (same exe, separate taskbar identity),
///     which can take over Ctrl+Shift+Esc / Win+V ("replace").
///   • keep-awake: built-in Caffeine-style service (KeepAwakeService).
///   • downloads-stack: companion app from GitHub (DownloadsStackService).
///   • mister-dm: third-party download manager installed with winget.
/// </summary>
public sealed class AddonService
{
    public static AddonService? Current { get; set; }

    public const string SetupSelectionsFile = "addons.setup";

    public sealed record AddonDef(
        string Id,
        string Name,
        string Description,
        string Kind,               // window | service | companion | external
        bool DefaultEnabled,
        string? Replaces = null,   // Windows feature it can take over
        string? ReplaceHotkey = null,
        string? WingetId = null,
        string? Homepage = null,
        string? SettingsTab = null,
        string[]? Keywords = null);

    public static readonly AddonDef[] Catalog =
    {
        new("task-manager", "Task Manager", "Processes with live CPU and memory, end task or a whole process tree, open file location",
            "window", true, Replaces: "Windows Task Manager", ReplaceHotkey: "Ctrl+Shift+Esc",
            Keywords: new[] { "task manager", "taskmgr", "processes", "process", "kill", "end task", "cpu", "memory", "ram", "ctrl+shift+esc" }),
        new("clipboard-manager", "Clipboard Manager", "Your clipboard history in its own window: search, pin, paste back into the app you were in",
            "window", true, Replaces: "Windows clipboard history", ReplaceHotkey: "Win+V",
            Keywords: new[] { "clipboard", "clipboard history", "clipboard manager", "paste", "copy", "win+v", "copied" }),
        new("keep-awake", "Keep Awake", "Stop your PC from sleeping: until you turn it off, for a while, or while an app runs (like Caffeine)",
            "service", true,
            Keywords: new[] { "keep awake", "awake", "caffeine", "caffeinate", "amphetamine", "no sleep", "prevent sleep", "insomnia", "stay awake", "sleep" }),
        new("downloads-stack", "Downloads Stack", "Mac-style Downloads stack for Windows (Ctrl+Alt+D)",
            "companion", true, Homepage: DownloadsStackService.RepoUrl, SettingsTab: "downloads-stack",
            Keywords: new[] { "downloads", "download", "stack", "downloads stack" }),
        new("mister-dm", "Mister Download Manager", "Fast, modern download manager (by Ahmed Nefzaoui), installed with winget",
            "external", false, WingetId: "AhmedNefzaoui.MisterDownloadManager", Homepage: "https://misterdownloadmanager.com/",
            Keywords: new[] { "download manager", "mister", "mister download manager", "mdm", "idm", "downloader", "download accelerator" }),
    };

    public static AddonDef? Get(string? id) => Catalog.FirstOrDefault(a => a.Id == id);

    private readonly DatabaseService _db;
    private readonly Action<string, object?> _broadcast;
    private readonly AppPackService _appPacks = new();
    private readonly Dictionary<string, string> _busy = new();
    private readonly Dictionary<string, string> _lastError = new();

    /// <summary>Set by App: show an add-on window (id, popup).</summary>
    public Action<string, bool>? OpenWindow { get; set; }
    /// <summary>Set by App: hide an add-on window (id), e.g. after pasting from the Clipboard Manager.</summary>
    public Action<string>? HideWindow { get; set; }
    /// <summary>Set by App: re-read the replace flags (keyboard takeover) after a change.</summary>
    public Action? ReplaceChanged { get; set; }

    public AddonService(DatabaseService db, Action<string, object?> broadcast)
    {
        _db = db;
        _broadcast = broadcast;
    }

    // ------------------------------------------------------------------ settings

    private static string EnabledKey(string id) => id == "downloads-stack" ? DownloadsStackService.EnabledKey : $"addon.{id}.enabled";
    private static string ReplaceKey(string id) => $"addon.{id}.replace";

    public bool IsEnabled(string id)
    {
        var def = Get(id);
        if (def == null) return false;
        var raw = (_db.GetSetting(EnabledKey(id)) ?? "").Trim().ToLowerInvariant();
        return raw.Length == 0 ? def.DefaultEnabled : raw != "false";
    }

    /// <summary>Takes over the Windows shortcut (needs the add-on enabled too).</summary>
    public bool IsReplacing(string id) =>
        Get(id)?.Replaces != null && IsEnabled(id) && string.Equals(_db.GetSetting(ReplaceKey(id)), "true", StringComparison.OrdinalIgnoreCase);

    private void Changed() => _broadcast("addons:changed", null);

    // ------------------------------------------------------------------ status

    public object List() => Catalog.Select(Status).ToList();

    public object Status(AddonDef a)
    {
        bool installed, running = false;
        string path = "";
        switch (a.Kind)
        {
            case "companion":
                path = DownloadsStackService.FindExe() ?? "";
                installed = path.Length > 0;
                running = installed && IsProcessRunning("DownloadsStack");
                break;
            case "external":
                path = LocateExternal(a) ?? "";
                installed = path.Length > 0;
                if (installed && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    running = IsProcessRunning(Path.GetFileNameWithoutExtension(path));
                break;
            default:
                installed = true; // built in
                running = a.Id == KeepAwakeService.AddonId && (KeepAwakeService.Current?.IsActive ?? false);
                break;
        }

        lock (_busy)
        {
            return new
            {
                id = a.Id,
                name = a.Name,
                description = a.Description,
                kind = a.Kind,
                builtIn = a.Kind is "window" or "service",
                enabled = IsEnabled(a.Id),
                installed,
                running,
                path,
                canReplace = a.Replaces != null,
                replaces = a.Replaces ?? "",
                replaceHotkey = a.ReplaceHotkey ?? "",
                replaced = IsReplacing(a.Id),
                homepage = a.Homepage ?? "",
                settingsTab = a.SettingsTab ?? "",
                keywords = a.Keywords ?? Array.Empty<string>(),
                busy = _busy.GetValueOrDefault(a.Id, ""),
                lastError = _lastError.GetValueOrDefault(a.Id, ""),
            };
        }
    }

    private static bool IsProcessRunning(string name)
    {
        try
        {
            var ps = Process.GetProcessesByName(name);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ actions

    public async Task<(bool ok, string message)> SetEnabledAsync(string id, bool enabled)
    {
        var a = Get(id);
        if (a == null) return (false, "Unknown add-on");
        _db.SetSetting(EnabledKey(id), enabled ? "true" : "false");

        string message = enabled ? $"{a.Name} is on" : $"{a.Name} is off";
        if (a.Kind == "window")
        {
            SyncShortcut(a, enabled);
            if (!enabled) ReplaceChanged?.Invoke();
        }
        else if (a.Id == KeepAwakeService.AddonId && !enabled)
        {
            KeepAwakeService.Current?.Stop();
        }
        else if (enabled && a.Kind is "companion" or "external" && LocateInstalled(a) == null)
        {
            var (ok, msg) = await InstallAsync(id);
            message = msg;
            if (!ok) { Changed(); return (false, msg); }
        }
        Changed();
        return (true, message);
    }

    public async Task<(bool ok, string message)> SetReplaceAsync(string id, bool on)
    {
        var a = Get(id);
        if (a?.Replaces == null) return (false, "This add-on doesn't replace a Windows feature");
        if (on && !IsEnabled(id)) await SetEnabledAsync(id, true);
        _db.SetSetting(ReplaceKey(id), on ? "true" : "false");
        ReplaceChanged?.Invoke();
        Changed();
        return (true, on
            ? $"{a.ReplaceHotkey} now opens nstart77's {a.Name} instead of {a.Replaces}"
            : $"{a.ReplaceHotkey} opens {a.Replaces} again");
    }

    private string? LocateInstalled(AddonDef a) => a.Kind switch
    {
        "companion" => DownloadsStackService.FindExe(),
        "external" => LocateExternal(a),
        _ => "builtin",
    };

    public async Task<(bool ok, string message)> InstallAsync(string id)
    {
        var a = Get(id);
        if (a == null) return (false, "Unknown add-on");
        switch (a.Kind)
        {
            case "window":
            case "service":
                await SetEnabledAsync(id, true);
                return (true, $"{a.Name} is built in and now on");
            case "companion":
                {
                    _db.SetSetting(DownloadsStackService.EnabledKey, "true");
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcast);
                    SetBusy(id, "Installing");
                    try { return await ds.InstallOrUpdateAsync(userInitiated: true); }
                    finally { SetBusy(id, ""); }
                }
            case "external":
                {
                    if (a.WingetId == null) return (false, "No installer");
                    if (LocateExternal(a) != null) return (true, $"{a.Name} is already installed");
                    _db.SetSetting(EnabledKey(id), "true");
                    SetBusy(id, "Installing");
                    try
                    {
                        void Relay(string evt, object? payload)
                        {
                            if (evt == "apppacks:progress" && payload != null)
                            {
                                var line = payload.GetType().GetProperty("line")?.GetValue(payload) as string;
                                if (!string.IsNullOrWhiteSpace(line)) _broadcast("addons:progress", new { id, line });
                            }
                        }
                        var res = await _appPacks.InstallAsync($"addon:{id}", a.Name, a.WingetId, null, Relay);
                        var json = System.Text.Json.JsonSerializer.SerializeToElement(res);
                        var ok = json.TryGetProperty("ok", out var o) && o.ValueKind == System.Text.Json.JsonValueKind.True;
                        var msg = json.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                        lock (_busy) { if (ok) _lastError.Remove(id); else _lastError[id] = msg; }
                        return ok ? (true, $"Installed {a.Name}") : (false, string.IsNullOrWhiteSpace(msg) ? "Install failed" : msg);
                    }
                    finally { SetBusy(id, ""); }
                }
        }
        return (false, "Unknown add-on kind");
    }

    public async Task<(bool ok, string message)> UninstallAsync(string id)
    {
        var a = Get(id);
        if (a == null) return (false, "Unknown add-on");
        switch (a.Kind)
        {
            case "window":
            case "service":
                return await SetEnabledAsync(id, false);
            case "companion":
                {
                    _db.SetSetting(DownloadsStackService.EnabledKey, "false");
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcast);
                    var r = await Task.Run(() => ds.Uninstall());
                    Changed();
                    return r;
                }
            case "external":
                {
                    _db.SetSetting(EnabledKey(id), "false");
                    if (a.WingetId == null || LocateExternal(a) == null) { Changed(); return (true, $"{a.Name} is off"); }
                    var winget = FindWinget();
                    if (winget == null) { Changed(); return (false, "winget not found: uninstall it from Windows Settings → Apps"); }
                    SetBusy(id, "Uninstalling");
                    try
                    {
                        var code = await RunAsync(winget, $"uninstall --id {a.WingetId} --exact --silent --accept-source-agreements --disable-interactivity", TimeSpan.FromMinutes(10));
                        return code == 0 ? (true, $"Uninstalled {a.Name}") : (false, $"winget uninstall exited with code {code}: try Windows Settings → Apps");
                    }
                    finally { SetBusy(id, ""); }
                }
        }
        return (false, "Unknown add-on kind");
    }

    public (bool ok, string message) Open(string id, bool popup = false)
    {
        var a = Get(id);
        if (a == null) return (false, "Unknown add-on");
        switch (a.Kind)
        {
            case "window":
                if (!IsEnabled(id)) _db.SetSetting(EnabledKey(id), "true");
                if (OpenWindow == null) return (false, "Not ready yet");
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OpenWindow(id, popup));
                return (true, "");
            case "service":
                return (true, KeepAwakeService.Current?.Describe() ?? "");
            case "companion":
                {
                    var ds = DownloadsStackService.Current ??= new DownloadsStackService(_db, _broadcast);
                    return ds.Toggle();
                }
            case "external":
                {
                    var path = LocateExternal(a);
                    if (path == null) return (false, $"{a.Name} isn't installed");
                    try
                    {
                        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" });
                        return (true, "");
                    }
                    catch (Exception ex) { return (false, ex.Message); }
                }
        }
        return (false, "Unknown add-on kind");
    }

    private void SetBusy(string id, string label)
    {
        lock (_busy)
        {
            if (string.IsNullOrEmpty(label)) _busy.Remove(id); else _busy[id] = label;
        }
        Changed();
    }

    // ------------------------------------------------------------------ startup

    /// <summary>Setup's add-on checkboxes: "id=1|0" lines in addons.setup next to the exe, applied once.</summary>
    public void ApplySetupSelections()
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, SetupSelectionsFile);
            if (!File.Exists(file)) return;
            var installs = new List<string>();
            foreach (var line in File.ReadAllLines(file))
            {
                var parts = line.Split('=', 2);
                if (parts.Length != 2) continue;
                var id = parts[0].Trim();
                var a = Get(id);
                if (a == null) continue;
                var on = parts[1].Trim() is "1" or "true";
                _db.SetSetting(EnabledKey(id), on ? "true" : "false");
                if (on && a.Kind == "external") installs.Add(id);
            }
            File.Delete(file);
            // Third-party apps: install a little after startup (Downloads Stack installs itself on its own schedule).
            if (installs.Count > 0)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(30));
                    foreach (var id in installs)
                    {
                        try { await InstallAsync(id); } catch { }
                    }
                });
            }
        }
        catch { }
    }

    /// <summary>Start menu shortcuts for the enabled window add-ons (so they can be launched and pinned like apps).</summary>
    public void SyncShortcuts()
    {
        foreach (var a in Catalog.Where(x => x.Kind == "window"))
            SyncShortcut(a, IsEnabled(a.Id));
    }

    private static string ShortcutPath(AddonDef a) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{a.Name} (nstart77).lnk");

    private static void SyncShortcut(AddonDef a, bool enabled)
    {
        try
        {
            var lnk = ShortcutPath(a);
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || exe.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
            // Dev builds share the real settings DB: never point the user's Start menu at a bin\ folder.
            if (exe.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) || exe.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase)) return;
            if (enabled)
            {
                // (Re)create when missing or when it points at another nstart77.exe (moved / reinstalled).
                if (!File.Exists(lnk) || !string.Equals(ShortcutTarget(lnk), exe, StringComparison.OrdinalIgnoreCase))
                    BridgeDispatcher.CreateShortcut(lnk, exe, Path.GetDirectoryName(exe) ?? "", $"nstart77 {a.Name}: {a.Description}", $"--addon {a.Id}");
            }
            else if (File.Exists(lnk))
            {
                File.Delete(lnk);
            }
        }
        catch { }
    }

    private static string? ShortcutTarget(string lnk)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            return shell?.CreateShortcut(lnk).TargetPath as string;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ external apps

    private static string? LocateExternal(AddonDef a)
    {
        var name = a.Name;
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(root == Registry.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, view);
                    using var un = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (un == null) continue;
                    foreach (var sub in un.GetSubKeyNames())
                    {
                        using var k = un.OpenSubKey(sub);
                        var dn = k?.GetValue("DisplayName") as string;
                        if (string.IsNullOrEmpty(dn) || !dn.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
                        var exe = ExeFromUninstallKey(k!);
                        if (exe != null) return exe;
                    }
                }
                catch { }
            }
        }
        // Fallback: a Start menu shortcut with the app's name.
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) })
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                var hit = Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories)
                    .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Contains(name, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            catch { }
        }
        return null;
    }

    private static string? ExeFromUninstallKey(RegistryKey k)
    {
        var icon = (k.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim().Trim('"');
        if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)
            && !Path.GetFileName(icon).StartsWith("unins", StringComparison.OrdinalIgnoreCase))
            return icon;
        var loc = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
        if (loc.Length > 0 && Directory.Exists(loc))
        {
            try
            {
                var exe = Directory.EnumerateFiles(loc, "*.exe", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase)
                                      && !Path.GetFileName(f).Contains("update", StringComparison.OrdinalIgnoreCase));
                if (exe != null) return exe;
            }
            catch { }
        }
        return null;
    }

    private static string? FindWinget()
    {
        var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(p)) return p;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var c = Path.Combine(dir.Trim(), "winget.exe");
                if (File.Exists(c)) return c;
            }
            catch { }
        }
        return null;
    }

    private static async Task<int> RunAsync(string exe, string args, TimeSpan timeout)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            })!;
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeout);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return -1; }
            return p.ExitCode;
        }
        catch { return -1; }
    }
}
