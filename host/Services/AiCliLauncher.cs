using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RaycastPersonal.Services;

public sealed class AiCliInfoDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public bool Installed { get; set; }
    public string Path { get; set; } = "";
}

/// <summary>
/// Detects AI coding CLIs (Claude Code, Codex, Gemini CLI) and launches them in a
/// new Windows Terminal tab with a given folder as the working directory.
/// Also hosts small PATH / executable resolution helpers shared by WslHelper.
/// </summary>
public static class AiCliLauncher
{
    private static readonly (string Id, string Name, string Command)[] KnownClis =
    {
        ("claude", "Claude Code", "claude"),
        ("codex", "Codex", "codex"),
        ("gemini", "Gemini CLI", "gemini"),
        ("agy", "Antigravity", "agy"),
    };

    private static readonly string[] ExecExtensions = { ".exe", ".cmd", ".bat", ".ps1" };

    private static List<AiCliInfoDto>? _cache;
    private static DateTime _cacheAt = DateTime.MinValue;
    private static readonly object _lock = new();

    // ---------- PATH helpers ----------

    /// <summary>Process PATH + persisted User and Machine PATH (registry), de-duplicated, env vars expanded.</summary>
    public static List<string> GetSearchDirectories()
    {
        var raw = new List<string>();
        void AddPath(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            foreach (var part in value.Split(';'))
            {
                var d = Environment.ExpandEnvironmentVariables(part.Trim().Trim('"'));
                if (!string.IsNullOrWhiteSpace(d)) raw.Add(d.TrimEnd('\\'));
            }
        }

        AddPath(Environment.GetEnvironmentVariable("PATH"));
        try { AddPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)); } catch { }
        try { AddPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)); } catch { }
        try
        {
            // Raw (unexpanded REG_EXPAND_SZ) values, in case the API above returned a stale copy
            using var k = Registry.CurrentUser.OpenSubKey("Environment");
            AddPath(k?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
        }
        catch { }

        return raw.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Find an executable by bare name in PATH (and optional extra dirs). Returns full path or null.</summary>
    public static string? ResolveExecutable(string name, IEnumerable<string>? extraDirs = null)
    {
        var dirs = GetSearchDirectories();
        if (extraDirs != null) dirs.AddRange(extraDirs.Where(d => !string.IsNullOrWhiteSpace(d)));
        foreach (var ext in ExecExtensions)
        {
            foreach (var dir in dirs)
            {
                try
                {
                    var candidate = System.IO.Path.Combine(dir, name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }
        return null;
    }

    public static string? ResolveWindowsTerminal()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return ResolveExecutable("wt", new[] { System.IO.Path.Combine(local, "Microsoft", "WindowsApps") });
    }

    private static IEnumerable<string> KnownInstallDirs()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return System.IO.Path.Combine(home, ".local", "bin");
        yield return System.IO.Path.Combine(home, ".claude", "local");
        yield return System.IO.Path.Combine(local, "Programs", "OpenAI", "Codex", "bin");
        yield return System.IO.Path.Combine(local, "agy", "bin");
        yield return System.IO.Path.Combine(home, ".gemini", "bin");
        yield return System.IO.Path.Combine(roaming, "npm");
        yield return System.IO.Path.Combine(home, ".bun", "bin");
        yield return System.IO.Path.Combine(local, "pnpm");
        yield return System.IO.Path.Combine(home, "scoop", "shims");
    }

    // ---------- Detection ----------

    public static List<AiCliInfoDto> Detect(bool force = false)
    {
        lock (_lock)
        {
            if (!force && _cache != null && (DateTime.UtcNow - _cacheAt).TotalSeconds < 120) return _cache;
            var extra = KnownInstallDirs().ToList();
            var list = new List<AiCliInfoDto>();
            foreach (var (id, name, cmd) in KnownClis)
            {
                var path = ResolveExecutable(cmd, extra);
                list.Add(new AiCliInfoDto { Id = id, Name = name, Command = cmd, Installed = path != null, Path = path ?? "" });
            }
            _cache = list;
            _cacheAt = DateTime.UtcNow;
            return list;
        }
    }

    // ---------- Launch ----------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathName(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

    private static string ShortPathIfNeeded(string path)
    {
        if (path.IndexOfAny(new[] { ' ', '(', ')', '&', ';', '^', '%', '!' }) < 0) return path;
        try
        {
            var sb = new StringBuilder(1024);
            var n = GetShortPathName(path, sb, (uint)sb.Capacity);
            if (n > 0 && n < sb.Capacity) return sb.ToString();
        }
        catch { }
        return "\"" + path + "\"";
    }

    private static string NormalizeFolder(string folder)
    {
        var f = folder.Trim().Trim('"').TrimEnd('\\', '/');
        if (f.Length == 2 && f[1] == ':') f += "\\."; // "C:" -> "C:\." (avoids a trailing \" escape)
        return f;
    }

    /// <summary>Command line run inside the terminal tab, e.g. `cmd.exe /k claude`.</summary>
    private static (string File, string Args) BuildCliCommand(AiCliInfoDto cli)
    {
        var dir = System.IO.Path.GetDirectoryName(cli.Path) ?? "";
        var onPath = GetSearchDirectories().Any(d => string.Equals(d, dir, StringComparison.OrdinalIgnoreCase));
        var ext = System.IO.Path.GetExtension(cli.Path).ToLowerInvariant();

        if (ext == ".ps1")
            return ("powershell.exe", $"-NoLogo -NoExit -ExecutionPolicy Bypass -File {ShortPathIfNeeded(cli.Path)}");

        // Prefer the bare command when it is on PATH (Windows Terminal reloads the persisted PATH for new tabs)
        var target = onPath ? cli.Command : ShortPathIfNeeded(cli.Path);
        return ("cmd.exe", $"/k {target}");
    }

    public static (bool Ok, string Message) OpenCliInFolder(string cliId, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return (false, "Missing folder");
        var dir = folder.Trim().Trim('"');
        if (File.Exists(dir)) dir = System.IO.Path.GetDirectoryName(dir) ?? dir;
        if (!Directory.Exists(dir)) return (false, $"Folder not found: {dir}");

        var cli = Detect().FirstOrDefault(c => string.Equals(c.Id, cliId, StringComparison.OrdinalIgnoreCase));
        if (cli == null) return (false, $"Unknown CLI: {cliId}");
        if (!cli.Installed)
        {
            cli = Detect(force: true).First(c => c.Id == cli.Id);
            if (!cli.Installed) return (false, $"{cli.Name} is not installed (\"{cli.Command}\" not found on PATH)");
        }

        var (file, args) = BuildCliCommand(cli);
        var folderName = System.IO.Path.GetFileName(dir.TrimEnd('\\')) is { Length: > 0 } n ? n : dir;

        var wt = ResolveWindowsTerminal();
        if (wt != null)
        {
            try
            {
                var wtDir = NormalizeFolder(dir).Replace(";", "\\;");
                var title = $"{cli.Name} - {folderName}".Replace("\"", "").Replace(";", "");
                Process.Start(new ProcessStartInfo
                {
                    FileName = wt,
                    Arguments = $"-w 0 nt -d \"{wtDir}\" --title \"{title}\" {file} {args.Replace(";", "\\;")}",
                    UseShellExecute = true,
                    WorkingDirectory = dir,
                });
                return (true, $"Opened {cli.Name} in {folderName}");
            }
            catch { /* fall through to a plain console window */ }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                WorkingDirectory = dir,
                UseShellExecute = true,
            });
            return (true, $"Opened {cli.Name} in {folderName}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
