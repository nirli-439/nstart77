using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

/// <summary>
/// Backs the "Recommended App Packs" view: detects which curated packages are already
/// installed and installs selected ones one at a time (winget first, Chocolatey fallback),
/// streaming per-app progress back to the UI as "apppacks:progress" bridge events.
/// </summary>
public sealed class AppPackService
{
    private static readonly Regex SafeIdRegex = new(@"^[A-Za-z0-9._+\-]+$", RegexOptions.Compiled);

    // winget exit codes that mean "nothing to do, it's already there"
    private const int WingetAlreadyInstalled = unchecked((int)0x8A150061);
    private const int WingetNoApplicableUpgrade = unchecked((int)0x8A15002B);
    private const int WingetUpdateNotApplicable = unchecked((int)0x8A150101);
    private const int WingetNoPackageFound = unchecked((int)0x8A150014);

    private readonly SemaphoreSlim _installLock = new(1, 1);
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private readonly object _cacheGate = new();
    private HashSet<string>? _installedCache;
    private DateTime _installedCacheAt = DateTime.MinValue;

    public async Task<object?> HandleAsync(string method, JsonElement? p, Action<string, object?> broadcast)
    {
        switch (method)
        {
            case "apppacks.status":
                return new { wingetAvailable = FindExe("winget.exe", WingetDefaultPath()) != null, chocoAvailable = FindChoco() != null };

            case "apppacks.installed":
                {
                    var force = p.HasValue && p.Value.ValueKind == JsonValueKind.Object &&
                                p.Value.TryGetProperty("force", out var f) && f.ValueKind == JsonValueKind.True;
                    var set = await GetInstalledAsync(force);
                    lock (_cacheGate) return set.ToList();
                }

            case "apppacks.install":
                {
                    var wingetId = Str(p, "wingetId");
                    var chocoId = Str(p, "chocoId");
                    var name = Str(p, "name") ?? wingetId ?? chocoId ?? "package";
                    var key = Str(p, "key") ?? wingetId ?? chocoId ?? name;
                    return await InstallAsync(key, name, wingetId, chocoId, broadcast);
                }

            default:
                throw new InvalidOperationException($"Unknown method: {method}");
        }
    }

    private static string? Str(JsonElement? p, string name)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return null;
        return p.Value.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? (string.IsNullOrWhiteSpace(el.GetString()) ? null : el.GetString()!.Trim())
            : null;
    }

    // ---------------------------------------------------------------- installed detection

    private async Task<HashSet<string>> GetInstalledAsync(bool force)
    {
        await _scanLock.WaitAsync();
        try
        {
            if (!force && _installedCache != null && DateTime.UtcNow - _installedCacheAt < TimeSpan.FromMinutes(3))
                return _installedCache;

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await Task.WhenAll(
                AddWingetInstalledAsync(set),
                AddChocoInstalledAsync(set));

            _installedCache = set;
            _installedCacheAt = DateTime.UtcNow;
            return set;
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private static async Task AddWingetInstalledAsync(HashSet<string> set)
    {
        var exe = FindExe("winget.exe", WingetDefaultPath());
        if (exe == null) return;
        var tmp = Path.Combine(Path.GetTempPath(), $"nstart77-winget-export-{Guid.NewGuid():N}.json");
        try
        {
            var (code, _) = await RunCaptureAsync(exe, new[]
            {
                "export", "-o", tmp, "--accept-source-agreements", "--disable-interactivity"
            }, TimeSpan.FromSeconds(60));
            if (!File.Exists(tmp)) return;

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(tmp));
            if (!doc.RootElement.TryGetProperty("Sources", out var sources)) return;
            var found = new List<string>();
            foreach (var src in sources.EnumerateArray())
            {
                if (!src.TryGetProperty("Packages", out var pkgs)) continue;
                foreach (var pkg in pkgs.EnumerateArray())
                {
                    if (pkg.TryGetProperty("PackageIdentifier", out var id) && id.ValueKind == JsonValueKind.String)
                        found.Add("winget:" + id.GetString());
                }
            }
            lock (set) foreach (var f in found) set.Add(f);
        }
        catch { }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static async Task AddChocoInstalledAsync(HashSet<string> set)
    {
        var choco = FindChoco();
        if (choco == null) return;
        try
        {
            // Chocolatey v2: `list` is local-only; -r = machine readable "id|version"
            var (_, output) = await RunCaptureAsync(choco, new[] { "list", "-r" }, TimeSpan.FromSeconds(45));
            var found = new List<string>();
            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('|');
                if (parts.Length >= 2 && SafeIdRegex.IsMatch(parts[0].Trim()))
                    found.Add("choco:" + parts[0].Trim());
            }
            lock (set) foreach (var f in found) set.Add(f);
        }
        catch { }
    }

    // ---------------------------------------------------------------- install

    private async Task<object> InstallAsync(string key, string name, string? wingetId, string? chocoId, Action<string, object?> broadcast)
    {
        if (wingetId != null && !SafeIdRegex.IsMatch(wingetId)) wingetId = null;
        if (chocoId != null && !SafeIdRegex.IsMatch(chocoId)) chocoId = null;
        if (wingetId == null && chocoId == null)
            return new { ok = false, status = "failed", manager = "", message = "Invalid package identifier." };

        await _installLock.WaitAsync();
        try
        {
            void Progress(string line) => broadcast("apppacks:progress", new { key, line });

            string? wingetFailure = null;
            var winget = FindExe("winget.exe", WingetDefaultPath());
            if (wingetId != null && winget != null)
            {
                Progress($"winget install {wingetId}...");
                var (code, tail) = await RunStreamingAsync(winget, new[]
                {
                    "install", "--id", wingetId, "--exact", "--silent",
                    "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"
                }, Progress, TimeSpan.FromMinutes(40));

                if (code == 0)
                {
                    MarkInstalled("winget:" + wingetId);
                    return new { ok = true, status = "installed", manager = "winget", message = $"Installed {name}" };
                }
                if (code is WingetAlreadyInstalled or WingetNoApplicableUpgrade or WingetUpdateNotApplicable)
                {
                    MarkInstalled("winget:" + wingetId);
                    return new { ok = true, status = "already", manager = "winget", message = $"{name} is already installed" };
                }
                wingetFailure = code == WingetNoPackageFound
                    ? "Not found in winget sources"
                    : $"winget exit code 0x{code:X8}{(string.IsNullOrWhiteSpace(tail) ? "" : ": " + tail)}";
            }
            else if (wingetId != null)
            {
                wingetFailure = "winget is not available";
            }

            if (chocoId != null)
            {
                var choco = FindChoco();
                if (choco == null)
                {
                    return new { ok = false, status = "failed", manager = "choco", message = $"{wingetFailure ?? "winget unavailable"}; Chocolatey is not installed" };
                }
                Progress($"Falling back to Chocolatey: choco install {chocoId} (admin prompt)...");
                var code = await RunElevatedAsync(choco, $"install {chocoId} -y --no-progress", TimeSpan.FromMinutes(40));
                if (code is 0 or 1641 or 3010)
                {
                    MarkInstalled("choco:" + chocoId);
                    return new { ok = true, status = "installed", manager = "choco", message = $"Installed {name} via Chocolatey" };
                }
                return new { ok = false, status = "failed", manager = "choco", message = code == -2 ? "Administrator prompt was cancelled" : $"Chocolatey exit code {code}" };
            }

            return new { ok = false, status = "failed", manager = "winget", message = wingetFailure ?? "Install failed" };
        }
        finally
        {
            _installLock.Release();
        }
    }

    private void MarkInstalled(string key)
    {
        lock (_cacheGate) { _installedCache?.Add(key); }
    }

    // ---------------------------------------------------------------- process helpers

    private static async Task<(int Code, string Output)> RunCaptureAsync(string exe, IEnumerable<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        if (proc == null) return (-1, "");
        using var cts = new CancellationTokenSource(timeout);
        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        _ = proc.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch
        {
            try { proc.Kill(true); } catch { }
            return (-1, "");
        }
        string output = "";
        try { output = await outTask; } catch { }
        return (proc.ExitCode, output);
    }

    private static async Task<(int Code, string Tail)> RunStreamingAsync(string exe, IEnumerable<string> args, Action<string> onLine, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        string lastMeaningful = "";
        var lastSent = DateTime.MinValue;
        void Handle(string? data)
        {
            if (string.IsNullOrWhiteSpace(data)) return;
            var line = data.Trim().Trim('\\', '|', '/', '-').Trim();
            if (line.Length < 2) return;
            bool isProgress = line.Contains('█') || line.Contains('▒') || Regex.IsMatch(line, @"\d+(\.\d+)?\s*(KB|MB|GB)\s*/");
            if (!isProgress) lastMeaningful = line;
            // throttle progress-bar spam to ~4 updates/sec
            if (isProgress && DateTime.UtcNow - lastSent < TimeSpan.FromMilliseconds(250)) return;
            lastSent = DateTime.UtcNow;
            onLine(line.Length > 160 ? line[..160] : line);
        }
        proc.OutputDataReceived += (_, e) => Handle(e.Data);
        proc.ErrorDataReceived += (_, e) => Handle(e.Data);

        if (!proc.Start()) return (-1, "Failed to start");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch
        {
            try { proc.Kill(true); } catch { }
            return (-1, "Timed out");
        }
        return (proc.ExitCode, lastMeaningful);
    }

    private static async Task<int> RunElevatedAsync(string exe, string arguments, TimeSpan timeout)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Minimized
            };
            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            using var cts = new CancellationTokenSource(timeout);
            try { await proc.WaitForExitAsync(cts.Token); }
            catch { return -1; }
            return proc.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return -2; // UAC cancelled
        }
        catch
        {
            return -1;
        }
    }

    private static string WingetDefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "WindowsApps", "winget.exe");

    private static string? FindChoco() => FindExe("choco.exe", Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "chocolatey", "bin", "choco.exe"));

    private static string? FindExe(string fileName, string defaultPath)
    {
        if (File.Exists(defaultPath)) return defaultPath;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }
}
