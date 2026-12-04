using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

public sealed class WslDistroDetailDto
{
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public int Version { get; set; }
    public bool IsDefault { get; set; }
    public string OsRelease { get; set; } = "";
    public string BasePath { get; set; } = "";
}

public sealed class WslInfoLineDto
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class WslOverviewDto
{
    public bool Available { get; set; }
    public string WslVersion { get; set; } = "";
    public List<WslInfoLineDto> VersionInfo { get; set; } = new();
    public List<WslDistroDetailDto> Distros { get; set; } = new();
    public string? Error { get; set; }
}

/// <summary>
/// WSL distro listing and launching. Never boots a stopped distro just to read
/// info: OS release comes from a running distro, the Lxss registry (Flavor/OsVersion)
/// or a small on-disk cache from earlier runs.
/// </summary>
public static class WslHelper
{
    private static List<WslInfoLineDto>? _versionInfo;
    private static readonly Dictionary<string, string> _osCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _osReadThisSession = new(StringComparer.OrdinalIgnoreCase);
    private static bool _osCacheLoaded;
    private static readonly object _lock = new();

    private static string CacheFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nstart77", "wsl-os-release.json");

    private static async Task<(int Exit, string Out)> RunWslAsync(string args, bool unicode, int timeoutMs)
    {
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = "wsl.exe",
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = unicode ? Encoding.Unicode : Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        if (p == null) return (-1, "");
        var readTask = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return (-1, "");
        }
        var output = (await readTask).Replace("\0", "");
        return (p.ExitCode, output);
    }

    /// <summary>Lightweight list (no OS release probing) for root search.</summary>
    public static async Task<List<WslDistroDetailDto>> ListDistrosAsync()
    {
        var list = new List<WslDistroDetailDto>();
        try
        {
            var (_, stdout) = await RunWslAsync("-l -v", unicode: true, timeoutMs: 8000);
            foreach (var rawLine in stdout.Split('\n'))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("NAME", StringComparison.OrdinalIgnoreCase)) continue;
                var isDefault = line.StartsWith('*');
                if (isDefault) line = line[1..].Trim();
                var parts = Regex.Split(line, @"\s{2,}|\t");
                if (parts.Length < 3 || !int.TryParse(parts[^1].Trim(), out var ver)) continue;
                list.Add(new WslDistroDetailDto
                {
                    Name = parts[0].Trim(),
                    State = parts[1].Trim(),
                    Version = ver,
                    IsDefault = isDefault,
                });
            }
        }
        catch { }

        var reg = ReadRegistry();
        foreach (var d in list)
        {
            if (reg.TryGetValue(d.Name, out var r))
            {
                d.BasePath = r.BasePath;
                if (string.IsNullOrEmpty(d.OsRelease)) d.OsRelease = CachedOsRelease(d.Name) ?? r.Os;
            }
            else d.OsRelease = CachedOsRelease(d.Name) ?? "";
        }
        return list;
    }

    public static async Task<WslOverviewDto> GetOverviewAsync()
    {
        var dto = new WslOverviewDto();
        try
        {
            dto.VersionInfo = await GetVersionInfoAsync();
            dto.WslVersion = dto.VersionInfo.FirstOrDefault()?.Value ?? "";
            dto.Distros = await ListDistrosAsync();
            dto.Available = dto.Distros.Count > 0 || dto.VersionInfo.Count > 0;

            // Read /etc/os-release only from distros that are already running (cheap, no boot)
            var running = dto.Distros
                .Where(d => d.State.Equals("Running", StringComparison.OrdinalIgnoreCase))
                .Where(d => { lock (_lock) return !_osReadThisSession.Contains(d.Name); })
                .ToList();
            if (running.Count > 0)
            {
                await Task.WhenAll(running.Select(async d =>
                {
                    var os = await ReadOsReleaseAsync(d.Name);
                    lock (_lock) _osReadThisSession.Add(d.Name);
                    if (!string.IsNullOrWhiteSpace(os))
                    {
                        d.OsRelease = os;
                        lock (_lock) _osCache[d.Name] = os;
                    }
                }));
                SaveOsCache();
            }
        }
        catch (Exception ex) { dto.Error = ex.Message; }
        if (!dto.Available && dto.Error == null) dto.Error = "WSL is not installed or no distros are registered";
        return dto;
    }

    private static async Task<List<WslInfoLineDto>> GetVersionInfoAsync()
    {
        if (_versionInfo != null) return _versionInfo;
        var lines = new List<WslInfoLineDto>();
        try
        {
            var (exit, stdout) = await RunWslAsync("--version", unicode: true, timeoutMs: 6000);
            if (exit == 0)
            {
                foreach (var raw in stdout.Split('\n'))
                {
                    var idx = raw.IndexOf(':');
                    if (idx <= 0) continue;
                    var label = raw[..idx].Trim();
                    var value = raw[(idx + 1)..].Trim();
                    if (label.Length > 0 && value.Length > 0) lines.Add(new WslInfoLineDto { Label = label, Value = value });
                }
            }
        }
        catch { }
        _versionInfo = lines;
        return lines;
    }

    private static async Task<string> ReadOsReleaseAsync(string name)
    {
        try
        {
            var (exit, stdout) = await RunWslAsync($"-d \"{name}\" --exec cat /etc/os-release", unicode: false, timeoutMs: 3000);
            if (exit != 0 || string.IsNullOrWhiteSpace(stdout)) return "";
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in stdout.Split('\n'))
            {
                var i = raw.IndexOf('=');
                if (i <= 0) continue;
                kv[raw[..i].Trim()] = raw[(i + 1)..].Trim().Trim('"', '\'');
            }
            kv.TryGetValue("NAME", out var n);
            kv.TryGetValue("VERSION_ID", out var v);
            kv.TryGetValue("PRETTY_NAME", out var pretty);
            if (!string.IsNullOrWhiteSpace(n) && !string.IsNullOrWhiteSpace(v))
                return $"{n} {v}"; // "Ubuntu" + "24.04" -> "Ubuntu 24.04"
            return pretty ?? n ?? "";
        }
        catch { return ""; }
    }

    private sealed record RegInfo(string BasePath, string Os);

    private static Dictionary<string, RegInfo> ReadRegistry()
    {
        var map = new Dictionary<string, RegInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (lxss == null) return map;
            foreach (var sub in lxss.GetSubKeyNames())
            {
                using var k = lxss.OpenSubKey(sub);
                if (k?.GetValue("DistributionName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                var basePath = (k.GetValue("BasePath") as string ?? "").Replace(@"\\?\", "");
                var flavor = k.GetValue("Flavor") as string ?? "";
                var osVer = k.GetValue("OsVersion") as string ?? "";
                var os = "";
                if (!string.IsNullOrWhiteSpace(flavor))
                {
                    os = char.ToUpperInvariant(flavor[0]) + flavor[1..];
                    if (!string.IsNullOrWhiteSpace(osVer)) os += " " + osVer;
                }
                map[name] = new RegInfo(basePath, os);
            }
        }
        catch { }
        return map;
    }

    private static string? CachedOsRelease(string name)
    {
        lock (_lock)
        {
            if (!_osCacheLoaded)
            {
                _osCacheLoaded = true;
                try
                {
                    if (File.Exists(CacheFile))
                    {
                        var data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(CacheFile));
                        if (data != null) foreach (var (k, v) in data) _osCache[k] = v;
                    }
                }
                catch { }
            }
            return _osCache.TryGetValue(name, out var os) && !string.IsNullOrWhiteSpace(os) ? os : null;
        }
    }

    private static void SaveOsCache()
    {
        try
        {
            Dictionary<string, string> snapshot;
            lock (_lock) snapshot = new Dictionary<string, string>(_osCache);
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(snapshot));
        }
        catch { }
    }

    // ---------- Actions ----------

    private static string Q(string s) => "\"" + s.Replace("\"", "") + "\"";

    public static async Task<(bool Ok, string Message)> RunActionAsync(string name, string action)
    {
        if (action != "shutdown" && string.IsNullOrWhiteSpace(name)) return (false, "Missing distro name");
        // WSL distro names are [A-Za-z0-9._-]; anything else would end up unescaped in a cmd.exe / wt.exe command line.
        if (action != "shutdown" && !Regex.IsMatch(name, @"^[A-Za-z0-9._\-]+$")) return (false, $"Invalid distro name: {name}");
        try
        {
            switch (action)
            {
                case "open":
                    {
                        var wt = AiCliLauncher.ResolveWindowsTerminal();
                        if (wt != null)
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo
                                {
                                    FileName = wt,
                                    Arguments = $"-w 0 nt --title {Q(name.Replace(";", ""))} wsl.exe -d {Q(name)} --cd ~",
                                    UseShellExecute = true,
                                });
                                return (true, $"Opened {name}");
                            }
                            catch { }
                        }
                        Process.Start(new ProcessStartInfo { FileName = "wsl.exe", Arguments = $"-d {Q(name)} --cd ~", UseShellExecute = true });
                        return (true, $"Opened {name}");
                    }
                case "explorer":
                    {
                        var path = $@"\\wsl$\{name}\home";
                        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = Q(path), UseShellExecute = true });
                        return (true, $"Opened {path}");
                    }
                case "vscode":
                    {
                        var code = AiCliLauncher.ResolveExecutable("code", new[]
                        {
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft VS Code", "bin"),
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft VS Code", "bin"),
                        });
                        if (code == null) return (false, "VS Code (code) not found on PATH");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = $"/d /s /c \"{Q(code)} --remote wsl+{name}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                        });
                        return (true, $"Opening {name} in VS Code...");
                    }
                case "setDefault":
                    {
                        var (exit, _) = await RunWslAsync($"--set-default {Q(name)}", unicode: true, timeoutMs: 8000);
                        return exit == 0 ? (true, $"{name} is now the default distro") : (false, $"Could not set {name} as default");
                    }
                case "terminate":
                    {
                        var (exit, _) = await RunWslAsync($"--terminate {Q(name)}", unicode: true, timeoutMs: 10000);
                        return exit == 0 ? (true, $"Terminated {name}") : (false, $"Could not terminate {name}");
                    }
                case "shutdown":
                    {
                        var (exit, _) = await RunWslAsync("--shutdown", unicode: true, timeoutMs: 20000);
                        return exit == 0 ? (true, "WSL shut down") : (false, "WSL shutdown failed");
                    }
            }
        }
        catch (Exception ex) { return (false, ex.Message); }
        return (false, $"Unknown action: {action}");
    }
}
