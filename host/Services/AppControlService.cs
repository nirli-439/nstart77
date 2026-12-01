using Microsoft.Data.Sqlite;
using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class AppControlService : IDisposable
{
    private readonly DatabaseService _db;
    private readonly AppScannerService _apps;
    private readonly object _lock = new();

    // CPU calculation state
    private long _prevSysTotal;
    private readonly Dictionary<int, TimeSpan> _prevProcCpu = new();
    private readonly Dictionary<int, (string Name, string? Company, string? Path)> _knownProcs = new();
    private readonly HashSet<int> _suspendedPids = new();
    private readonly HashSet<int> _ecoPids = new();
    private readonly List<AppControlEventDto> _liveEvents = new();
    private readonly System.Threading.Timer _watcherTimer;
    private int _polling;

    private static string ExternalAppControlDb => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "AppControl",
        "app_data.db");

    public AppControlService(DatabaseService db, AppScannerService apps)
    {
        _db = db;
        _apps = apps;
        Win32Native.GetSystemTimes(out _, out long k, out long u);
        _prevSysTotal = k + u;
        SeedKnownProcesses();
        _watcherTimer = new System.Threading.Timer(_ => PollProcessEvents(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    private void SeedKnownProcesses()
    {
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id <= 4) continue;
                _knownProcs[p.Id] = (p.ProcessName, null, null);
                try { _prevProcCpu[p.Id] = p.TotalProcessorTime; } catch { }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    private void PollProcessEvents()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            HashSet<int> knownSnapshot;
            lock (_lock) knownSnapshot = new HashSet<int>(_knownProcs.Keys);

            var current = new Dictionary<int, (string Name, string? Company, string? Path)>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4) continue;
                    if (knownSnapshot.Contains(p.Id))
                    {
                        // Already tracked — skip expensive MainModule & FileVersionInfo disk reads
                        current[p.Id] = (p.ProcessName, null, null);
                        continue;
                    }
                    string? path = null;
                    string? company = null;
                    try
                    {
                        path = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(path))
                            company = FileVersionInfo.GetVersionInfo(path).CompanyName;
                    }
                    catch { }
                    current[p.Id] = (p.ProcessName, company, path);
                }
                catch { }
                finally { p.Dispose(); }
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_lock)
            {
                foreach (var kv in current)
                {
                    if (!_knownProcs.ContainsKey(kv.Key))
                    {
                        AddEventLocked(new AppControlEventDto
                        {
                            Timestamp = now,
                            Kind = "started",
                            Name = kv.Value.Name,
                            Company = kv.Value.Company,
                            Pid = kv.Key,
                            Path = kv.Value.Path,
                            Source = "live"
                        });
                    }
                }

                foreach (var kv in _knownProcs)
                {
                    if (!current.ContainsKey(kv.Key))
                    {
                        _suspendedPids.Remove(kv.Key);
                        _ecoPids.Remove(kv.Key);
                        _prevProcCpu.Remove(kv.Key);
                        AddEventLocked(new AppControlEventDto
                        {
                            Timestamp = now,
                            Kind = "exited",
                            Name = kv.Value.Name,
                            Company = kv.Value.Company,
                            Pid = kv.Key,
                            Path = kv.Value.Path,
                            Source = "live"
                        });
                    }
                }

                foreach (var kv in current)
                {
                    if (!_knownProcs.ContainsKey(kv.Key))
                        _knownProcs[kv.Key] = kv.Value;
                }
                foreach (var dead in _knownProcs.Keys.Where(k => !current.ContainsKey(k)).ToList())
                    _knownProcs.Remove(dead);
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private void AddEventLocked(AppControlEventDto evt)
    {
        _liveEvents.Insert(0, evt);
        if (_liveEvents.Count > 200)
            _liveEvents.RemoveRange(200, _liveEvents.Count - 200);
    }

    public AppControlSnapshotDto GetSnapshot()
    {
        var snap = new AppControlSnapshotDto();

        // System Memory
        var ms = new Win32Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Native.MEMORYSTATUSEX>() };
        if (Win32Native.GlobalMemoryStatusEx(ref ms))
        {
            snap.MemoryTotalGb = Math.Round(ms.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1);
            var used = ms.ullTotalPhys - ms.ullAvailPhys;
            snap.MemoryUsedGb = Math.Round(used / (1024.0 * 1024.0 * 1024.0), 1);
            snap.MemoryLoadPercent = (int)ms.dwMemoryLoad;
        }

        // System CPU time delta
        Win32Native.GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
        long sysTotalNow = kernelTime + userTime;
        long sysDelta;
        lock (_lock)
        {
            sysDelta = Math.Max(1, sysTotalNow - _prevSysTotal);
            _prevSysTotal = sysTotalNow;
        }

        var tcpMap = Win32Native.GetTcpConnectionsByPid();
        var blockedPaths = LoadStoredRules()
            .Where(r => r.Enabled && r.Action == "block-net" && !string.IsNullOrWhiteSpace(r.ExecutablePath))
            .Select(r => r.ExecutablePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var groups = new Dictionary<string, AppControlAppDto>(StringComparer.OrdinalIgnoreCase);
        double totalCpuPct = 0;
        int totalProcs = 0;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id <= 4) continue;
                totalProcs++;

                string? exePath = null;
                try { exePath = p.MainModule?.FileName; } catch { }

                double cpuPct = 0;
                try
                {
                    var cpuNow = p.TotalProcessorTime;
                    lock (_lock)
                    {
                        if (_prevProcCpu.TryGetValue(p.Id, out var cpuPrev))
                        {
                            var deltaTicks = Math.Max(0, (cpuNow - cpuPrev).Ticks);
                            cpuPct = Math.Min(100.0, (deltaTicks * 100.0) / sysDelta);
                        }
                        _prevProcCpu[p.Id] = cpuNow;
                    }
                }
                catch { }

                totalCpuPct += cpuPct;
                double memMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1);
                int threads = 0;
                try { threads = p.Threads.Count; } catch { }
                string prio = "Normal";
                try { prio = p.PriorityClass.ToString(); } catch { }

                var groupKey = !string.IsNullOrWhiteSpace(exePath) ? exePath : p.ProcessName;
                if (!groups.TryGetValue(groupKey, out var app))
                {
                    string displayName = p.ProcessName;
                    string? company = null;
                    string? version = null;
                    if (!string.IsNullOrWhiteSpace(exePath))
                    {
                        try
                        {
                            var vi = FileVersionInfo.GetVersionInfo(exePath);
                            if (!string.IsNullOrWhiteSpace(vi.ProductName)) displayName = vi.ProductName.Trim();
                            else if (!string.IsNullOrWhiteSpace(vi.FileDescription)) displayName = vi.FileDescription.Trim();
                            company = string.IsNullOrWhiteSpace(vi.CompanyName) ? null : vi.CompanyName.Trim();
                            version = string.IsNullOrWhiteSpace(vi.FileVersion) ? null : vi.FileVersion.Trim();
                        }
                        catch { }
                    }

                    var iconUrl = !string.IsNullOrWhiteSpace(exePath)
                        ? _apps.GetOrExtractIconForExecutable(exePath, displayName)
                        : null;

                    app = new AppControlAppDto
                    {
                        Key = groupKey,
                        Name = displayName,
                        ProcessName = p.ProcessName,
                        Company = company,
                        Version = version,
                        ExecutablePath = exePath,
                        IconUrl = iconUrl,
                        Priority = prio,
                        IsFirewallBlocked = !string.IsNullOrWhiteSpace(exePath) && blockedPaths.Contains(exePath)
                    };
                    groups[groupKey] = app;
                }

                app.Pids.Add(p.Id);
                app.ProcessCount++;
                app.CpuPercent = Math.Round(app.CpuPercent + cpuPct, 1);
                app.MemoryMb = Math.Round(app.MemoryMb + memMb, 1);
                app.Threads += threads;

                if (p.MainWindowHandle != 0 && app.MainHwnd == 0)
                {
                    app.MainHwnd = p.MainWindowHandle.ToInt64();
                    if (!string.IsNullOrWhiteSpace(p.MainWindowTitle))
                        app.WindowTitle = p.MainWindowTitle;
                }

                lock (_lock)
                {
                    if (_suspendedPids.Contains(p.Id)) app.IsSuspended = true;
                    if (_ecoPids.Contains(p.Id)) app.IsEcoMode = true;
                }

                if (tcpMap.TryGetValue(p.Id, out var conns))
                {
                    foreach (var c in conns)
                    {
                        if (app.Connections.Count >= 50) break;
                        app.Connections.Add(new AppControlConnDto
                        {
                            RemoteAddress = c.RemoteAddress,
                            RemotePort = c.RemotePort,
                            State = c.State
                        });
                    }
                }
            }
            catch { }
            finally { p.Dispose(); }
        }

        snap.CpuPercent = Math.Round(Math.Clamp(totalCpuPct, 0, 100), 1);
        snap.TotalProcesses = totalProcs;
        snap.TotalConnections = tcpMap.Values.Sum(l => l.Count);
        snap.Apps = groups.Values
            .OrderByDescending(a => a.MainHwnd != 0)
            .ThenByDescending(a => a.CpuPercent > 1 ? a.CpuPercent : 0)
            .ThenByDescending(a => a.MemoryMb)
            .Take(220)
            .ToList();

        return snap;
    }

    public (bool Ok, string Message) SuspendOrResume(int[] pids, bool suspend)
    {
        int changed = 0;
        foreach (var pid in pids)
        {
            nint h = Win32Native.OpenProcess(Win32Native.PROCESS_SUSPEND_RESUME, false, pid);
            if (h == 0) continue;
            try
            {
                int hr = suspend ? Win32Native.NtSuspendProcess(h) : Win32Native.NtResumeProcess(h);
                if (hr == 0)
                {
                    changed++;
                    lock (_lock)
                    {
                        if (suspend) _suspendedPids.Add(pid);
                        else _suspendedPids.Remove(pid);
                    }
                }
            }
            finally { Win32Native.CloseHandle(h); }
        }
        if (changed == 0) return (false, "Access denied by Windows for system/protected process");
        return (true, suspend ? $"Suspended ({changed} proc)" : $"Resumed ({changed} proc)");
    }

    public (bool Ok, string Message) SetPriority(int[] pids, string priority)
    {
        if (!Enum.TryParse<ProcessPriorityClass>(priority, true, out var prioClass))
            return (false, $"Invalid priority: {priority}");

        int changed = 0;
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.PriorityClass = prioClass;
                changed++;
            }
            catch { }
        }
        return changed > 0
            ? (true, $"Priority set to {prioClass}")
            : (false, "Access denied setting process priority");
    }

    public (bool Ok, string Message) SetEfficiencyMode(int[] pids, bool enable)
    {
        int changed = 0;
        var state = new Win32Native.PROCESS_POWER_THROTTLING_STATE
        {
            Version = Win32Native.PROCESS_POWER_THROTTLING_CURRENT_VERSION,
            ControlMask = Win32Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            StateMask = enable ? Win32Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
        };
        int sz = System.Runtime.InteropServices.Marshal.SizeOf<Win32Native.PROCESS_POWER_THROTTLING_STATE>();

        foreach (var pid in pids)
        {
            nint h = Win32Native.OpenProcess(Win32Native.PROCESS_SET_INFORMATION, false, pid);
            if (h == 0) continue;
            try
            {
                if (Win32Native.SetProcessInformation(h, Win32Native.ProcessPowerThrottling, ref state, sz))
                {
                    changed++;
                    lock (_lock)
                    {
                        if (enable) _ecoPids.Add(pid);
                        else _ecoPids.Remove(pid);
                    }
                }
            }
            finally { Win32Native.CloseHandle(h); }
        }
        return changed > 0
            ? (true, enable ? "Efficiency Mode enabled" : "Efficiency Mode disabled")
            : (false, "Could not toggle Efficiency Mode");
    }

    public (bool Ok, string Message) SetFirewallBlock(string name, string exePath, bool block)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return (false, "Executable path unavailable for firewall rule");

        var ruleName = $"RaycastAppControl_{Path.GetFileNameWithoutExtension(exePath)}";
        var escapedExe = exePath.Replace("\"", "");
        var cmdArgs = block
            ? $"advfirewall firewall add rule name=\"{ruleName}\" dir=out action=block program=\"{escapedExe}\" enable=yes"
            : $"advfirewall firewall delete rule name=\"{ruleName}\"";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = cmdArgs,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(8000);
        }
        catch (Exception ex)
        {
            return (false, $"Firewall update cancelled: {ex.Message}");
        }

        var rules = LoadStoredRules();
        rules.RemoveAll(r => r.ExecutablePath.Equals(exePath, StringComparison.OrdinalIgnoreCase) && r.Action == "block-net");
        if (block)
        {
            rules.Add(new AppControlRuleDto
            {
                Id = ruleName,
                Name = name,
                ExecutablePath = exePath,
                Action = "block-net",
                Value = "Blocked (Outbound)",
                Enabled = true,
                Source = "raycast"
            });
        }
        SaveStoredRules(rules);
        return (true, block ? $"Blocked network for {name}" : $"Unblocked network for {name}");
    }

    public int KillApp(int[] pids)
    {
        int killed = 0;
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill(entireProcessTree: true);
                killed++;
            }
            catch { }
        }
        return killed;
    }

    public List<AppControlEventDto> GetEvents()
    {
        var list = new List<AppControlEventDto>();
        lock (_lock)
            list.AddRange(_liveEvents);

        // Also include recent history events from C:\ProgramData\AppControl\app_data.db when present
        try
        {
            if (File.Exists(ExternalAppControlDb))
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"rcp_appc_{Guid.NewGuid():N}.db");
                try
                {
                    using (var src = new FileStream(ExternalAppControlDb, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                        src.CopyTo(dst);

                    using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"
                        SELECT h.timestamp, h.event_type, b.name, b.company, b.filename
                        FROM history h
                        LEFT JOIN binary b ON h.binary_id = b.id
                        ORDER BY h.timestamp DESC LIMIT 40";
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var ts = r.IsDBNull(0) ? 0L : r.GetInt64(0);
                        var ev = r.IsDBNull(1) ? 0 : r.GetInt32(1);
                        var bName = r.IsDBNull(2) ? "Process" : r.GetString(2);
                        var comp = r.IsDBNull(3) ? null : r.GetString(3);
                        var fname = r.IsDBNull(4) ? null : r.GetString(4);

                        long ms = ts > 1_000_000_000_000_000L ? ts / 1000L : ts * 1000L;
                        list.Add(new AppControlEventDto
                        {
                            Timestamp = ms,
                            Kind = ev == 0 ? "started" : "exited",
                            Name = bName,
                            Company = comp,
                            Path = fname,
                            Source = "appcontrol-db"
                        });
                    }
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }
        catch { }

        return list.OrderByDescending(e => e.Timestamp).Take(120).ToList();
    }

    public List<AppControlRuleDto> GetRules()
    {
        var list = LoadStoredRules();

        // Also surface rules stored in C:\ProgramData\AppControl\app_data.db when present
        try
        {
            if (File.Exists(ExternalAppControlDb))
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"rcp_appc_rules_{Guid.NewGuid():N}.db");
                try
                {
                    using (var src = new FileStream(ExternalAppControlDb, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                        src.CopyTo(dst);

                    using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT r.id, r.rule_type, ri.target, ri.action FROM rule r JOIN rule_item ri ON r.id = ri.rule_id";
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var id = r.GetInt32(0);
                        var rtype = r.IsDBNull(1) ? "" : r.GetValue(1).ToString() ?? "";
                        var target = r.IsDBNull(2) ? "" : r.GetValue(2).ToString() ?? "";
                        var action = r.IsDBNull(3) ? "" : r.GetValue(3).ToString() ?? "";
                        list.Add(new AppControlRuleDto
                        {
                            Id = $"appcdb:{id}",
                            Name = string.IsNullOrWhiteSpace(target) ? $"Rule #{id}" : Path.GetFileName(target),
                            ExecutablePath = target,
                            Action = string.IsNullOrWhiteSpace(rtype) ? "rule" : rtype,
                            Value = string.IsNullOrWhiteSpace(action) ? "Configured" : action,
                            Enabled = true,
                            Source = "appcontrol-db"
                        });
                    }
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }
        catch { }

        return list;
    }

    public List<StartupAppDto> GetStartupApps()
    {
        var list = new List<StartupAppDto>();
        var hives = new (Microsoft.Win32.RegistryKey Hive, string Loc, string Path)[]
        {
            (Microsoft.Win32.Registry.CurrentUser, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run"),
            (Microsoft.Win32.Registry.LocalMachine, "HKLM", @"Software\Microsoft\Windows\CurrentVersion\Run"),
        };

        foreach (var (hive, loc, path) in hives)
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                if (key == null) continue;
                foreach (var valName in key.GetValueNames())
                {
                    var cmd = key.GetValue(valName)?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(valName)) continue;
                    list.Add(new StartupAppDto
                    {
                        Name = valName,
                        Command = cmd,
                        Location = loc,
                        Enabled = true
                    });
                }
            }
            catch { }
        }

        return list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public (bool Ok, string Message) RemoveStartupApp(string location, string name)
    {
        try
        {
            var hive = string.Equals(location, "HKLM", StringComparison.OrdinalIgnoreCase)
                ? Microsoft.Win32.Registry.LocalMachine
                : Microsoft.Win32.Registry.CurrentUser;
            using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return (false, "Startup registry key unavailable");
            key.DeleteValue(name, throwOnMissingValue: false);
            return (true, $"Removed {name} from Startup");
        }
        catch (Exception ex)
        {
            return (false, $"Access denied removing startup item: {ex.Message}");
        }
    }

    private List<AppControlRuleDto> LoadStoredRules()
    {
        var raw = _db.GetSetting("appcontrolRules");
        if (string.IsNullOrWhiteSpace(raw)) return new List<AppControlRuleDto>();
        try
        {
            return JsonSerializer.Deserialize<List<AppControlRuleDto>>(raw) ?? new List<AppControlRuleDto>();
        }
        catch
        {
            return new List<AppControlRuleDto>();
        }
    }

    private void SaveStoredRules(List<AppControlRuleDto> rules)
    {
        _db.SetSetting("appcontrolRules", JsonSerializer.Serialize(rules));
    }

    public void Dispose()
    {
        _watcherTimer.Dispose();
    }
}
