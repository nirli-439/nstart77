using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

/// <summary>
/// One registry of the external tools nstart77 integrations depend on (Bitwarden CLI,
/// KeePassXC, Claude Code, Codex, Gemini CLI, WSL, VS Code, ...). It detects them
/// and installs a missing one in the background (winget, or npm for npm-only tools)
/// so features can say "needs X — Install" instead of silently doing nothing.
/// Progress lines are broadcast as <c>tools:progress</c> {id, line}.
/// </summary>
public sealed class RequiredToolsService
{
    public sealed record ToolDef(
        string Id,
        string Name,
        string Purpose,
        string[] Exes,
        string[] ExtraPaths,
        string? WingetId = null,
        string? NpmPackage = null,
        string? RequiresId = null,
        string? Homepage = null,
        string? PsScriptUrl = null);

    private static string Local(params string[] parts) =>
        Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }.Concat(parts).ToArray());
    private static string Roaming(params string[] parts) =>
        Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) }.Concat(parts).ToArray());
    private static string Home(params string[] parts) =>
        Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }.Concat(parts).ToArray());

    public static readonly ToolDef[] Tools =
    {
        new("bitwarden-cli", "Bitwarden CLI", "Search and copy your Bitwarden passwords",
            new[] { "bw.exe", "bw.cmd" }, new[] { Local("Microsoft", "WinGet", "Links", "bw.exe"), Roaming("npm", "bw.cmd") },
            WingetId: "Bitwarden.CLI", Homepage: "https://bitwarden.com/help/cli/"),
        new("keepassxc", "KeePassXC", "Open KeePass (.kdbx) databases",
            new[] { "keepassxc-cli.exe" }, new[] { @"C:\Program Files\KeePassXC\keepassxc-cli.exe", Local("Programs", "KeePassXC", "keepassxc-cli.exe") },
            WingetId: "KeePassXCTeam.KeePassXC", Homepage: "https://keepassxc.org/"),
        new("claude-code", "Claude Code", "Open folders in Claude Code",
            new[] { "claude.exe", "claude.cmd" }, new[] { Home(".local", "bin", "claude.exe"), Roaming("npm", "claude.cmd") },
            WingetId: "Anthropic.ClaudeCode", Homepage: "https://claude.com/claude-code"),
        new("codex", "Codex CLI", "Open folders in OpenAI Codex",
            new[] { "codex.exe", "codex.cmd" }, new[] { Local("Programs", "OpenAI", "Codex", "bin", "codex.exe"), Roaming("npm", "codex.cmd") },
            WingetId: "OpenAI.Codex", Homepage: "https://github.com/openai/codex"),
        new("nodejs", "Node.js (LTS)", "Needed to install npm-based tools such as Gemini CLI",
            new[] { "node.exe" }, new[] { @"C:\Program Files\nodejs\node.exe" },
            WingetId: "OpenJS.NodeJS.LTS", Homepage: "https://nodejs.org/"),
        new("gemini-cli", "Gemini CLI", "Open folders in Google Gemini CLI",
            new[] { "gemini.cmd", "gemini.exe" }, new[] { Roaming("npm", "gemini.cmd") },
            NpmPackage: "@google/gemini-cli", RequiresId: "nodejs", Homepage: "https://github.com/google-gemini/gemini-cli"),
        new("wsl", "Windows Subsystem for Linux", "Run and manage Linux distros",
            new[] { "wsl.exe" }, new[] { @"C:\Program Files\WSL\wsl.exe" },
            WingetId: "Microsoft.WSL", Homepage: "https://learn.microsoft.com/windows/wsl/install"),
        new("vscode", "Visual Studio Code", "Open folders and WSL distros in VS Code",
            new[] { "code.cmd", "code.exe" }, new[] { Local("Programs", "Microsoft VS Code", "bin", "code.cmd"), @"C:\Program Files\Microsoft VS Code\bin\code.cmd" },
            WingetId: "Microsoft.VisualStudioCode", Homepage: "https://code.visualstudio.com/"),
        new("windows-terminal", "Windows Terminal", "Open shells, SSH and AI CLIs in tabs",
            new[] { "wt.exe" }, new[] { Local("Microsoft", "WindowsApps", "wt.exe") },
            WingetId: "Microsoft.WindowsTerminal", Homepage: "https://aka.ms/terminal"),
        new("git", "Git", "Git project switching and branch info",
            new[] { "git.exe" }, new[] { @"C:\Program Files\Git\cmd\git.exe" },
            WingetId: "Git.Git", Homepage: "https://git-scm.com/"),
        new("herdr", "Herdr", "Spaces and agents (Claude Code, Codex, Antigravity, Gemini) from Herdr",
            new[] { "herdr-app.exe" }, new[] { Local("Programs", "herdr-app", "herdr-app.exe") },
            Homepage: "https://herdr.dev/", PsScriptUrl: "https://releases.herdr.dev/app/install.ps1"),
    };

    private readonly AppPackService _appPacks;
    private readonly SemaphoreSlim _installLock = new(1, 1);

    public RequiredToolsService(AppPackService appPacks) => _appPacks = appPacks;

    public static ToolDef? Get(string id) => Tools.FirstOrDefault(t => t.Id == id);

    public static string? Locate(ToolDef t)
    {
        foreach (var exe in t.Exes)
        {
            var hit = FindOnPath(exe);
            if (hit != null) return hit;
        }
        return t.ExtraPaths.FirstOrDefault(File.Exists);
    }

    public object List(IEnumerable<string>? ids)
    {
        var set = ids?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Tools.Where(t => set == null || set.Count == 0 || set.Contains(t.Id)).Select(t =>
        {
            var path = Locate(t);
            return new
            {
                id = t.Id,
                name = t.Name,
                purpose = t.Purpose,
                installed = path != null,
                path = path ?? "",
                installer = t.WingetId != null ? "winget" : t.NpmPackage != null ? "npm" : t.PsScriptUrl != null ? "script" : "manual",
                requires = t.RequiresId ?? "",
                homepage = t.Homepage ?? ""
            };
        }).ToList();
    }

    /// <summary>Installs a tool (and its prerequisite, e.g. Node.js for Gemini CLI).</summary>
    public async Task<object> InstallAsync(string id, Action<string, object?> broadcast)
    {
        var t = Get(id);
        if (t == null) return new { ok = false, message = "Unknown tool" };
        if (Locate(t) != null) return new { ok = true, message = $"{t.Name} is already installed" };

        void Progress(string line) => broadcast("tools:progress", new { id, line });

        await _installLock.WaitAsync();
        try
        {
            if (t.RequiresId != null && Get(t.RequiresId) is { } req && Locate(req) == null)
            {
                Progress($"Installing {req.Name} first...");
                var reqRes = await InstallWingetAsync(req, Progress, broadcast);
                if (!reqRes.Ok) return new { ok = false, message = $"{req.Name}: {reqRes.Message}" };
            }

            (bool Ok, string Message) res;
            if (t.WingetId != null) res = await InstallWingetAsync(t, Progress, broadcast);
            else if (t.NpmPackage != null) res = await InstallNpmAsync(t, Progress);
            else if (t.PsScriptUrl != null) res = await InstallPsScriptAsync(t, Progress);
            else res = (false, t.Homepage != null ? $"No automatic installer. Download it from {t.Homepage}" : "No automatic installer");

            if (res.Ok && Locate(t) == null)
                res = (true, $"{t.Name} installed. If it isn't detected yet, restart nLaunch.");
            Progress("");
            return new { ok = res.Ok, message = res.Message };
        }
        finally
        {
            _installLock.Release();
        }
    }

    private async Task<(bool Ok, string Message)> InstallWingetAsync(ToolDef t, Action<string> progress, Action<string, object?> broadcast)
    {
        progress($"Installing {t.Name} with winget...");
        // Re-broadcast app-pack progress lines under this tool's id.
        void Relay(string evt, object? payload)
        {
            if (evt == "apppacks:progress" && payload != null)
            {
                var line = payload.GetType().GetProperty("line")?.GetValue(payload) as string;
                if (!string.IsNullOrWhiteSpace(line)) progress(line);
            }
            else broadcast(evt, payload);
        }
        var res = await _appPacks.InstallAsync($"tool:{t.Id}", t.Name, t.WingetId, null, Relay);
        var json = JsonSerializer.SerializeToElement(res);
        var ok = json.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
        var msg = json.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
        return (ok, ok ? $"{t.Name} installed" : (string.IsNullOrWhiteSpace(msg) ? "Install failed" : msg));
    }

    private static async Task<(bool Ok, string Message)> InstallNpmAsync(ToolDef t, Action<string> progress)
    {
        var npm = FindOnPath("npm.cmd") ?? (File.Exists(@"C:\Program Files\nodejs\npm.cmd") ? @"C:\Program Files\nodejs\npm.cmd" : null);
        if (npm == null) return (false, "npm not found. Install Node.js first.");
        progress($"npm install -g {t.NpmPackage}...");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{npm}\" install -g {t.NpmPackage}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi)!;
            p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress(e.Data.Trim()); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress(e.Data.Trim()); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return (false, "npm install timed out after 10 minutes");
            }
            return p.ExitCode == 0 ? (true, $"{t.Name} installed") : (false, $"npm exited with code {p.ExitCode}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Runs a vendor's official PowerShell installer (irm URL | iex). The URL is a constant
    /// from <see cref="Tools"/>, never user input; arguments go through ArgumentList.
    /// </summary>
    private static async Task<(bool Ok, string Message)> InstallPsScriptAsync(ToolDef t, Action<string> progress)
    {
        progress($"Running the official {t.Name} installer...");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", $"irm '{t.PsScriptUrl}' | iex" })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress(e.Data.Trim()); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress(e.Data.Trim()); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return (false, "Installer timed out after 10 minutes");
            }
            return p.ExitCode == 0 ? (true, $"{t.Name} installed") : (false, $"Installer exited with code {p.ExitCode}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static string? FindOnPath(string exe)
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "")
                   + ";" + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)
                   + ";" + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine);
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim()), exe);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }
}
