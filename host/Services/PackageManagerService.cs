using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RaycastPersonal.Services;

public sealed class PackageManagerService
{
    private static readonly Regex SafePackageIdRegex = new(@"^[A-Za-z0-9._+\-]+$", RegexOptions.Compiled);

    private static readonly HttpClient ChocoHttp = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.TryParseAdd("nstart77/1.3.0");
        client.DefaultRequestHeaders.Accept.TryParseAdd("application/atom+xml");
        client.DefaultRequestHeaders.Accept.TryParseAdd("application/xml");
        return client;
    }

    public PackageManagerStatusDto GetStatus() => new()
    {
        WingetAvailable = FindWingetExe() != null,
        ChocoAvailable = FindChocoExe() != null
    };

    public async Task<List<PackageItemDto>> SearchAsync(string query, string source = "all", int limit = 24, CancellationToken ct = default)
    {
        var q = (query ?? "").Trim();
        if (q.Length < 2) return new List<PackageItemDto>();

        var src = (source ?? "all").ToLowerInvariant();
        Task<List<PackageItemDto>> wingetTask = (src is "all" or "winget")
            ? SearchWingetAsync(q, ct)
            : Task.FromResult(new List<PackageItemDto>());

        Task<List<PackageItemDto>> chocoTask = (src is "all" or "choco")
            ? SearchChocolateyAsync(q, ct)
            : Task.FromResult(new List<PackageItemDto>());

        await Task.WhenAll(wingetTask, chocoTask);

        var wg = wingetTask.Result;
        var ch = chocoTask.Result;

        // Interleave results when both sources are searched so both Winget & Chocolatey appear immediately
        var combined = new List<PackageItemDto>(wg.Count + ch.Count);
        if (src == "all")
        {
            int max = Math.Max(wg.Count, ch.Count);
            for (int i = 0; i < max; i++)
            {
                if (i < wg.Count) combined.Add(wg[i]);
                if (i < ch.Count) combined.Add(ch[i]);
            }
        }
        else
        {
            combined.AddRange(wg);
            combined.AddRange(ch);
        }

        return combined
            .OrderByDescending(p => p.Name.Equals(q, StringComparison.OrdinalIgnoreCase) || p.Id.Equals(q, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => p.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) || p.Id.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Clamp(limit, 1, 60))
            .ToList();
    }

    private static async Task<List<PackageItemDto>> SearchWingetAsync(string query, CancellationToken ct)
    {
        var results = new List<PackageItemDto>();
        var exe = FindWingetExe();
        if (exe == null) return results;

        var sanitized = query.Replace("\"", "").Replace("&", " ").Replace("|", " ").Trim();
        if (string.IsNullOrWhiteSpace(sanitized)) return results;

        try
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
            psi.ArgumentList.Add("search");
            psi.ArgumentList.Add(sanitized);
            psi.ArgumentList.Add("--accept-source-agreements");
            psi.ArgumentList.Add("-n");
            psi.ArgumentList.Add("20");

            using var proc = Process.Start(psi);
            if (proc == null) return results;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));

            var output = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            try { await proc.WaitForExitAsync(timeoutCts.Token); } catch { }

            results.AddRange(ParseWingetSearchOutput(output));
        }
        catch { }

        return results;
    }

    private static List<PackageItemDto> ParseWingetSearchOutput(string raw)
    {
        var list = new List<PackageItemDto>();
        if (string.IsNullOrWhiteSpace(raw)) return list;

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        int headerIdx = -1;
        int colId = -1, colVer = -1, colMatch = -1, colSrc = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            var clean = lines[i].TrimStart('\r', ' ', '-', '\\', '|', '/');
            int idxName = lines[i].IndexOf("Name", StringComparison.Ordinal);
            int idxId = lines[i].IndexOf("Id", StringComparison.Ordinal);
            int idxVer = lines[i].IndexOf("Version", StringComparison.Ordinal);
            if (idxName >= 0 && idxId > idxName && idxVer > idxId)
            {
                headerIdx = i;
                colId = idxId;
                colVer = idxVer;
                colMatch = lines[i].IndexOf("Match", StringComparison.Ordinal);
                colSrc = lines[i].IndexOf("Source", StringComparison.Ordinal);
                break;
            }
        }

        if (headerIdx < 0) return list;

        for (int i = headerIdx + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            var trimmed = line.Trim();
            if (trimmed.StartsWith("---", StringComparison.Ordinal) ||
                trimmed.StartsWith("<", StringComparison.Ordinal) ||
                trimmed.Contains("No package found", StringComparison.OrdinalIgnoreCase))
                continue;
            if (line.Length <= colId) continue;

            string name = SafeSlice(line, 0, colId).Trim();
            int idEnd = colVer;
            string id = SafeSlice(line, colId, idEnd).Trim();

            int verEnd = colMatch > colVer ? colMatch : (colSrc > colVer ? colSrc : line.Length);
            string version = SafeSlice(line, colVer, verEnd).Trim();

            string src = "winget";
            if (colSrc > 0 && line.Length > colSrc)
            {
                var rawSrc = line[colSrc..].Trim();
                if (!string.IsNullOrEmpty(rawSrc)) src = rawSrc;
            }

            if (string.IsNullOrWhiteSpace(id) || id.Contains(' ')) continue;
            if (string.IsNullOrWhiteSpace(name)) name = id;

            list.Add(new PackageItemDto
            {
                Id = id,
                Name = name,
                Version = version,
                Source = src.Equals("msstore", StringComparison.OrdinalIgnoreCase) ? "msstore" : "winget",
                Manager = "winget",
                Summary = src.Equals("msstore", StringComparison.OrdinalIgnoreCase)
                    ? "Microsoft Store package via Winget"
                    : "Windows Package Manager (winget)",
                Author = "",
                PackageUrl = $"https://winstall.app/apps/{Uri.EscapeDataString(id)}",
                InstallCommand = $"winget install --id \"{id}\" --exact --accept-package-agreements --accept-source-agreements"
            });
        }

        return list;
    }

    private static string SafeSlice(string s, int start, int end)
    {
        if (start < 0 || start >= s.Length) return "";
        int clampedEnd = Math.Clamp(end, start, s.Length);
        return s[start..clampedEnd];
    }

    private static async Task<List<PackageItemDto>> SearchChocolateyAsync(string query, CancellationToken ct)
    {
        var results = new List<PackageItemDto>();
        try
        {
            var escaped = query.Replace("'", "''");
            var url = $"https://community.chocolatey.org/api/v2/Search()?$filter=IsLatestVersion&searchTerm='{Uri.EscapeDataString(escaped)}'&targetFramework=''&includePrerelease=false&$top=15";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await ChocoHttp.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                var xml = await resp.Content.ReadAsStringAsync(ct);
                var doc = XDocument.Parse(xml);
                XNamespace atom = "http://www.w3.org/2005/Atom";
                XNamespace d = "http://schemas.microsoft.com/ado/2007/08/dataservices";
                XNamespace m = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata";

                foreach (var entry in doc.Descendants(atom + "entry"))
                {
                    var id = entry.Element(atom + "title")?.Value.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    var props = entry.Element(m + "properties");
                    var title = props?.Element(d + "Title")?.Value.Trim();
                    var version = props?.Element(d + "Version")?.Value.Trim() ?? "";
                    var summary = entry.Element(atom + "summary")?.Value.Trim()
                        ?? props?.Element(d + "Summary")?.Value.Trim()
                        ?? "";
                    var author = entry.Element(atom + "author")?.Element(atom + "name")?.Value.Trim() ?? "";

                    results.Add(new PackageItemDto
                    {
                        Id = id,
                        Name = string.IsNullOrWhiteSpace(title) ? id : title,
                        Version = version,
                        Source = "chocolatey",
                        Manager = "choco",
                        Summary = summary,
                        Author = author,
                        PackageUrl = $"https://community.chocolatey.org/packages/{Uri.EscapeDataString(id)}",
                        InstallCommand = $"choco install {id} -y"
                    });
                }

                return results;
            }
        }
        catch { }

        // CLI fallback if offline/firewall blocked HTTP feed and choco.exe is installed locally
        var chocoExe = FindChocoExe();
        if (chocoExe != null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = chocoExe,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                psi.ArgumentList.Add("search");
                psi.ArgumentList.Add(query);
                psi.ArgumentList.Add("--limit-output");
                psi.ArgumentList.Add("--page-size=15");

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var output = await proc.StandardOutput.ReadToEndAsync(ct);
                    foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = line.Split('|');
                        if (parts.Length < 2) continue;
                        var id = parts[0].Trim();
                        var ver = parts[1].Trim();
                        if (string.IsNullOrWhiteSpace(id)) continue;

                        results.Add(new PackageItemDto
                        {
                            Id = id,
                            Name = id,
                            Version = ver,
                            Source = "chocolatey",
                            Manager = "choco",
                            Summary = "Chocolatey Community package",
                            Author = "",
                            PackageUrl = $"https://community.chocolatey.org/packages/{Uri.EscapeDataString(id)}",
                            InstallCommand = $"choco install {id} -y"
                        });
                    }
                }
            }
            catch { }
        }

        return results;
    }

    public (bool Ok, string Message) InstallPackage(string manager, string id, string? name = null, bool asAdmin = false)
    {
        if (!ValidatePackageId(id))
            return (false, "Invalid package identifier.");

        var display = string.IsNullOrWhiteSpace(name) ? id : name;
        if (manager.Equals("choco", StringComparison.OrdinalIgnoreCase))
        {
            var chocoExe = FindChocoExe();
            var cmd = chocoExe != null
                ? $"& '{chocoExe}' install '{id}' -y"
                : $"Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; iex ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1')); & \"$env:ProgramData\\chocolatey\\bin\\choco.exe\" install '{id}' -y";

            return LaunchInteractivePowerShell($"Installing {display} via Chocolatey", cmd, asAdmin: true)
                ? (true, chocoExe != null ? $"Installing {display} via Chocolatey..." : $"Installing Chocolatey + {display}...")
                : (false, "Could not start elevated installer window.");
        }

        if (FindWingetExe() == null)
            return (false, "Winget is not installed on this system.");

        var wgCmd = $"winget install --id '{id}' --exact --accept-package-agreements --accept-source-agreements";
        return LaunchInteractivePowerShell($"Installing {display} via Winget", wgCmd, asAdmin)
            ? (true, $"Installing {display} via Winget...")
            : (false, "Failed to launch Winget installer.");
    }

    public (bool Ok, string Message) UpgradePackage(string manager, string id)
    {
        if (!ValidatePackageId(id))
            return (false, "Invalid package identifier.");

        if (manager.Equals("choco", StringComparison.OrdinalIgnoreCase))
        {
            var chocoExe = FindChocoExe();
            if (chocoExe == null) return (false, "Chocolatey is not installed yet.");
            return LaunchInteractivePowerShell($"Upgrading {id} via Chocolatey", $"& '{chocoExe}' upgrade '{id}' -y", asAdmin: true)
                ? (true, $"Upgrading {id} via Chocolatey...")
                : (false, "Failed to launch upgrade window.");
        }

        if (FindWingetExe() == null)
            return (false, "Winget is not installed on this system.");

        return LaunchInteractivePowerShell($"Upgrading {id} via Winget", $"winget upgrade --id '{id}' --exact --accept-package-agreements --accept-source-agreements", asAdmin: false)
            ? (true, $"Upgrading {id} via Winget...")
            : (false, "Failed to launch Winget upgrade.");
    }

    public (bool Ok, string Message) UninstallPackage(string manager, string id)
    {
        if (!ValidatePackageId(id))
            return (false, "Invalid package identifier.");

        if (manager.Equals("choco", StringComparison.OrdinalIgnoreCase))
        {
            var chocoExe = FindChocoExe();
            if (chocoExe == null) return (false, "Chocolatey is not installed yet.");
            return LaunchInteractivePowerShell($"Uninstalling {id} via Chocolatey", $"& '{chocoExe}' uninstall '{id}' -y", asAdmin: true)
                ? (true, $"Uninstalling {id} via Chocolatey...")
                : (false, "Failed to launch uninstall window.");
        }

        if (FindWingetExe() == null)
            return (false, "Winget is not installed on this system.");

        return LaunchInteractivePowerShell($"Uninstalling {id} via Winget", $"winget uninstall --id '{id}' --exact", asAdmin: false)
            ? (true, $"Uninstalling {id} via Winget...")
            : (false, "Failed to launch Winget uninstaller.");
    }

    public (bool Ok, string Message) InstallChocolatey()
    {
        if (FindChocoExe() != null)
            return (true, "Chocolatey is already installed.");

        const string script = "Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; iex ((New-Object System.Net.WebClient).DownloadString('https://community.chocolatey.org/install.ps1'))";
        return LaunchInteractivePowerShell("Installing Chocolatey Package Manager", script, asAdmin: true)
            ? (true, "Launching elevated Chocolatey installer...")
            : (false, "Failed to launch elevated Chocolatey installer.");
    }

    private static bool ValidatePackageId(string id)
    {
        return !string.IsNullOrWhiteSpace(id) && id.Length <= 160 && SafePackageIdRegex.IsMatch(id);
    }

    private static bool LaunchInteractivePowerShell(string title, string command, bool asAdmin)
    {
        try
        {
            var fullScript = $"$Host.UI.RawUI.WindowTitle = '{title.Replace("'", "''")}'; Write-Host '==> {title.Replace("'", "''")}' -ForegroundColor Cyan; {command}; Write-Host ''; Read-Host 'Press Enter to close this window'";
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(fullScript));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                UseShellExecute = true,
                Verb = asAdmin ? "runas" : ""
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindWingetExe()
    {
        var winApps = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(winApps)) return winApps;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "winget.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string? FindChocoExe()
    {
        var defaultChoco = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "chocolatey", "bin", "choco.exe");
        if (File.Exists(defaultChoco)) return defaultChoco;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "choco.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
