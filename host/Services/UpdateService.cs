using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class UpdateService
{
    public const string LatestReleaseApi = "https://api.github.com/repos/nirli-439/nstart77/releases/latest";
    public const string ReleasesUrl = "https://github.com/nirli-439/nstart77/releases";

    private static readonly HttpClient ApiHttp = CreateClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadHttp = CreateClient(TimeSpan.FromMinutes(10));

    private int _installing;

    public UpdateCheckDto? LastCheck { get; private set; }

    public string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public bool IsSelfContained => File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        c.DefaultRequestHeaders.UserAgent.TryParseAdd($"nstart77/{ver}");
        c.DefaultRequestHeaders.Accept.TryParseAdd("application/vnd.github+json");
        return c;
    }

    public async Task<UpdateCheckDto> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        var dto = new UpdateCheckDto
        {
            CurrentVersion = CurrentVersion,
            IsSelfContained = IsSelfContained,
            ReleaseUrl = ReleasesUrl
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            using var resp = await ApiHttp.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                dto.Error = $"GitHub API returned {(int)resp.StatusCode} ({resp.ReasonPhrase})";
                LastCheck = dto;
                return dto;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            var latestVerStr = NormalizeVersionString(tag);
            dto.LatestVersion = latestVerStr;
            dto.ReleaseName = root.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? tag) : tag;
            dto.ReleaseNotes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";
            dto.ReleaseUrl = root.TryGetProperty("html_url", out var htmlEl) ? (htmlEl.GetString() ?? ReleasesUrl) : ReleasesUrl;
            dto.PublishedAt = root.TryGetProperty("published_at", out var pubEl) ? (pubEl.GetString() ?? "") : "";

            if (Version.TryParse(CurrentVersion, out var curV) && Version.TryParse(latestVerStr, out var latV))
            {
                dto.UpdateAvailable = latV > curV;
            }

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                string? standaloneName = null, standaloneUrl = null;
                long standaloneSize = 0;
                string? net8Name = null, net8Url = null;
                long net8Size = 0;

                foreach (var a in assetsEl.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var an) ? (an.GetString() ?? "") : "";
                    var url = a.TryGetProperty("browser_download_url", out var au) ? (au.GetString() ?? "") : "";
                    long size = a.TryGetProperty("size", out var asz) && asz.TryGetInt64(out var sVal) ? sVal : 0;

                    if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        dto.ChecksumsUrl = url;
                        continue;
                    }

                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    {
                        if (name.EndsWith("-net8.zip", StringComparison.OrdinalIgnoreCase))
                        {
                            net8Name = name;
                            net8Url = url;
                            net8Size = size;
                        }
                        else
                        {
                            standaloneName = name;
                            standaloneUrl = url;
                            standaloneSize = size;
                        }
                    }
                }

                if (IsSelfContained)
                {
                    dto.AssetName = standaloneName ?? net8Name;
                    dto.DownloadUrl = standaloneUrl ?? net8Url;
                    dto.AssetSizeBytes = standaloneUrl != null ? standaloneSize : net8Size;
                }
                else
                {
                    dto.AssetName = net8Name ?? standaloneName;
                    dto.DownloadUrl = net8Url ?? standaloneUrl;
                    dto.AssetSizeBytes = net8Url != null ? net8Size : standaloneSize;
                }
            }

            LastCheck = dto;
            return dto;
        }
        catch (Exception ex)
        {
            dto.Error = ex.Message;
            LastCheck = dto;
            return dto;
        }
    }

    public async Task<(bool Ok, string Message)> DownloadAndInstallAsync(
        Action quitApp,
        Action<string, object?> broadcastEvent,
        CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _installing, 1, 0) != 0)
            return (false, "An update installation is already in progress.");

        try
        {
            var check = LastCheck;
            if (check == null || string.IsNullOrWhiteSpace(check.DownloadUrl))
            {
                broadcastEvent("update:progress", new { stage = "checking", percent = 0, message = "Checking GitHub release..." });
                check = await CheckForUpdatesAsync(ct);
            }

            if (!string.IsNullOrEmpty(check.Error))
                return (false, check.Error);
            if (!check.UpdateAvailable)
                return (false, $"Already running the latest version (v{CurrentVersion}).");
            if (string.IsNullOrWhiteSpace(check.DownloadUrl) || string.IsNullOrWhiteSpace(check.AssetName))
                return (false, "No compatible Windows x64 zip asset found on the release.");

            var tempRoot = Path.Combine(Path.GetTempPath(), "nstart77-update");
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
            Directory.CreateDirectory(tempRoot);

            var zipPath = Path.Combine(tempRoot, "update.zip");
            var extractDir = Path.Combine(tempRoot, "extracted");

            // 1. Download archive with streaming progress
            broadcastEvent("update:progress", new { stage = "downloading", percent = 0, message = $"Downloading {check.AssetName}..." });
            using (var resp = await DownloadHttp.GetAsync(check.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var totalBytes = resp.Content.Headers.ContentLength ?? check.AssetSizeBytes;
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buf = new byte[81920];
                long readTotal = 0;
                int lastPct = -1;
                var lastEmit = DateTime.UtcNow;

                while (true)
                {
                    int n = await netStream.ReadAsync(buf, ct);
                    if (n <= 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    readTotal += n;

                    int pct = totalBytes > 0 ? (int)Math.Clamp(readTotal * 100 / totalBytes, 0, 100) : 0;
                    if (pct >= lastPct + 2 || (DateTime.UtcNow - lastEmit).TotalMilliseconds >= 200)
                    {
                        lastPct = pct;
                        lastEmit = DateTime.UtcNow;
                        broadcastEvent("update:progress", new
                        {
                            stage = "downloading",
                            percent = pct,
                            message = totalBytes > 0
                                ? $"Downloading {check.AssetName} ({readTotal / (1024.0 * 1024.0):F1} / {totalBytes / (1024.0 * 1024.0):F1} MB)"
                                : $"Downloading {check.AssetName} ({readTotal / (1024.0 * 1024.0):F1} MB)"
                        });
                    }
                }
            }

            // 2. Verify SHA-256 against SHA256SUMS.txt if present
            if (!string.IsNullOrWhiteSpace(check.ChecksumsUrl))
            {
                broadcastEvent("update:progress", new { stage = "verifying", percent = 100, message = "Verifying SHA-256 checksum..." });
                var sumsText = await ApiHttp.GetStringAsync(check.ChecksumsUrl, ct);
                string? expectedHash = null;
                foreach (var line in sumsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && parts[^1].TrimStart('*').Equals(check.AssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        expectedHash = parts[0].ToLowerInvariant();
                        break;
                    }
                }

                if (!string.IsNullOrEmpty(expectedHash))
                {
                    await using var zfs = File.OpenRead(zipPath);
                    var actualBytes = await SHA256.HashDataAsync(zfs, ct);
                    var actualHash = Convert.ToHexString(actualBytes).ToLowerInvariant();
                    if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                        return (false, $"SHA-256 verification failed for {check.AssetName}.");
                }
            }

            // 3. Extract archive
            broadcastEvent("update:progress", new { stage = "extracting", percent = 100, message = "Extracting update package..." });
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            var newExe = Path.Combine(extractDir, "nstart77.exe");
            if (!File.Exists(newExe))
                return (false, "Downloaded archive does not contain nstart77.exe.");

            // 4. Write detached PowerShell swap + relaunch helper
            broadcastEvent("update:progress", new { stage = "restarting", percent = 100, message = "Installing update & restarting nstart77..." });
            var targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var scriptPath = Path.Combine(tempRoot, "apply-update.ps1");
            int currentPid = Environment.ProcessId;

            var script = $$"""
param(
    [int]$WaitPid = {{currentPid}},
    [string]$SourceDir = '{{EscapePsSingleQuoted(extractDir)}}',
    [string]$TargetDir = '{{EscapePsSingleQuoted(targetDir)}}',
    [string]$TempRoot = '{{EscapePsSingleQuoted(tempRoot)}}'
)

$ErrorActionPreference = 'Stop'
$deadline = (Get-Date).AddSeconds(8)
while ((Get-Date) -lt $deadline) {
    $proc = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
    if (-not $proc) { break }
    Start-Sleep -Milliseconds 200
}
$still = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
if ($still) {
    Stop-Process -Id $WaitPid -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
} else {
    Start-Sleep -Milliseconds 400
}

Get-ChildItem -Path $SourceDir -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($SourceDir.Length).TrimStart('\', '/')
    $dest = Join-Path $TargetDir $rel
    $destDir = Split-Path -Parent $dest
    if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }
    for ($try = 0; $try -lt 6; $try++) {
        try {
            Copy-Item -Path $_.FullName -Destination $dest -Force
            break
        } catch {
            if ($try -eq 5) { throw }
            Start-Sleep -Milliseconds 300
        }
    }
}

$exe = Join-Path $TargetDir 'nstart77.exe'
if (Test-Path $exe) {
    Start-Process -FilePath $exe -WorkingDirectory $TargetDir
}

Start-Sleep -Seconds 1
Remove-Item -Path $TempRoot -Recurse -Force -ErrorAction SilentlyContinue
""";

            await File.WriteAllTextAsync(scriptPath, script, ct);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });

            quitApp();
            return (true, $"Installing v{check.LatestVersion} and restarting...");
        }
        catch (Exception ex)
        {
            broadcastEvent("update:progress", new { stage = "error", percent = 0, message = ex.Message });
            return (false, ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _installing, 0);
        }
    }

    private static string NormalizeVersionString(string raw)
    {
        var s = (raw ?? "").Trim().TrimStart('v', 'V');
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return s;
    }

    private static string EscapePsSingleQuoted(string value) => value.Replace("'", "''");
}
