using Microsoft.Data.Sqlite;
using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class ProjectEntryDto
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Source { get; set; } = "VS Code";
    public string? Branch { get; set; }
}

public sealed class DiskDriveDto
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public double TotalGb { get; set; }
    public double FreeGb { get; set; }
    public int UsedPercent { get; set; }
}

public sealed class SystemDashboardDto
{
    public string MachineName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public int CpuCores { get; set; }
    public double TotalRamGb { get; set; }
    public double UsedRamGb { get; set; }
    public int RamUsedPercent { get; set; }
    public string Uptime { get; set; } = "";
    public int? BatteryPercent { get; set; }
    public bool? BatteryCharging { get; set; }
    public List<DiskDriveDto> Drives { get; set; } = new();
}

public static class PowerFeaturesHelper
{
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);

    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
    private const byte VK_MEDIA_PREV_TRACK = 0xB1;
    private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static bool SendMediaKey(string action)
    {
        byte vk = action.ToLowerInvariant() switch
        {
            "play-pause" or "toggle" => VK_MEDIA_PLAY_PAUSE,
            "next" => VK_MEDIA_NEXT_TRACK,
            "prev" or "previous" => VK_MEDIA_PREV_TRACK,
            _ => 0
        };
        if (vk == 0) return false;
        keybd_event(vk, 0, 0, 0);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, 0);
        return true;
    }

    public static SystemDashboardDto GetSystemDashboard()
    {
        var dto = new SystemDashboardDto
        {
            MachineName = Environment.MachineName,
            OsVersion = Environment.OSVersion.VersionString,
            CpuCores = Environment.ProcessorCount,
        };

        try
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem))
            {
                dto.TotalRamGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1);
                var usedBytes = mem.ullTotalPhys - mem.ullAvailPhys;
                dto.UsedRamGb = Math.Round(usedBytes / (1024.0 * 1024.0 * 1024.0), 1);
                dto.RamUsedPercent = (int)mem.dwMemoryLoad;
            }
        }
        catch { }

        try
        {
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            dto.Uptime = $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m";
        }
        catch { }

        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1.0f &&
                (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0)
            {
                dto.BatteryPercent = (int)Math.Round(ps.BatteryLifePercent * 100);
                dto.BatteryCharging = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            }
        }
        catch { }

        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                var totalGb = Math.Round(d.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
                var freeGb = Math.Round(d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
                var usedPct = totalGb > 0 ? (int)Math.Round(((totalGb - freeGb) / totalGb) * 100) : 0;
                dto.Drives.Add(new DiskDriveDto
                {
                    Name = d.Name.TrimEnd('\\'),
                    Label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel,
                    TotalGb = totalGb,
                    FreeGb = freeGb,
                    UsedPercent = usedPct
                });
            }
        }
        catch { }

        return dto;
    }

    public static List<ProjectEntryDto> DiscoverProjects()
    {
        var results = new List<ProjectEntryDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Read recent workspaces from VS Code, Cursor, and Windsurf state.vscdb
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var editors = new (string Label, string DbPath)[]
        {
            ("VS Code", Path.Combine(appData, "Code", "User", "globalStorage", "state.vscdb")),
            ("Cursor", Path.Combine(appData, "Cursor", "User", "globalStorage", "state.vscdb")),
            ("Windsurf", Path.Combine(appData, "Windsurf", "User", "globalStorage", "state.vscdb")),
        };

        foreach (var (label, dbPath) in editors)
        {
            if (!File.Exists(dbPath)) continue;
            try
            {
                using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;");
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT value FROM ItemTable WHERE key = 'history.recentlyOpenedPathsList' LIMIT 1;";
                var raw = cmd.ExecuteScalar()?.ToString();
                if (string.IsNullOrWhiteSpace(raw)) continue;

                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var entry in entries.EnumerateArray())
                {
                    string? uriStr = null;
                    if (entry.TryGetProperty("folderUri", out var fu)) uriStr = fu.GetString();
                    else if (entry.TryGetProperty("workspace", out var ws) && ws.TryGetProperty("configPath", out var cp)) uriStr = cp.GetString();
                    if (string.IsNullOrWhiteSpace(uriStr) || !uriStr.StartsWith("file:///", StringComparison.OrdinalIgnoreCase)) continue;

                    var localPath = Uri.UnescapeDataString(uriStr["file:///".Length..]).Replace('/', Path.DirectorySeparatorChar);
                    if (localPath.Length >= 2 && localPath[1] == ':' && char.IsLower(localPath[0]))
                        localPath = char.ToUpperInvariant(localPath[0]) + localPath[1..];
                    if (!Directory.Exists(localPath) && !File.Exists(localPath)) continue;
                    if (!seen.Add(localPath)) continue;

                    results.Add(new ProjectEntryDto
                    {
                        Name = Path.GetFileName(localPath.TrimEnd(Path.DirectorySeparatorChar)),
                        Path = localPath,
                        Source = label,
                        Branch = ReadGitBranch(localPath)
                    });
                }
            }
            catch { }
        }

        // 2. Scan top-level Git repos in %USERPROFILE% and common dev folders
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var scanRoots = new[]
        {
            userHome,
            Path.Combine(userHome, "Projects"),
            Path.Combine(userHome, "repos"),
            Path.Combine(userHome, "source", "repos"),
            Path.Combine(userHome, "dev"),
            Path.Combine(userHome, "Desktop"),
        };

        foreach (var root in scanRoots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith('.') || name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Directory.Exists(Path.Combine(dir, ".git"))) continue;
                    if (!seen.Add(dir)) continue;

                    results.Add(new ProjectEntryDto
                    {
                        Name = name,
                        Path = dir,
                        Source = "Git Repo",
                        Branch = ReadGitBranch(dir)
                    });
                }
            }
            catch { }
        }

        return results;
    }

    private static string? ReadGitBranch(string dir)
    {
        try
        {
            var headFile = Path.Combine(dir, ".git", "HEAD");
            if (!File.Exists(headFile)) return null;
            var text = File.ReadAllText(headFile).Trim();
            const string prefix = "ref: refs/heads/";
            return text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : text[..Math.Min(7, text.Length)];
        }
        catch { return null; }
    }

    public static bool OpenProject(string path, string editor = "code")
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (editor == "terminal")
            {
                var dir = File.Exists(path) ? (Path.GetDirectoryName(path) ?? path) : path;
                // A trailing backslash would escape the closing quote ("C:\" -> C:"); wt also treats ';' as a separator.
                dir = dir.TrimEnd('\\', '/');
                if (dir.Length == 2 && dir[1] == ':') dir += "\\.";
                Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"-d \"{dir.Replace(";", "\\;")}\"", UseShellExecute = true });
                return true;
            }
            if (editor == "explorer")
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
                return true;
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {editor} \"{path}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static ProcessStartInfo CommandPromptStartInfo(string command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.IndexOfAny(['\0', '\r', '\n']) >= 0)
            throw new ArgumentException("Enter one command line.", nameof(command));

        // cmd /S strips exactly the outer quotes. Preserve the user's own quoting and pipes.
        // The launcher is a GUI process, so Windows creates a console for this child.
        return new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/D /S /K \"{command}\"",
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
            CreateNoWindow = false
        };
    }

    public static async Task<ScriptRunResultDto> RunQuickShellAsync(string command)
    {
        var sw = Stopwatch.StartNew();
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (p == null) return new ScriptRunResultDto { ExitCode = 1, Stderr = "Failed to start PowerShell." };
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderrTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        sw.Stop();
        return new ScriptRunResultDto
        {
            ExitCode = p.ExitCode,
            Stdout = await stdoutTask,
            Stderr = await stderrTask,
            DurationMs = sw.ElapsedMilliseconds
        };
    }
}
