using RaycastPersonal.Models;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class AppScannerService : IDisposable
{
    private readonly DatabaseService _db;
    private List<AppInfo> _cachedApps = new();
    private readonly object _lock = new();
    private Task<List<AppInfo>>? _scanTask;
    private readonly string _catalogPath;
    private readonly string _catalogConfiguration;

    private readonly List<FileSystemWatcher> _watchers = new();
    private System.Threading.Timer? _watchDebounceTimer;
    private HashSet<string> _knownAppKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _baselineCaptured;

    public event Action<List<AppInfo>>? AppsUpdated;
    public event Action<List<AppInfo>>? NewAppsDetected;

    private static readonly string[] ExcludedKeywords =
    {
        "uninstall", "readme", "release notes", "documentation", "help", "manual", "license", "website", "changelog"
    };

    private static readonly string[] PortableExclusions =
    {
        "unins", "setup", "installer", "update", "helper", "crashpad", "crashreport", "elevate"
    };

    public AppScannerService(DatabaseService db)
    {
        _db = db;
        _catalogPath = Path.Combine(db.DataDirectory, "apps-cache.json");
        _catalogConfiguration = (_db.GetSetting("appSearchScopes") ?? "") + "\n" + (_db.GetSetting("appDeepSearch") ?? "false");
        try
        {
            if (File.Exists(_catalogPath))
            {
                var cached = JsonSerializer.Deserialize<AppCatalogCache>(File.ReadAllText(_catalogPath));
                if (cached?.Configuration == _catalogConfiguration && cached.Apps.Count > 0)
                {
                    _cachedApps = cached.Apps;
                    _knownAppKeys = new HashSet<string>(_cachedApps.Select(a => a.Id).Concat(_cachedApps.Select(a => a.Name)), StringComparer.OrdinalIgnoreCase);
                    _baselineCaptured = true;
                }
            }
        }
        catch { } // A missing or corrupt cache is rebuilt by the normal scan.
    }

    private sealed class AppCatalogCache
    {
        public string Configuration { get; set; } = "";
        public List<AppInfo> Apps { get; set; } = new();
    }

    public List<AppInfo> GetCachedApps()
    {
        lock (_lock) return _cachedApps;
    }

    public List<AppInfo> GetApps(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (_cachedApps.Count > 0 && !forceRefresh)
                return _cachedApps;
        }
        return RefreshApps();
    }

    public void WarmupAsync()
    {
        _ = RefreshAppsAsync();
    }

    public Task<List<AppInfo>> RefreshAppsAsync()
    {
        lock (_lock)
        {
            // Startup warmup, the first launcher request and filesystem watchers
            // share one scan, including when the in-memory catalog is still empty.
            if (_scanTask is { IsCompleted: false }) return _scanTask;
            return _scanTask = Task.Run(ScanApps);
        }
    }

    public List<AppInfo> RefreshApps() => RefreshAppsAsync().GetAwaiter().GetResult();

    private List<AppInfo> ScanApps()
    {
        {
            var scanConfiguration = (_db.GetSetting("appSearchScopes") ?? "") + "\n" + (_db.GetSetting("appDeepSearch") ?? "false");
            var map = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);

            var defaults = DefaultSearchScopes().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var portableApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deepSearch = string.Equals(_db.GetSetting("appDeepSearch"), "true", StringComparison.OrdinalIgnoreCase);
            var maxDepth = deepSearch ? 12 : 3;

            foreach (var dir in GetConfiguredScopes().Select(ExpandScopePath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir)) continue;
                // Only folders the user adds explicitly can contribute loose executables.
                var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
                var files = CollectLaunchers(root, maxDepth, defaults.Contains(root) ? null : portableApps);

                foreach (var lnk in files)
                {
                    try
                    {
                        var name = Path.GetFileNameWithoutExtension(lnk);
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        if (ExcludedKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;

                        var resolved = Win32Native.ResolveShortcut(lnk);
                        var rawTarget = string.IsNullOrWhiteSpace(resolved.TargetPath)
                            ? ""
                            : Environment.ExpandEnvironmentVariables(resolved.TargetPath.Trim());
                        var aumid = string.IsNullOrWhiteSpace(resolved.AppUserModelId)
                            ? null
                            : resolved.AppUserModelId.Trim();

                        string target;
                        string args = resolved.Arguments ?? "";
                        string workDir = string.IsNullOrWhiteSpace(resolved.WorkingDirectory)
                            ? (Path.GetDirectoryName(lnk) ?? "")
                            : Environment.ExpandEnvironmentVariables(resolved.WorkingDirectory);
                        string iconSource = lnk;
                        string source = "desktop";
                        bool resolvedExe = false;

                        if (!string.IsNullOrWhiteSpace(rawTarget))
                        {
                            if (!File.Exists(rawTarget))
                            {
                                // Skip folders and dead targets unless they carry an AUMID.
                                if (aumid == null) continue;
                                target = $"shell:AppsFolder\\{aumid}";
                                source = "uwp";
                                iconSource = target;
                            }
                            else
                            {
                                if (rawTarget.EndsWith("unins000.exe", StringComparison.OrdinalIgnoreCase) ||
                                    Path.GetFileName(rawTarget).Contains("uninstall", StringComparison.OrdinalIgnoreCase))
                                    continue;

                                target = rawTarget;
                                resolvedExe = rawTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                            }
                        }
                        else if (aumid != null)
                        {
                            target = $"shell:AppsFolder\\{aumid}";
                            source = "uwp";
                            iconSource = target;
                        }
                        else
                        {
                            // Neither target path nor AUMID could be resolved -> skip dead/folder shortcut
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(resolved.IconLocation))
                        {
                            var il = Environment.ExpandEnvironmentVariables(resolved.IconLocation);
                            var comma = il.IndexOf(',');
                            var iconFile = (comma >= 0 ? il[..comma] : il).Trim().Trim('"');
                            if (!string.IsNullOrWhiteSpace(iconFile) && File.Exists(iconFile))
                                iconSource = iconFile;
                        }

                        if (iconSource == lnk && resolvedExe && File.Exists(target))
                            iconSource = target;

                        var key = name.Trim();
                        bool shouldInsertOrUpgrade = !map.TryGetValue(key, out var existing);
                        if (!shouldInsertOrUpgrade && existing != null)
                        {
                            bool existingIsExe = existing.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || existing.Source == "uwp";
                            if ((!existingIsExe && (resolvedExe || source == "uwp")) || (existing.IconUrl == null && resolvedExe))
                                shouldInsertOrUpgrade = true;
                        }

                        if (shouldInsertOrUpgrade)
                        {
                            var iconUrl = EnsureIconPng(key, iconSource, target, lnk);
                            map[key] = new AppInfo
                            {
                                Id = "app:" + HashId(key),
                                Name = key,
                                Path = target,
                                Arguments = string.IsNullOrWhiteSpace(args) ? null : args,
                                WorkingDirectory = workDir,
                                IconUrl = iconUrl ?? existing?.IconUrl,
                                Source = source
                            };
                        }
                    }
                    catch { }
                }
            }

            // Built-in Windows essentials
            var builtins = new (string Name, string Path, string? Args)[]
            {
                ("Windows Terminal", "wt.exe", null),
                ("Command Prompt", "cmd.exe", null),
                ("PowerShell", "powershell.exe", null),
                ("Task Manager", "taskmgr.exe", null),
                ("Notepad", "notepad.exe", null),
                ("Paint", "mspaint.exe", null),
                ("File Explorer", "explorer.exe", null),
                ("Windows Settings", "ms-settings:", null),
                ("Control Panel", "control.exe", null),
                ("Snipping Tool", "ms-screenclip:", null),
            };

            foreach (var b in builtins)
            {
                if (!map.ContainsKey(b.Name))
                {
                    var sysExe = Path.Combine(Environment.SystemDirectory, b.Path);
                    var iconUrl = File.Exists(sysExe) ? EnsureIconPng(b.Name, sysExe) : null;
                    map[b.Name] = new AppInfo
                    {
                        Id = "app:" + HashId(b.Name),
                        Name = b.Name,
                        Path = b.Path,
                        Arguments = b.Args,
                        IconUrl = iconUrl,
                        Source = "system"
                    };
                }
            }

            // UWP / MSIX / Windows Store / PWA apps via Get-StartApps (including icons via shell:AppsFolder\...)
            foreach (var uwp in DiscoverStartApps())
            {
                if (!map.TryGetValue(uwp.Name, out var existing))
                {
                    map[uwp.Name] = uwp;
                }
                else if (existing.IconUrl == null && uwp.IconUrl != null)
                {
                    existing.IconUrl = uwp.IconUrl;
                }
            }

            // Prefer existing shortcuts, including their display names, arguments and icons.
            var targets = map.Values.Select(a => a.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var exe in portableApps)
            {
                var name = Path.GetFileNameWithoutExtension(exe).Trim();
                if (name.Length == 0 || map.ContainsKey(name) || targets.Contains(exe) ||
                    PortableExclusions.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
                map[name] = new AppInfo
                {
                    Id = "app:" + HashId(name),
                    Name = name,
                    Path = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    IconUrl = EnsureIconPng(name, exe)
                };
            }

            var sorted = map.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            List<AppInfo>? newlyDetected = null;
            lock (_lock)
            {
                _cachedApps = sorted;
                if (!_baselineCaptured)
                {
                    _knownAppKeys = new HashSet<string>(sorted.Select(a => a.Id).Concat(sorted.Select(a => a.Name)), StringComparer.OrdinalIgnoreCase);
                    _baselineCaptured = true;
                }
                else
                {
                    newlyDetected = sorted
                        .Where(a => !_knownAppKeys.Contains(a.Id) && !_knownAppKeys.Contains(a.Name))
                        .ToList();
                    foreach (var a in sorted)
                    {
                        _knownAppKeys.Add(a.Id);
                        _knownAppKeys.Add(a.Name);
                    }
                }
            }
            if (newlyDetected != null && newlyDetected.Count > 0)
            {
                try { NewAppsDetected?.Invoke(newlyDetected); } catch { }
            }
            try
            {
                var temporary = _catalogPath + "." + Environment.ProcessId + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(new AppCatalogCache { Configuration = scanConfiguration, Apps = sorted }));
                File.Move(temporary, _catalogPath, true);
            }
            catch { } // Search remains available if the optional disk cache cannot be written.
            try { AppsUpdated?.Invoke(sorted); } catch { }
            return sorted;
        }
    }

    private IEnumerable<AppInfo> DiscoverStartApps()
    {
        var list = new List<AppInfo>();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -Command \"Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return list;
            var json = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            if (string.IsNullOrWhiteSpace(json)) return list;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var name = el.TryGetProperty("Name", out var nEl) ? nEl.GetString() : null;
                var appId = el.TryGetProperty("AppID", out var idEl) ? idEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId)) continue;
                if (ExcludedKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;

                // Skip non-app documentation/URL entries exposed by StartApps (e.g. .txt, .html, .chm, .url, .lnk, .pdf)
                var isStoreUwp = appId.Contains('!');
                if (!isStoreUwp)
                {
                    var lowerId = appId.ToLowerInvariant();
                    if (lowerId.EndsWith(".txt") || lowerId.EndsWith(".html") || lowerId.EndsWith(".htm") ||
                        lowerId.EndsWith(".pdf") || lowerId.EndsWith(".chm") || lowerId.EndsWith(".url") ||
                        lowerId.EndsWith(".lnk") || lowerId.EndsWith(".msc") || lowerId.EndsWith(".exe"))
                        continue;
                }

                var shellPath = $"shell:AppsFolder\\{appId}";
                var iconUrl = EnsureIconPng(name, shellPath);

                list.Add(new AppInfo
                {
                    Id = "app:" + HashId(name),
                    Name = name,
                    Path = shellPath,
                    IconUrl = iconUrl,
                    Source = "uwp"
                });
            }
        }
        catch { }
        return list;
    }

    private string? EnsureIconPng(string appName, params string[] candidates)
    {
        var primary = candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "";
        var fileName = $"v3_{HashId($"{appName}|{primary}")}.png";
        var outPath = Path.Combine(_db.IconsDirectory, fileName);
        if (File.Exists(outPath))
            return $"https://icons.local/{fileName}";

        foreach (var candidate in candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct())
        {
            if (TryExtractIconToPng(candidate, outPath))
                return $"https://icons.local/{fileName}";
        }
        return null;
    }

    private static bool TryExtractIconToPng(string sourcePath, string outPath)
    {
        // 1. Shell Item Image Factory (handles .exe, .lnk, MSI shortcuts, and shell:AppsFolder\... UWP apps)
        if (TryExtractViaShellImageFactory(sourcePath, outPath))
            return true;

        // 2. SHGetFileInfo fallback
        if (!sourcePath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && File.Exists(sourcePath))
        {
            try
            {
                var shfi = new Win32Native.SHFILEINFO();
                var res = Win32Native.SHGetFileInfo(
                    sourcePath,
                    0,
                    out shfi,
                    (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                    Win32Native.SHGFI_ICON | Win32Native.SHGFI_LARGEICON);
                if (res != 0 && shfi.hIcon != 0)
                {
                    try
                    {
                        using var icon = Icon.FromHandle(shfi.hIcon);
                        using var bmp = icon.ToBitmap();
                        bmp.Save(outPath, ImageFormat.Png);
                        return true;
                    }
                    finally
                    {
                        Win32Native.DestroyIcon(shfi.hIcon);
                    }
                }
            }
            catch { }

            // 3. ExtractAssociatedIcon fallback
            try
            {
                using var icon = Icon.ExtractAssociatedIcon(sourcePath);
                if (icon != null)
                {
                    using var bmp = icon.ToBitmap();
                    bmp.Save(outPath, ImageFormat.Png);
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    private static bool TryExtractViaShellImageFactory(string parsingName, string outPath)
    {
        bool ok = false;
        var thread = new Thread(() =>
        {
            nint hBitmap = 0;
            try
            {
                var iid = Win32Native.IID_IShellItemImageFactory;
                int hr = Win32Native.SHCreateItemFromParsingName(parsingName, 0, iid, out var factory);
                if (hr != 0 || factory == null) return;

                try
                {
                    var size = new Win32Native.SIZE { cx = 48, cy = 48 };
                    if (parsingName.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
                    {
                        hr = factory.GetImage(size, Win32Native.SIIGBF.SIIGBF_RESIZETOFIT | Win32Native.SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
                        if (hr != 0 || hBitmap == 0)
                            hr = factory.GetImage(size, Win32Native.SIIGBF.SIIGBF_ICONONLY | Win32Native.SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
                    }
                    else
                    {
                        hr = factory.GetImage(size, Win32Native.SIIGBF.SIIGBF_ICONONLY | Win32Native.SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
                        if (hr != 0 || hBitmap == 0)
                            hr = factory.GetImage(size, Win32Native.SIIGBF.SIIGBF_RESIZETOFIT, out hBitmap);
                    }

                    if (hr == 0 && hBitmap != 0)
                    {
                        using var bmp = Win32Native.BitmapFromHBitmapWithAlpha(hBitmap);
                        bmp.Save(outPath, ImageFormat.Png);
                        ok = true;
                    }
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(factory);
                }
            }
            catch { }
            finally
            {
                if (hBitmap != 0) Win32Native.DeleteObject(hBitmap);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(2000);
        return ok;
    }

    public bool LaunchApp(string path, string? args = null, string? workingDir = null, bool asAdmin = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            Win32Native.AllowSetForegroundWindow(Win32Native.ASFW_ANY);

            if (path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                var aumid = path["shell:AppsFolder\\".Length..];
                if (Win32Native.TryActivateWindowsApp(aumid, out var actErr))
                    return true;

                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
                    return true;
                }
                catch (Exception ex2)
                {
                    LogLaunchError(path, $"{actErr}; ShellExecute fallback failed: {ex2.Message}");
                    return false;
                }
            }

            if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = path,
                    UseShellExecute = true
                });
                return true;
            }

            if (path.EndsWith(":", StringComparison.Ordinal) ||
                path.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("://", StringComparison.Ordinal))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
                return true;
            }

            var psi = new ProcessStartInfo
            {
                FileName = path,
                Arguments = args ?? "",
                UseShellExecute = true
            };
            if (!string.IsNullOrWhiteSpace(workingDir) && Directory.Exists(workingDir))
                psi.WorkingDirectory = workingDir;
            if (asAdmin)
                psi.Verb = "runas";
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            LogLaunchError(path, ex.Message);
            return false;
        }
    }

    private void LogLaunchError(string path, string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(_db.DataDirectory, "error.log"), $"[{DateTime.Now:O}] LaunchApp({path}): {message}\n");
        }
        catch { }
    }

    public (bool Ok, string Message) UninstallApp(string name, string path, string source)
    {
        try
        {
            // 1. UWP / MSIX / Microsoft Store apps
            if ((string.Equals(source, "uwp", StringComparison.OrdinalIgnoreCase) ||
                 path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)) &&
                path.Contains('!'))
            {
                var aumid = path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
                    ? path["shell:AppsFolder\\".Length..]
                    : path;
                var bang = aumid.IndexOf('!');
                if (bang > 0)
                {
                    var pfn = aumid[..bang];
                    var confirm = System.Windows.Application.Current.Dispatcher.Invoke(() =>
                        System.Windows.MessageBox.Show(
                            $"Uninstall {name}?",
                            "Uninstall Application",
                            System.Windows.MessageBoxButton.YesNo,
                            System.Windows.MessageBoxImage.Warning));

                    if (confirm != System.Windows.MessageBoxResult.Yes)
                        return (false, "Uninstall cancelled");

                    var escapedPfn = pfn.Replace("'", "''");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -NonInteractive -Command \"Get-AppxPackage | Where-Object {{ $_.PackageFamilyName -eq '{escapedPfn}' }} | Remove-AppxPackage\"",
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        proc.WaitForExit(15000);
                        if (proc.ExitCode == 0)
                            return (true, $"Uninstalled {name}");
                    }
                    Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
                    return (true, $"Opened Installed Apps for {name}");
                }
            }

            // 2. Win32 / Desktop apps via Windows Uninstall Registry keys
            var appDir = File.Exists(path) ? Path.GetDirectoryName(path) : null;
            var regUninstall = FindRegistryUninstallString(name, appDir);
            if (!string.IsNullOrWhiteSpace(regUninstall) && StartUninstallCommand(regUninstall))
                return (true, $"Launched uninstaller for {name}");

            // 3. Install directory uninstaller fallback
            if (!string.IsNullOrWhiteSpace(appDir) && Directory.Exists(appDir))
            {
                foreach (var candidate in new[] { "unins000.exe", "uninstall.exe", "Uninstall.exe", "Update.exe" })
                {
                    var exePath = Path.Combine(appDir, candidate);
                    if (!File.Exists(exePath)) continue;
                    var uArgs = candidate.Equals("Update.exe", StringComparison.OrdinalIgnoreCase) ? "--uninstall" : "";
                    Process.Start(new ProcessStartInfo { FileName = exePath, Arguments = uArgs, UseShellExecute = true });
                    return (true, $"Launched uninstaller for {name}");
                }
            }

            // 4. Final fallback: Windows Installed Apps settings
            Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
            return (true, $"Opened Windows Installed Apps for {name}");
        }
        catch (Exception ex)
        {
            LogLaunchError($"uninstall:{path}", ex.Message);
            return (false, $"Could not uninstall {name}: {ex.Message}");
        }
    }

    private static string? FindRegistryUninstallString(string appName, string? appDir)
    {
        var roots = new (Microsoft.Win32.RegistryKey Hive, string SubKey)[]
        {
            (Microsoft.Win32.Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        };

        string? bestCmd = null;
        int bestScore = 0;

        foreach (var (hive, subKeyPath) in roots)
        {
            try
            {
                using var root = hive.OpenSubKey(subKeyPath);
                if (root == null) continue;
                foreach (var subName in root.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = root.OpenSubKey(subName);
                        if (sub == null) continue;
                        var cmd = sub.GetValue("UninstallString")?.ToString();
                        if (string.IsNullOrWhiteSpace(cmd)) continue;

                        var dispName = sub.GetValue("DisplayName")?.ToString() ?? "";
                        var instLoc = sub.GetValue("InstallLocation")?.ToString() ?? "";
                        var dispIcon = sub.GetValue("DisplayIcon")?.ToString() ?? "";

                        int score = 0;
                        if (!string.IsNullOrWhiteSpace(dispName))
                        {
                            if (string.Equals(dispName, appName, StringComparison.OrdinalIgnoreCase)) score = Math.Max(score, 100);
                            else if (dispName.StartsWith(appName, StringComparison.OrdinalIgnoreCase) || appName.StartsWith(dispName, StringComparison.OrdinalIgnoreCase)) score = Math.Max(score, 75);
                            else if (dispName.Contains(appName, StringComparison.OrdinalIgnoreCase)) score = Math.Max(score, 50);
                        }

                        if (!string.IsNullOrWhiteSpace(appDir))
                        {
                            var normalizedDir = appDir.TrimEnd('\\');
                            if (!string.IsNullOrWhiteSpace(instLoc) && instLoc.TrimEnd('\\').Equals(normalizedDir, StringComparison.OrdinalIgnoreCase))
                                score = Math.Max(score, 85);
                            else if (!string.IsNullOrWhiteSpace(dispIcon) && dispIcon.Contains(normalizedDir, StringComparison.OrdinalIgnoreCase))
                                score = Math.Max(score, 70);
                        }

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCmd = cmd;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        return bestScore >= 50 ? bestCmd : null;
    }

    private static bool StartUninstallCommand(string rawCmd)
    {
        try
        {
            var cmd = rawCmd.Trim();
            if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
                cmd = cmd.Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase).Replace("/i {", "/x {");

            if (cmd.StartsWith('"'))
            {
                var closeIdx = cmd.IndexOf('"', 1);
                if (closeIdx > 1)
                {
                    var exe = cmd[1..closeIdx];
                    var rest = cmd[(closeIdx + 1)..].Trim();
                    Process.Start(new ProcessStartInfo { FileName = exe, Arguments = rest, UseShellExecute = true });
                    return true;
                }
            }

            var exeIdx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                var splitAt = exeIdx + 4;
                var exe = cmd[..splitAt].Trim().Trim('"');
                var rest = cmd[splitAt..].Trim();
                if (File.Exists(exe) || exe.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) || exe.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo { FileName = exe, Arguments = rest, UseShellExecute = true });
                    return true;
                }
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {cmd}",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public AppInfo? GetAppById(string id)
    {
        return GetApps(false).FirstOrDefault(a => a.Id == id)
            ?? DiscoverGames().FirstOrDefault(g => g.Id == id);
    }

    public string? GetOrExtractIconForExecutable(string exePath, string name)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
        return EnsureIconPng(name, exePath);
    }

    public static string[] DefaultSearchScopes()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new[]
        {
            Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private string[] GetConfiguredScopes()
    {
        var raw = _db.GetSetting("appSearchScopes");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<string[]>(raw);
                if (parsed is { Length: > 0 }) return parsed;
            }
            catch { }
        }
        return DefaultSearchScopes();
    }

    private static string ExpandScopePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var p = path.Trim();
        if (p.StartsWith("~\\", StringComparison.Ordinal) || p.StartsWith("~/", StringComparison.Ordinal))
            p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p[2..]);
        return Environment.ExpandEnvironmentVariables(p);
    }

    private static List<string> CollectLaunchers(string rootDir, int maxDepth, HashSet<string>? portableApps)
    {
        var results = new List<string>();
        var queue = new Queue<(string dir, int depth)>();
        queue.Enqueue((rootDir, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if (item is DirectoryInfo)
                    {
                        if (depth < maxDepth && (item.Attributes & FileAttributes.ReparsePoint) == 0 &&
                            !item.Name.Equals("Tombstones", StringComparison.OrdinalIgnoreCase))
                            queue.Enqueue((item.FullName, depth + 1));
                    }
                    else if (item.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                        results.Add(item.FullName);
                    else if (portableApps != null && item.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                             (item.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0)
                        portableApps.Add(item.FullName);
                }
            }
            catch { }
        }
        return results;
    }

    public List<AppInfo> DiscoverGames()
    {
        var games = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);

        // 1. Steam games (libraryfolders.vdf + appmanifest_*.acf)
        try
        {
            string? steamPath = null;
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                steamPath = key?.GetValue("SteamPath")?.ToString();
            if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
                steamPath = @"C:\Program Files (x86)\Steam";

            var libDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(steamPath))
            {
                libDirs.Add(steamPath);
                var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdfPath))
                {
                    foreach (var line in File.ReadAllLines(vdfPath))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("\"path\"", StringComparison.OrdinalIgnoreCase))
                        {
                            var parts = trimmed.Split('"');
                            if (parts.Length >= 4)
                            {
                                var lib = parts[3].Replace("\\\\", "\\");
                                if (Directory.Exists(lib)) libDirs.Add(lib);
                            }
                        }
                    }
                }
            }

            foreach (var lib in libDirs)
            {
                var steamApps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(steamApps)) continue;
                foreach (var acf in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
                {
                    try
                    {
                        string? appId = null, name = null;
                        foreach (var line in File.ReadAllLines(acf))
                        {
                            var t = line.Trim();
                            if (t.StartsWith("\"appid\"", StringComparison.OrdinalIgnoreCase))
                            {
                                var parts = t.Split('"');
                                if (parts.Length >= 4) appId = parts[3];
                            }
                            else if (t.StartsWith("\"name\"", StringComparison.OrdinalIgnoreCase))
                            {
                                var parts = t.Split('"');
                                if (parts.Length >= 4) name = parts[3];
                            }
                        }
                        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name)) continue;
                        if (name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)) continue;

                        string? iconUrl = null;
                        var cacheIcon = Path.Combine(steamPath!, "appcache", "librarycache", $"{appId}_icon.jpg");
                        if (File.Exists(cacheIcon))
                        {
                            var fileName = $"game_steam_{appId}.jpg";
                            var dest = Path.Combine(_db.IconsDirectory, fileName);
                            if (!File.Exists(dest))
                                try { File.Copy(cacheIcon, dest, true); } catch { }
                            if (File.Exists(dest))
                                iconUrl = $"https://icons.local/{fileName}";
                        }

                        games[name] = new AppInfo
                        {
                            Id = $"game:steam:{appId}",
                            Name = name,
                            Path = $"steam://rungameid/{appId}",
                            IconUrl = iconUrl,
                            Source = "game"
                        };
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 2. Epic Games manifests
        try
        {
            var epicDir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
            if (Directory.Exists(epicDir))
            {
                foreach (var itemFile in Directory.EnumerateFiles(epicDir, "*.item"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(itemFile));
                        var root = doc.RootElement;
                        var name = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() : null;
                        var ns = root.TryGetProperty("CatalogNamespace", out var cn) ? cn.GetString() : null;
                        var itemId = root.TryGetProperty("CatalogItemId", out var ci) ? ci.GetString() : null;
                        var appName = root.TryGetProperty("AppName", out var an) ? an.GetString() : null;
                        var installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;
                        var launchExe = root.TryGetProperty("LaunchExecutable", out var le) ? le.GetString() : null;

                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appName)) continue;
                        var uri = !string.IsNullOrWhiteSpace(ns) && !string.IsNullOrWhiteSpace(itemId)
                            ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString($"{ns}:{itemId}:{appName}")}?action=launch&silent=true"
                            : !string.IsNullOrWhiteSpace(installLoc) && !string.IsNullOrWhiteSpace(launchExe)
                                ? Path.Combine(installLoc, launchExe)
                                : "";
                        if (string.IsNullOrWhiteSpace(uri)) continue;

                        string? iconUrl = null;
                        if (!string.IsNullOrWhiteSpace(installLoc) && !string.IsNullOrWhiteSpace(launchExe))
                        {
                            var fullExe = Path.Combine(installLoc, launchExe);
                            if (File.Exists(fullExe))
                            {
                                var fileName = $"game_epic_{HashId(appName)}.png";
                                var outPath = Path.Combine(_db.IconsDirectory, fileName);
                                if (!File.Exists(outPath)) TryExtractIconToPng(fullExe, outPath);
                                if (File.Exists(outPath)) iconUrl = $"https://icons.local/{fileName}";
                            }
                        }

                        games[name] = new AppInfo
                        {
                            Id = $"game:epic:{HashId(appName)}",
                            Name = name,
                            Path = uri,
                            IconUrl = iconUrl,
                            Source = "game"
                        };
                    }
                    catch { }
                }
            }
        }
        catch { }

        return games.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void StartWatching()
    {
        RestartWatchers();
    }

    public void RestartWatchers()
    {
        lock (_lock)
        {
            foreach (var w in _watchers)
            {
                try { w.Dispose(); } catch { }
            }
            _watchers.Clear();

            var dirs = GetConfiguredScopes()
                .Select(ExpandScopePath)
                .Concat(new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                })
                .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var dir in dirs)
            {
                try
                {
                    var fsw = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                    };
                    fsw.Created += OnShortcutFsChanged;
                    fsw.Deleted += OnShortcutFsChanged;
                    fsw.Changed += OnShortcutFsChanged;
                    fsw.Renamed += OnShortcutFsChanged;
                    fsw.EnableRaisingEvents = true;
                    _watchers.Add(fsw);
                }
                catch { }
            }
        }
    }

    private void OnShortcutFsChanged(object sender, FileSystemEventArgs e)
    {
        try
        {
            static bool IsLauncher(string path) =>
                Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".url" or ".appref-ms" or ".exe";
            if (!IsLauncher(e.FullPath) && !(e is RenamedEventArgs renamed && IsLauncher(renamed.OldFullPath)))
                return;

            lock (_lock)
            {
                if (_watchDebounceTimer == null)
                {
                    _watchDebounceTimer = new System.Threading.Timer(_ =>
                    {
                        try
                        {
                            RefreshApps();
                        }
                        catch { }
                    }, null, 2500, Timeout.Infinite);
                }
                else
                {
                    _watchDebounceTimer.Change(2500, Timeout.Infinite);
                }
            }
        }
        catch { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { _watchDebounceTimer?.Dispose(); } catch { }
            _watchDebounceTimer = null;
            foreach (var w in _watchers)
            {
                try { w.Dispose(); } catch { }
            }
            _watchers.Clear();
        }
    }

    private static string HashId(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(bytes[..8]).ToLowerInvariant();
    }
}
