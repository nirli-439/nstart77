using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

public sealed class ExtensionService
{
    private readonly DatabaseService _db;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    static ExtensionService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("nstart77-extension-manager/1.13");
    }

    public string ExtensionsDirectory { get; }
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounce;
    public event Action? ExtensionsChanged;

    public ExtensionService(DatabaseService db)
    {
        _db = db;
        ExtensionsDirectory = Path.Combine(_db.DataDirectory, "extensions");
        Directory.CreateDirectory(ExtensionsDirectory);
        StartHotReloadWatcher();
    }

    private void StartHotReloadWatcher()
    {
        try
        {
            _watcher = new FileSystemWatcher(ExtensionsDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler onChange = (_, _) =>
            {
                _debounce?.Dispose();
                _debounce = new System.Threading.Timer(_ =>
                {
                    try { ExtensionsChanged?.Invoke(); } catch { }
                }, null, 350, Timeout.Infinite);
            };
            _watcher.Created += onChange;
            _watcher.Changed += onChange;
            _watcher.Deleted += onChange;
            _watcher.Renamed += (s, e) => onChange(s, e);
        }
        catch { }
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

    public bool DeleteLocalExtension(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var target = ListLocalExtensions().FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (target == null || string.IsNullOrWhiteSpace(target.FolderPath)) return false;
        var fullExtRoot = Path.GetFullPath(ExtensionsDirectory);
        var fullTarget = Path.GetFullPath(target.FolderPath);
        if (!fullTarget.StartsWith(fullExtRoot, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (Directory.Exists(fullTarget))
                Directory.Delete(fullTarget, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public (bool Ok, string Message, CustomExtensionDto? Extension) SaveCustomExtension(CustomExtensionDto ext)
    {
        if (string.IsNullOrWhiteSpace(ext.Name) || ext.Commands == null || ext.Commands.Count == 0)
            return (false, "Plugin name and at least one command are required.", null);

        if (string.IsNullOrWhiteSpace(ext.Id))
            ext.Id = "local-" + SanitizeFolderName(ext.Name);
        else
            ext.Id = SanitizeFolderName(ext.Id);

        if (string.IsNullOrWhiteSpace(ext.Author)) ext.Author = Environment.UserName;
        if (string.IsNullOrWhiteSpace(ext.Version)) ext.Version = "1.0.0";
        if (string.IsNullOrWhiteSpace(ext.Category)) ext.Category = "Custom";
        if (string.IsNullOrWhiteSpace(ext.Icon)) ext.Icon = "terminal";

        var dir = Path.Combine(ExtensionsDirectory, SanitizeFolderName(ext.Id));
        Directory.CreateDirectory(dir);
        ext.FolderPath = dir;

        var manifestPath = Path.Combine(dir, "extension.json");
        var json = JsonSerializer.Serialize(ext, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        File.WriteAllText(manifestPath, json);
        SetInstalled(ext.Id, true);
        return (true, $"Saved & installed plugin \"{ext.Name}\"", ext);
    }

    public async Task<(bool Ok, string Message, CustomExtensionDto? Extension)> InstallFromUrlAsync(string rawInput)
    {
        var input = (rawInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(input))
            return (false, "Enter a GitHub repo (owner/repo), extension.json URL, or .zip URL.", null);

        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        try
        {
            // 1. ZIP archive URL
            if (input.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(input, UriKind.Absolute, out _))
            {
                var tmpZip = Path.Combine(Path.GetTempPath(), $"nstart77-ext-{Guid.NewGuid():N}.zip");
                var tmpDir = Path.Combine(Path.GetTempPath(), $"nstart77-ext-{Guid.NewGuid():N}");
                try
                {
                    var bytes = await Http.GetByteArrayAsync(input);
                    await File.WriteAllBytesAsync(tmpZip, bytes);
                    ZipFile.ExtractToDirectory(tmpZip, tmpDir);

                    var manifestFile = Directory.EnumerateFiles(tmpDir, "extension.json", SearchOption.AllDirectories).FirstOrDefault();
                    if (manifestFile == null)
                        return (false, "Archive does not contain an extension.json manifest.", null);

                    var manifestJson = await File.ReadAllTextAsync(manifestFile);
                    var ext = JsonSerializer.Deserialize<CustomExtensionDto>(manifestJson, opts);
                    if (ext == null || string.IsNullOrWhiteSpace(ext.Id) || string.IsNullOrWhiteSpace(ext.Name))
                        return (false, "Invalid extension.json manifest (missing id or name).", null);

                    var safeId = SanitizeFolderName(ext.Id);
                    var destDir = Path.Combine(ExtensionsDirectory, safeId);
                    if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
                    CopyDirectory(Path.GetDirectoryName(manifestFile)!, destDir);

                    ext.FolderPath = destDir;
                    SetInstalled(ext.Id, true);
                    return (true, $"Installed {ext.Name}", ext);
                }
                finally
                {
                    try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                    try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
                }
            }

            // 2. GitHub repo shorthand (owner/repo) or https://github.com/owner/repo
            var candidateManifestUrls = new List<string>();
            var ghMatch = Regex.Match(input, @"^(?:https?://github\.com/)?([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+?)(?:\.git|/?)$");
            if (ghMatch.Success && !input.Contains("extension.json", StringComparison.OrdinalIgnoreCase))
            {
                var owner = ghMatch.Groups[1].Value;
                var repo = ghMatch.Groups[2].Value;
                candidateManifestUrls.Add($"https://raw.githubusercontent.com/{owner}/{repo}/main/extension.json");
                candidateManifestUrls.Add($"https://raw.githubusercontent.com/{owner}/{repo}/master/extension.json");
            }
            else if (Uri.TryCreate(input, UriKind.Absolute, out _))
            {
                // Convert github.com/.../blob/... to raw.githubusercontent.com/...
                var normalized = Regex.Replace(input, @"^https?://github\.com/([^/]+)/([^/]+)/blob/(.+)$", "https://raw.githubusercontent.com/$1/$2/$3");
                candidateManifestUrls.Add(normalized);
            }
            else
            {
                return (false, "Unsupported URL format. Use owner/repo, a GitHub URL, or a direct extension.json/.zip URL.", null);
            }

            string? manifestText = null;
            string? resolvedManifestUrl = null;
            foreach (var url in candidateManifestUrls)
            {
                try
                {
                    var resp = await Http.GetAsync(url);
                    if (resp.IsSuccessStatusCode)
                    {
                        manifestText = await resp.Content.ReadAsStringAsync();
                        resolvedManifestUrl = url;
                        break;
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(manifestText) || resolvedManifestUrl == null)
                return (false, "Could not fetch extension.json from the provided URL.", null);

            var parsed = JsonSerializer.Deserialize<CustomExtensionDto>(manifestText, opts);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.Id) || string.IsNullOrWhiteSpace(parsed.Name))
                return (false, "Invalid extension.json manifest (missing id or name).", null);

            var folderName = SanitizeFolderName(parsed.Id);
            var targetDir = Path.Combine(ExtensionsDirectory, folderName);
            Directory.CreateDirectory(targetDir);
            await File.WriteAllTextAsync(Path.Combine(targetDir, "extension.json"), manifestText);

            // Download any relative script files referenced by the manifest
            var baseUri = new Uri(resolvedManifestUrl);
            foreach (var c in parsed.Commands)
            {
                if (string.Equals(c.Kind, "script", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(c.Command) &&
                    !Path.IsPathRooted(c.Command) &&
                    !c.Command.Contains(".."))
                {
                    try
                    {
                        var scriptUri = new Uri(baseUri, c.Command);
                        var scriptBytes = await Http.GetByteArrayAsync(scriptUri);
                        var destScript = Path.Combine(targetDir, c.Command.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(destScript)!);
                        await File.WriteAllBytesAsync(destScript, scriptBytes);
                    }
                    catch { }
                }
            }

            parsed.FolderPath = targetDir;
            SetInstalled(parsed.Id, true);
            return (true, $"Installed {parsed.Name} ({parsed.Commands.Count} commands)", parsed);
        }
        catch (Exception ex)
        {
            return (false, $"Install failed: {ex.Message}", null);
        }
    }

    public string CreateSampleExtension(string? template = null)
    {
        var key = (template ?? "dev-utilities").Trim().ToLowerInvariant();
        if (key == "web-shortcuts")
            return CreateWebShortcutsTemplate();
        if (key == "system-tools")
            return CreateSystemToolsTemplate();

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

        var topListScript = Path.Combine(sampleDir, "top-memory-list.ps1");
        if (!File.Exists(topListScript))
        {
            File.WriteAllText(topListScript, """
                Get-Process | Sort-Object WorkingSet64 -Descending | Select-Object -First 15 | ForEach-Object {
                    [PSCustomObject]@{
                        title = $_.ProcessName
                        subtitle = "PID $($_.Id) · $([math]::Round($_.WorkingSet64 / 1MB, 1)) MB"
                        tag = "$([math]::Round($_.WorkingSet64 / 1MB, 0)) MB"
                        copy = "$($_.ProcessName) (PID $($_.Id))"
                    }
                } | ConvertTo-Json -Compress
                """);
        }

        var manifestPath = Path.Combine(sampleDir, "extension.json");
        var sample = new CustomExtensionDto
        {
            Id = "local-dev-utilities",
            Name = "Dev Utilities (Custom)",
            Description = "Sample local plugin with Output, Dynamic List, Shell & URL commands.",
            Author = Environment.UserName,
            Category = "Developer",
            Icon = "terminal",
            Version = "1.1.0",
            Commands = new List<CustomExtensionCommandDto>
            {
                new()
                {
                    Id = "check-port",
                    Title = "Check Local Port",
                    Subtitle = "Check which process owns a TCP port",
                    Kind = "script",
                    Mode = "output",
                    Command = "port-check.ps1",
                    Placeholder = "Port (default 3000)"
                },
                new()
                {
                    Id = "top-ram-list",
                    Title = "Top Memory Apps (Dynamic List)",
                    Subtitle = "Example JSON list plugin showing top 15 processes by RAM",
                    Kind = "script",
                    Mode = "list",
                    Command = "top-memory-list.ps1"
                },
                new()
                {
                    Id = "public-ip",
                    Title = "Copy Public IP Address",
                    Subtitle = "Fetch your public IPv4 address and copy it",
                    Kind = "http",
                    Mode = "copy",
                    Command = "https://api.ipify.org"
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
        SetInstalled(sample.Id, true);
        return sampleDir;
    }

    private string CreateWebShortcutsTemplate()
    {
        var dir = Path.Combine(ExtensionsDirectory, "web-search-pack");
        Directory.CreateDirectory(dir);
        var manifest = new CustomExtensionDto
        {
            Id = "local-web-search-pack",
            Name = "Web Search Pack",
            Description = "Instant search commands for GitHub, Stack Overflow, MDN, YouTube & Wikipedia.",
            Author = Environment.UserName,
            Category = "Web",
            Icon = "globe",
            Version = "1.0.0",
            Commands = new List<CustomExtensionCommandDto>
            {
                new() { Id = "yt", Title = "Search YouTube", Subtitle = "Search videos on YouTube", Kind = "url", Command = "https://www.youtube.com/results?search_query={query}", Placeholder = "YouTube query..." },
                new() { Id = "so", Title = "Search Stack Overflow", Subtitle = "Find programming answers", Kind = "url", Command = "https://stackoverflow.com/search?q={query}", Placeholder = "Error or question..." },
                new() { Id = "mdn", Title = "Search MDN Web Docs", Subtitle = "Search HTML, CSS & JS docs", Kind = "url", Command = "https://developer.mozilla.org/en-US/search?q={query}", Placeholder = "Web API or CSS..." },
                new() { Id = "wiki", Title = "Search Wikipedia", Subtitle = "Open Wikipedia search", Kind = "url", Command = "https://en.wikipedia.org/w/index.php?search={query}", Placeholder = "Topic..." },
                new() { Id = "reddit", Title = "Search Reddit", Subtitle = "Search posts on Reddit", Kind = "url", Command = "https://www.reddit.com/search/?q={query}", Placeholder = "Reddit query..." },
            }
        };
        File.WriteAllText(Path.Combine(dir, "extension.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        SetInstalled(manifest.Id, true);
        return dir;
    }

    private string CreateSystemToolsTemplate()
    {
        var dir = Path.Combine(ExtensionsDirectory, "windows-power-tools");
        Directory.CreateDirectory(dir);
        var manifest = new CustomExtensionDto
        {
            Id = "local-windows-power-tools",
            Name = "Windows Power Tools",
            Description = "Inline PowerShell commands: Disk space, Flush DNS, Battery/Uptime & Environment Variables.",
            Author = Environment.UserName,
            Category = "System",
            Icon = "cpu",
            Version = "1.0.0",
            Commands = new List<CustomExtensionCommandDto>
            {
                new()
                {
                    Id = "disk-space",
                    Title = "Check Disk Space",
                    Subtitle = "Show free & used space on all local drives",
                    Kind = "shell",
                    Mode = "output",
                    Command = "Get-PSDrive -PSProvider FileSystem | Select-Object Name, @{N='UsedGB';E={[math]::Round($_.Used/1GB,1)}}, @{N='FreeGB';E={[math]::Round($_.Free/1GB,1)}} | Format-Table -AutoSize"
                },
                new()
                {
                    Id = "uptime",
                    Title = "System Uptime & OS Info",
                    Subtitle = "Display Windows uptime and build version",
                    Kind = "shell",
                    Mode = "output",
                    Command = "$os = Get-CimInstance Win32_OperatingSystem; $up = (Get-Date) - $os.LastBootUpTime; Write-Output \"OS: $($os.Caption) ($($os.Version))\"; Write-Output \"Uptime: $($up.Days)d $($up.Hours)h $($up.Minutes)m\"; Write-Output \"Last Boot: $($os.LastBootUpTime)\""
                },
                new()
                {
                    Id = "flush-dns",
                    Title = "Flush DNS Cache",
                    Subtitle = "Clear the Windows DNS resolver cache",
                    Kind = "shell",
                    Mode = "toast",
                    Command = "ipconfig /flushdns | Select-String 'Successfully'"
                },
                new()
                {
                    Id = "env-vars",
                    Title = "Browse Environment Variables",
                    Subtitle = "Search & copy Windows environment variables",
                    Kind = "shell",
                    Mode = "list",
                    Command = "Get-ChildItem Env: | Sort-Object Name | ForEach-Object { [PSCustomObject]@{ title=$_.Name; subtitle=$_.Value; tag='ENV'; copy=$_.Value } } | ConvertTo-Json -Compress"
                }
            }
        };
        File.WriteAllText(Path.Combine(dir, "extension.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        SetInstalled(manifest.Id, true);
        return dir;
    }

    public async Task<ScriptRunResultDto> RunCustomCommandAsync(string extFolder, CustomExtensionCommandDto cmd, string? argument, string? clipboardText = null)
    {
        var arg = argument ?? "";
        var clip = clipboardText ?? "";

        if (string.Equals(cmd.Kind, "url", StringComparison.OrdinalIgnoreCase))
        {
            var url = cmd.Command
                .Replace("{query}", Uri.EscapeDataString(arg))
                .Replace("{clipboard}", Uri.EscapeDataString(clip));
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return new ScriptRunResultDto { ExitCode = 0, Stdout = $"Opened {url}" };
        }

        if (string.Equals(cmd.Kind, "http", StringComparison.OrdinalIgnoreCase))
        {
            var swHttp = Stopwatch.StartNew();
            var url = cmd.Command
                .Replace("{query}", Uri.EscapeDataString(arg))
                .Replace("{clipboard}", Uri.EscapeDataString(clip));
            var body = await Http.GetStringAsync(url);
            swHttp.Stop();
            return new ScriptRunResultDto { ExitCode = 0, Stdout = body, DurationMs = swHttp.ElapsedMilliseconds };
        }

        if (string.Equals(cmd.Kind, "shell", StringComparison.OrdinalIgnoreCase))
        {
            var psCmd = cmd.Command
                .Replace("{query}", arg.Replace("'", "''"))
                .Replace("{clipboard}", clip.Replace("'", "''"));
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(psCmd));
            return await RunProcessAsync("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", string.IsNullOrWhiteSpace(extFolder) ? ExtensionsDirectory : extFolder);
        }

        // Script command relative to extension folder
        var fullScript = Path.IsPathRooted(cmd.Command) ? cmd.Command : Path.Combine(extFolder, cmd.Command);
        if (!File.Exists(fullScript))
            return new ScriptRunResultDto { ExitCode = 1, Stderr = $"Script not found: {fullScript}" };

        var ext = Path.GetExtension(fullScript).ToLowerInvariant();
        var effectiveArg = string.IsNullOrWhiteSpace(arg) && cmd.Command.Contains("{clipboard}") ? clip : arg;
        var argStr = string.IsNullOrWhiteSpace(effectiveArg) ? "" : $"\"{effectiveArg.Replace("\"", "\\\"")}\"";
        var (exe, procArgs) = ext switch
        {
            ".ps1" => ("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{fullScript}\" {argStr}"),
            ".py" => ("python", $"\"{fullScript}\" {argStr}"),
            ".js" => ("node", $"\"{fullScript}\" {argStr}"),
            _ => ("cmd.exe", $"/c \"\"{fullScript}\" {argStr}\"")
        };

        return await RunProcessAsync(exe, procArgs, extFolder);
    }

    private static async Task<ScriptRunResultDto> RunProcessAsync(string exe, string procArgs, string workDir)
    {
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = procArgs,
            WorkingDirectory = Directory.Exists(workDir) ? workDir : Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        if (p == null) return new ScriptRunResultDto { ExitCode = 1, Stderr = "Failed to launch process." };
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

    private static string SanitizeFolderName(string raw)
    {
        var cleaned = Regex.Replace(raw.Trim().ToLowerInvariant(), @"[^a-z0-9._-]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(cleaned) ? $"ext-{Guid.NewGuid():N}"[..12] : cleaned;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(sourceDir))
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
    }
}
