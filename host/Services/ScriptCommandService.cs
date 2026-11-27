using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

public sealed class ScriptCommandService
{
    private readonly DatabaseService _db;

    private static readonly string[] ScriptExtensions = { ".ps1", ".bat", ".cmd", ".py", ".js" };
    private static readonly Regex MetaRegex = new(@"@raycast\.(\w+)\s+(.+)$", RegexOptions.Compiled);

    public ScriptCommandService(DatabaseService db)
    {
        _db = db;
    }

    public List<string> GetScriptDirectories()
    {
        var raw = _db.GetSetting("scriptDirectories");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(raw);
                if (parsed != null && parsed.Count > 0)
                    return parsed.Where(Directory.Exists).ToList();
            }
            catch { }
        }
        return new List<string> { _db.ScriptsDirectory };
    }

    public List<ScriptCommandDto> ListScripts()
    {
        var list = new List<ScriptCommandDto>();
        foreach (var dir in GetScriptDirectories())
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly); }
            catch { continue; }

            foreach (var file in files)
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (!ScriptExtensions.Contains(ext)) continue;
                list.Add(ParseMetadata(file, ext));
            }
        }
        return list.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static ScriptCommandDto ParseMetadata(string file, string ext)
    {
        var dto = new ScriptCommandDto
        {
            Id = "script:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file)))[..12].ToLowerInvariant(),
            Title = Path.GetFileNameWithoutExtension(file),
            Path = file,
            Extension = ext
        };

        try
        {
            foreach (var line in File.ReadLines(file).Take(30))
            {
                var m = MetaRegex.Match(line);
                if (!m.Success) continue;
                var key = m.Groups[1].Value;
                var val = m.Groups[2].Value.Trim();

                switch (key)
                {
                    case "title": dto.Title = val; break;
                    case "mode": dto.Mode = val; break;
                    case "packageName": dto.PackageName = val; break;
                    case "description": dto.Description = val; break;
                    case "icon": dto.Icon = val; break;
                    case "argument1":
                    case "argument2":
                    case "argument3":
                        int idx = int.Parse(key[^1..]);
                        try
                        {
                            using var doc = JsonDocument.Parse(val);
                            var ph = doc.RootElement.TryGetProperty("placeholder", out var p) ? p.GetString() ?? $"Arg {idx}" : $"Arg {idx}";
                            var opt = doc.RootElement.TryGetProperty("optional", out var o) && o.GetBoolean();
                            dto.Arguments.Add(new ScriptArgumentDto { Index = idx, Placeholder = ph, Optional = opt });
                        }
                        catch
                        {
                            dto.Arguments.Add(new ScriptArgumentDto { Index = idx, Placeholder = val, Optional = true });
                        }
                        break;
                }
            }
        }
        catch { }

        dto.Arguments = dto.Arguments.OrderBy(a => a.Index).ToList();
        return dto;
    }

    public async Task<ScriptRunResultDto> RunScriptAsync(string path, List<string>? args = null)
    {
        if (!File.Exists(path))
            return new ScriptRunResultDto { ExitCode = 1, Stderr = "Script file not found." };

        var ext = Path.GetExtension(path).ToLowerInvariant();
        var joinedArgs = args != null && args.Count > 0
            ? string.Join(" ", args.Select(a => $"\"{a.Replace("\"", "\\\"")}\""))
            : "";

        var (exe, cmdArgs) = ext switch
        {
            ".ps1" => ("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\" {joinedArgs}"),
            ".py" => ("python", $"\"{path}\" {joinedArgs}"),
            ".js" => ("node", $"\"{path}\" {joinedArgs}"),
            _ => ("cmd.exe", $"/c \"\"{path}\" {joinedArgs}\"")
        };

        var sw = Stopwatch.StartNew();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = cmdArgs,
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
                return new ScriptRunResultDto { ExitCode = 1, Stderr = "Failed to start script process." };

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            sw.Stop();

            return new ScriptRunResultDto
            {
                ExitCode = proc.ExitCode,
                Stdout = await stdoutTask,
                Stderr = await stderrTask,
                DurationMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ScriptRunResultDto { ExitCode = 1, Stderr = ex.Message, DurationMs = sw.ElapsedMilliseconds };
        }
    }
}
