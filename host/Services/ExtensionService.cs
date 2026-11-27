using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class ExtensionService
{
    private readonly DatabaseService _db;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public string ExtensionsDirectory { get; }

    public ExtensionService(DatabaseService db)
    {
        _db = db;
        ExtensionsDirectory = Path.Combine(_db.DataDirectory, "extensions");
        Directory.CreateDirectory(ExtensionsDirectory);
    }

    public Dictionary<string, bool> GetInstallStates() => _db.GetExtensionInstallStates();

    public void SetInstalled(string id, bool installed) => _db.SetExtensionInstalled(id, installed);

    public List<CustomExtensionDto> ListLocalExtensions()
    {
        var list = new List<CustomExtensionDto>();
        if (!Directory.Exists(ExtensionsDirectory)) return list;

        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var dir in Directory.EnumerateDirectories(ExtensionsDirectory))
        {
            var manifestPath = Path.Combine(dir, "extension.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var json = File.ReadAllText(manifestPath);
                var ext = JsonSerializer.Deserialize<CustomExtensionDto>(json, opts);
                if (ext == null || string.IsNullOrWhiteSpace(ext.Id) || string.IsNullOrWhiteSpace(ext.Name)) continue;
                ext.FolderPath = dir;
                list.Add(ext);
            }
            catch { }
        }
        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string CreateSampleExtension()
    {
        var sampleDir = Path.Combine(ExtensionsDirectory, "dev-utilities");
        Directory.CreateDirectory(sampleDir);

        var scriptPath = Path.Combine(sampleDir, "port-check.ps1");
        if (!File.Exists(scriptPath))
        {
            File.WriteAllText(scriptPath, """
                param([string]$Port = "3000")
                if ([string]::IsNullOrWhiteSpace($Port)) { $Port = "3000" }
                $conns = Get-NetTCPConnection -LocalPort $Port -ErrorAction SilentlyContinue
                if (-not $conns) {
                    Write-Output "Port $Port is FREE."
                } else {
                    $conns | Select-Object LocalAddress, LocalPort, State, OwningProcess | Format-Table -AutoSize
                }
                """);
        }

        var manifestPath = Path.Combine(sampleDir, "extension.json");
        if (!File.Exists(manifestPath))
        {
            var sample = new CustomExtensionDto
            {
                Id = "local-dev-utilities",
                Name = "Dev Utilities (Custom)",
                Description = "Sample local custom extension showing script & URL commands.",
                Author = Environment.UserName,
                Category = "Developer",
                Icon = "terminal",
                Commands = new List<CustomExtensionCommandDto>
                {
                    new()
                    {
                        Id = "check-port",
                        Title = "Check Local Port",
                        Subtitle = "Check which process owns a TCP port",
                        Kind = "script",
                        Command = "port-check.ps1",
                        Placeholder = "Port (default 3000)"
                    },
                    new()
                    {
                        Id = "npm-search",
                        Title = "Search npm Packages",
                        Subtitle = "Open npmjs.com search",
                        Kind = "url",
                        Command = "https://www.npmjs.com/search?q={query}",
                        Placeholder = "Package name"
                    }
                }
            };
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(sample, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        }

        SetInstalled("local-dev-utilities", true);
        return sampleDir;
    }

    public async Task<ScriptRunResultDto> RunCustomCommandAsync(string extFolder, CustomExtensionCommandDto cmd, string? argument)
    {
        if (cmd.Kind == "url")
        {
            var url = cmd.Command.Replace("{query}", Uri.EscapeDataString(argument ?? ""));
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return new ScriptRunResultDto { ExitCode = 0, Stdout = $"Opened {url}" };
        }

        if (cmd.Kind == "http")
        {
            var url = cmd.Command.Replace("{query}", Uri.EscapeDataString(argument ?? ""));
            var body = await Http.GetStringAsync(url);
            return new ScriptRunResultDto { ExitCode = 0, Stdout = body };
        }

        // Script command relative to extension folder
        var fullScript = Path.IsPathRooted(cmd.Command) ? cmd.Command : Path.Combine(extFolder, cmd.Command);
        if (!File.Exists(fullScript))
            return new ScriptRunResultDto { ExitCode = 1, Stderr = $"Script not found: {fullScript}" };

        var ext = Path.GetExtension(fullScript).ToLowerInvariant();
        var argStr = string.IsNullOrWhiteSpace(argument) ? "" : $"\"{argument.Replace("\"", "\\\"")}\"";
        var (exe, procArgs) = ext switch
        {
            ".ps1" => ("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{fullScript}\" {argStr}"),
            ".py" => ("python", $"\"{fullScript}\" {argStr}"),
            ".js" => ("node", $"\"{fullScript}\" {argStr}"),
            _ => ("cmd.exe", $"/c \"\"{fullScript}\" {argStr}\"")
        };

        var sw = Stopwatch.StartNew();
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = procArgs,
            WorkingDirectory = extFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (p == null) return new ScriptRunResultDto { ExitCode = 1, Stderr = "Failed to launch script." };
        var stdout = await p.StandardOutput.ReadToEndAsync();
        var stderr = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        sw.Stop();
        return new ScriptRunResultDto { ExitCode = p.ExitCode, Stdout = stdout, Stderr = stderr, DurationMs = sw.ElapsedMilliseconds };
    }
}
