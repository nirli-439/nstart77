using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RaycastPersonal.Services;

/// <summary>
/// Data for the Task Manager add-on window: processes with CPU % (from processor-time deltas between snapshots),
/// memory, threads, plus CPU / memory totals. End task (optionally the whole tree) and open file location.
/// </summary>
public sealed class TaskManagerService
{
    public static TaskManagerService Current { get; } = new();

    private sealed record Sample(DateTime StartTime, TimeSpan Cpu);

    private readonly object _gate = new();
    private Dictionary<int, Sample> _prev = new();
    private DateTime _prevAt = DateTime.MinValue;
    private ulong _prevIdle, _prevKernel, _prevUser;
    private readonly Dictionary<(int, DateTime), string> _pathCache = new();

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low; public uint High; public readonly ulong Value => ((ulong)High << 32) | Low; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint h);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder name, ref int size);

    private static string? ImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    public object GetSnapshot()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var wall = _prevAt == DateTime.MinValue ? 0 : (now - _prevAt).TotalMilliseconds;
            var cores = Math.Max(1, Environment.ProcessorCount);
            var next = new Dictionary<int, Sample>();
            var rows = new List<object>();
            int threads = 0;
            var alive = new HashSet<(int, DateTime)>();

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4) continue;
                    DateTime start = DateTime.MinValue;
                    TimeSpan cpu = TimeSpan.Zero;
                    bool cpuKnown = false;
                    try { start = p.StartTime; cpu = p.TotalProcessorTime; cpuKnown = true; } catch { }

                    double cpuPct = 0;
                    if (cpuKnown)
                    {
                        next[p.Id] = new Sample(start, cpu);
                        if (wall > 0 && _prev.TryGetValue(p.Id, out var old) && old.StartTime == start)
                            cpuPct = Math.Clamp((cpu - old.Cpu).TotalMilliseconds / wall / cores * 100.0, 0, 100);
                    }

                    string? path = null;
                    if (start != DateTime.MinValue)
                    {
                        var key = (p.Id, start);
                        alive.Add(key);
                        if (!_pathCache.TryGetValue(key, out path))
                        {
                            path = ImagePath(p.Id) ?? "";
                            _pathCache[key] = path;
                        }
                    }

                    int th = 0;
                    try { th = p.Threads.Count; } catch { }
                    threads += th;

                    string title = "";
                    try { title = p.MainWindowTitle ?? ""; } catch { }

                    rows.Add(new
                    {
                        pid = p.Id,
                        name = p.ProcessName,
                        title,
                        cpu = Math.Round(cpuPct, 1),
                        memoryMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1),
                        threads = th,
                        path = path ?? "",
                        isApp = title.Length > 0,
                        accessDenied = !cpuKnown,
                    });
                }
                catch { }
                finally { p.Dispose(); }
            }

            // Drop cached paths of exited processes.
            foreach (var k in _pathCache.Keys.Where(k => !alive.Contains(k)).ToList()) _pathCache.Remove(k);
            _prev = next;
            _prevAt = now;

            double cpuTotal = 0;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                if (_prevKernel != 0)
                {
                    var dIdle = idle.Value - _prevIdle;
                    var dTotal = (kernel.Value - _prevKernel) + (user.Value - _prevUser); // kernel time includes idle
                    if (dTotal > 0) cpuTotal = Math.Clamp((1.0 - (double)dIdle / dTotal) * 100.0, 0, 100);
                }
                _prevIdle = idle.Value; _prevKernel = kernel.Value; _prevUser = user.Value;
            }

            double memTotalGb = 0, memUsedGb = 0; int memPct = 0;
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem))
            {
                memTotalGb = Math.Round(mem.ullTotalPhys / 1073741824.0, 1);
                memUsedGb = Math.Round((mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0, 1);
                memPct = (int)mem.dwMemoryLoad;
            }

            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            return new
            {
                processes = rows,
                cpuTotal = Math.Round(cpuTotal, 1),
                cores,
                memTotalGb,
                memUsedGb,
                memPercent = memPct,
                processCount = rows.Count,
                threadCount = threads,
                uptime = $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m",
                machine = Environment.MachineName,
            };
        }
    }

    public (bool ok, string message) EndTask(int pid, bool tree)
    {
        if (pid <= 4) return (false, "That is a system process");
        if (pid == Environment.ProcessId) return (false, "That is nstart77 itself: quit it from the tray icon instead");
        try
        {
            using var p = Process.GetProcessById(pid);
            var name = p.ProcessName;
            p.Kill(entireProcessTree: tree);
            return (true, tree ? $"Ended {name} and its child processes" : $"Ended {name}");
        }
        catch (ArgumentException) { return (true, "The process already exited"); }
        catch (System.ComponentModel.Win32Exception) { return (false, "Access denied: that process belongs to Windows or an administrator"); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public (bool ok, string message) OpenLocation(int pid)
    {
        var path = ImagePath(pid);
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return (false, "Can't find that process's file (access denied or it exited)");
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            return (true, "");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>Opens the real Windows Task Manager, bypassing our Ctrl+Shift+Esc takeover.</summary>
    public static (bool ok, string message) OpenWindowsTaskManager()
    {
        try
        {
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
            return (true, "");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
