using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

public sealed class DockerContainerDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Image { get; set; } = "";
    public string State { get; set; } = "";
    public string Status { get; set; } = "";
    public string Ports { get; set; } = "";
}

public sealed class WslDistroDto
{
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public string Version { get; set; } = "";
    public bool IsDefault { get; set; }
}

public sealed class SshHostDto
{
    public string Alias { get; set; } = "";
    public string HostName { get; set; } = "";
    public string User { get; set; } = "";
    public string Port { get; set; } = "22";
    public string IdentityFile { get; set; } = "";
}

public sealed class EnvVarDto
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public string Scope { get; set; } = "Process";
    public bool IsPathEntry { get; set; }
    public bool? PathExists { get; set; }
}

public static class DevOpsHelper
{
    public static async Task<(List<DockerContainerDto> Containers, string? Error)> ListDockerContainersAsync()
    {
        var list = new List<DockerContainerDto>();
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "docker",
                Arguments = "ps -a --format \"{{json .}}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return (list, "Docker CLI not found");
            var stdout = await p.StandardOutput.ReadToEndAsync();
            var stderr = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode != 0)
                return (list, string.IsNullOrWhiteSpace(stderr) ? "Docker daemon not running" : stderr.Trim().Split('\n')[0]);

            foreach (var rawLine in stdout.Split('\n'))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    list.Add(new DockerContainerDto
                    {
                        Id = r.TryGetProperty("ID", out var id) ? (id.GetString() ?? "") : "",
                        Name = r.TryGetProperty("Names", out var nm) ? (nm.GetString() ?? "") : "",
                        Image = r.TryGetProperty("Image", out var im) ? (im.GetString() ?? "") : "",
                        State = r.TryGetProperty("State", out var st) ? (st.GetString() ?? "") : "",
                        Status = r.TryGetProperty("Status", out var status) ? (status.GetString() ?? "") : "",
                        Ports = r.TryGetProperty("Ports", out var ports) ? (ports.GetString() ?? "") : "",
                    });
                }
                catch { }
            }
            return (list, null);
        }
        catch (Exception ex)
        {
            return (list, ex.Message);
        }
    }

    public static async Task<(bool Ok, string Message)> ControlDockerContainerAsync(string id, string action)
    {
        if (string.IsNullOrWhiteSpace(id)) return (false, "Missing container ID");
        // Container IDs / names are [a-zA-Z0-9_.-]; reject anything that could inject extra arguments.
        if (!Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9_.\-]*$")) return (false, $"Invalid container ID: {id}");
        if (action == "shell")
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"docker exec -it {id} sh", UseShellExecute = true });
                return (true, $"Opened shell in {id}");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }
        var args = action switch
        {
            "start" => $"start {id}",
            "stop" => $"stop {id}",
            "restart" => $"restart {id}",
            "rm" => $"rm -f {id}",
            _ => ""
        };
        if (string.IsNullOrEmpty(args)) return (false, $"Unknown action: {action}");
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "docker",
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return (false, "Docker CLI not found");
            var err = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            return p.ExitCode == 0 ? (true, $"Docker {action} succeeded for {id}") : (false, err.Trim());
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static async Task<List<WslDistroDto>> ListWslDistrosAsync()
    {
        var list = new List<WslDistroDto>();
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "wsl.exe",
                Arguments = "-l -v",
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.Unicode,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return list;
            var stdout = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            foreach (var rawLine in stdout.Split('\n'))
            {
                var line = rawLine.Replace("\0", "").Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("NAME", StringComparison.OrdinalIgnoreCase)) continue;
                bool isDefault = line.StartsWith('*');
                if (isDefault) line = line[1..].Trim();
                var parts = Regex.Split(line, @"\s{2,}");
                if (parts.Length >= 3)
                {
                    list.Add(new WslDistroDto
                    {
                        Name = parts[0].Trim(),
                        State = parts[1].Trim(),
                        Version = "WSL " + parts[2].Trim(),
                        IsDefault = isDefault
                    });
                }
            }
        }
        catch { }
        return list;
    }

    public static bool ControlWsl(string name, string action)
    {
        try
        {
            if (action == "open")
            {
                Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"wsl -d \"{name}\"", UseShellExecute = true });
                return true;
            }
            if (action == "terminate")
            {
                Process.Start(new ProcessStartInfo { FileName = "wsl.exe", Arguments = $"--terminate \"{name}\"", UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(5000);
                return true;
            }
            if (action == "shutdown")
            {
                Process.Start(new ProcessStartInfo { FileName = "wsl.exe", Arguments = "--shutdown", UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(5000);
                return true;
            }
        }
        catch { }
        return false;
    }

    public static List<SshHostDto> ListSshHosts()
    {
        var list = new List<SshHostDto>();
        var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var cfgPath = Path.Combine(sshDir, "config");
        if (!File.Exists(cfgPath)) return list;

        try
        {
            SshHostDto? current = null;
            foreach (var rawLine in File.ReadAllLines(cfgPath))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var m = Regex.Match(line, @"^(\S+)\s+(.+)$");
                if (!m.Success) continue;
                var key = m.Groups[1].Value.ToLowerInvariant();
                var val = m.Groups[2].Value.Trim();
                if (key == "host")
                {
                    if (val.Contains('*') || val.Contains('?'))
                    {
                        current = null;
                        continue;
                    }
                    current = new SshHostDto { Alias = val };
                    list.Add(current);
                }
                else if (current != null)
                {
                    if (key == "hostname") current.HostName = val;
                    else if (key == "user") current.User = val;
                    else if (key == "port") current.Port = val;
                    else if (key == "identityfile") current.IdentityFile = val;
                }
            }
        }
        catch { }
        return list;
    }

    public static bool ConnectSsh(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return false;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"ssh {alias}", UseShellExecute = true });
            return true;
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = $"/k ssh {alias}", UseShellExecute = true });
                return true;
            }
            catch { return false; }
        }
    }

    public static List<EnvVarDto> ListEnvironmentVariables()
    {
        var list = new List<EnvVarDto>();
        try
        {
            var userVars = Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User);
            foreach (DictionaryEntry de in userVars)
            {
                var k = de.Key?.ToString() ?? "";
                var v = de.Value?.ToString() ?? "";
                if (string.Equals(k, "Path", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var p in v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        list.Add(new EnvVarDto { Name = "PATH (User)", Value = p, Scope = "User PATH", IsPathEntry = true, PathExists = Directory.Exists(Environment.ExpandEnvironmentVariables(p)) });
                }
                else
                {
                    list.Add(new EnvVarDto { Name = k, Value = v, Scope = "User" });
                }
            }
        }
        catch { }

        try
        {
            var sysVars = Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Machine);
            foreach (DictionaryEntry de in sysVars)
            {
                var k = de.Key?.ToString() ?? "";
                var v = de.Value?.ToString() ?? "";
                if (string.Equals(k, "Path", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var p in v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        list.Add(new EnvVarDto { Name = "PATH (System)", Value = p, Scope = "System PATH", IsPathEntry = true, PathExists = Directory.Exists(Environment.ExpandEnvironmentVariables(p)) });
                }
                else
                {
                    list.Add(new EnvVarDto { Name = k, Value = v, Scope = "System" });
                }
            }
        }
        catch { }

        return list.OrderBy(x => x.IsPathEntry ? 1 : 0).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
