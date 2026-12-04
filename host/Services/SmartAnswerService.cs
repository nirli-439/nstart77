using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

/// <summary>
/// Backend for root-search "smart answers":
///  - Weather and city lookup via the free Open-Meteo APIs (no key), cached for 10 minutes.
///  - Headless one-shot questions to the Claude Code / Codex / Gemini CLIs. The prompt is
///    always sent on stdin (never on a command line), so no shell quoting is involved even
///    when the CLI is an npm <c>.cmd</c> shim. 60s timeout, cancellable (kills the process tree).
/// </summary>
public static class SmartAnswerService
{
    private static readonly HttpClient Http = CreateHttp();
    private static readonly ConcurrentDictionary<string, (DateTime At, object Value)> Cache = new();
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Running = new();
    private static readonly TimeSpan WeatherTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GeoTtl = TimeSpan.FromHours(12);

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("nstart77/1.0");
        return h;
    }

    // ---------- Geocoding / weather ----------

    private sealed record Place(string Name, string Country, string Admin1, double Lat, double Lon, string Timezone);

    private static async Task<Place?> GeocodeOneAsync(string name, string lang)
    {
        name = name.Trim();
        if (name.Length < 2) return null;
        var key = $"geo|{lang}|{name.ToLowerInvariant()}";
        if (Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < GeoTtl) return hit.Value as Place;

        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count=1&language={(lang == "he" ? "he" : "en")}&format=json";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        Place? place = null;
        if (doc.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array && results.GetArrayLength() > 0)
        {
            var r = results[0];
            place = new Place(
                Str(r, "name"), Str(r, "country"), Str(r, "admin1"),
                r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(),
                Str(r, "timezone"));
        }
        if (place != null) Cache[key] = (DateTime.UtcNow, place);
        return place;
    }

    /// <summary>Tries each candidate name in order (e.g. "בחיפה" then "חיפה") until one resolves.</summary>
    private static async Task<Place?> GeocodeAsync(IEnumerable<string> names, string lang)
    {
        foreach (var n in names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
        {
            var p = await GeocodeOneAsync(n, lang);
            if (p != null) return p;
        }
        return null;
    }

    private static string Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double? Num(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static async Task<object> GeocodeForBridgeAsync(IEnumerable<string> names, string lang)
    {
        try
        {
            var p = await GeocodeAsync(names, lang);
            if (p == null) return new { ok = false, message = "Place not found" };
            return new { ok = true, name = p.Name, country = p.Country, admin1 = p.Admin1, latitude = p.Lat, longitude = p.Lon, timezone = p.Timezone };
        }
        catch (Exception ex)
        {
            return new { ok = false, message = ex.Message };
        }
    }

    public static async Task<object> WeatherAsync(IEnumerable<string> names, string lang)
    {
        try
        {
            var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
            if (list.Count == 0) return new { ok = false, message = "No city" };
            var key = $"wx|{lang}|{string.Join("|", list).ToLowerInvariant()}";
            if (Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < WeatherTtl) return hit.Value;

            var place = await GeocodeAsync(list, lang);
            if (place == null) return new { ok = false, message = "City not found" };

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var url = "https://api.open-meteo.com/v1/forecast" +
                      $"?latitude={place.Lat.ToString(inv)}&longitude={place.Lon.ToString(inv)}" +
                      "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m,is_day" +
                      "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                      "&timezone=auto&forecast_days=7";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var root = doc.RootElement;

            object? current = null;
            if (root.TryGetProperty("current", out var c))
            {
                current = new
                {
                    temperature = Num(c, "temperature_2m"),
                    feelsLike = Num(c, "apparent_temperature"),
                    humidity = Num(c, "relative_humidity_2m"),
                    windSpeed = Num(c, "wind_speed_10m"),
                    code = (int)(Num(c, "weather_code") ?? 0),
                    isDay = (Num(c, "is_day") ?? 1) > 0,
                    time = Str(c, "time"),
                };
            }

            var daily = new List<object>();
            if (root.TryGetProperty("daily", out var d) && d.TryGetProperty("time", out var times))
            {
                var n = times.GetArrayLength();
                for (var i = 0; i < n; i++)
                {
                    daily.Add(new
                    {
                        date = times[i].GetString() ?? "",
                        code = (int)(At(d, "weather_code", i) ?? 0),
                        max = At(d, "temperature_2m_max", i),
                        min = At(d, "temperature_2m_min", i),
                        precipitation = At(d, "precipitation_probability_max", i),
                    });
                }
            }

            object result = new
            {
                ok = true,
                city = place.Name,
                country = place.Country,
                admin1 = place.Admin1,
                timezone = place.Timezone,
                latitude = place.Lat,
                longitude = place.Lon,
                current,
                daily,
                fetchedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            Cache[key] = (DateTime.UtcNow, result);
            return result;
        }
        catch (Exception ex)
        {
            return new { ok = false, message = ex.Message };
        }
    }

    private static double? At(JsonElement parent, string prop, int i)
    {
        if (!parent.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array || i >= arr.GetArrayLength()) return null;
        var v = arr[i];
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }

    // ---------- Headless AI CLI ----------

    private static readonly Regex Ansi = new(@"\x1B\[[0-?]*[ -/]*[@-~]|\x1B\][^\x07]*\x07", RegexOptions.Compiled);

    /// <summary>
    /// Resolves how to start a CLI without a shell. npm shims (gemini.cmd / codex.cmd / claude.cmd)
    /// are unwrapped to <c>node.exe &lt;script.js&gt;</c> when possible; otherwise they are run via
    /// cmd.exe with fixed, constant arguments only (the user's text goes through stdin).
    /// </summary>
    private static (string File, List<string> Prefix) ResolveLauncher(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".cmd" or ".bat")
        {
            try
            {
                var text = File.ReadAllText(path);
                var m = Regex.Match(text, @"""%~?dp0%?\\?([^""]+?\.(?:js|mjs|cjs))""", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    var dir = Path.GetDirectoryName(path) ?? "";
                    var script = Path.GetFullPath(Path.Combine(dir, m.Groups[1].Value.TrimStart('\\')));
                    var localNode = Path.Combine(dir, "node.exe");
                    var node = File.Exists(localNode) ? localNode : AiCliLauncher.ResolveExecutable("node", new[] { @"C:\Program Files\nodejs" });
                    if (File.Exists(script) && node != null && node.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        return (node, new List<string> { script });
                }
            }
            catch { }
            return ("cmd.exe", new List<string> { "/d", "/s", "/c", path });
        }
        if (ext == ".ps1")
            return ("powershell.exe", new List<string> { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path });
        return (path, new List<string>());
    }

    private static string WorkDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nstart77-ask");
        try { Directory.CreateDirectory(dir); } catch { }
        return Directory.Exists(dir) ? dir : Path.GetTempPath();
    }

    public static async Task<object> AskAsync(string cliId, string prompt, string requestId, int timeoutSeconds = 60)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return new { ok = false, message = "Empty question" };
        var clis = AiCliLauncher.Detect();
        var cli = clis.FirstOrDefault(c => string.Equals(c.Id, cliId, StringComparison.OrdinalIgnoreCase))
                  ?? clis.FirstOrDefault(c => c.Installed);
        if (cli == null) return new { ok = false, message = "No AI CLI found", notInstalled = true };
        if (!cli.Installed)
        {
            cli = AiCliLauncher.Detect(force: true).First(c => c.Id == cli.Id);
            if (!cli.Installed) return new { ok = false, message = $"{cli.Name} is not installed", notInstalled = true, cli = cli.Id };
        }

        var (file, prefix) = ResolveLauncher(cli.Path);
        var args = new List<string>(prefix);
        string? outFile = null;
        switch (cli.Id)
        {
            case "claude":
                args.AddRange(new[] { "-p", "--output-format", "text" });
                break;
            case "codex":
                outFile = Path.Combine(WorkDir(), $"codex-{Guid.NewGuid():N}.txt");
                args.AddRange(new[] { "exec", "--skip-git-repo-check", "--ephemeral", "--sandbox", "read-only", "--color", "never", "-o", outFile, "-" });
                break;
            case "gemini":
                // -p takes a string that is appended to stdin; keep it constant and send the question on stdin.
                args.AddRange(new[] { "-p", "Answer the request above." });
                break;
            default:
                return new { ok = false, message = $"Unsupported CLI: {cli.Id}" };
        }

        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = WorkDir(),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["FORCE_COLOR"] = "0";

        timeoutSeconds = Math.Clamp(timeoutSeconds, 5, 300);
        var userCts = new CancellationTokenSource();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(userCts.Token, timeoutCts.Token);
        var id = string.IsNullOrWhiteSpace(requestId) ? Guid.NewGuid().ToString("N") : requestId;
        if (Running.TryRemove(id, out var prev)) { try { prev.Cancel(); } catch { } }
        Running[id] = userCts;
        var sw = Stopwatch.StartNew();
        Process? p = null;
        try
        {
            p = Process.Start(psi);
            if (p == null) return new { ok = false, message = "Could not start " + cli.Name };
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();
            try
            {
                await p.StandardInput.WriteAsync(prompt);
                p.StandardInput.Close();
            }
            catch { /* process may have exited early; read its error below */ }

            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                var timedOut = !userCts.IsCancellationRequested;
                return new { ok = false, cancelled = !timedOut, message = timedOut ? $"{cli.Name} timed out after {timeoutSeconds}s" : "Cancelled", cli = cli.Id };
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            var answer = stdout;
            if (outFile != null && File.Exists(outFile))
            {
                try { answer = await File.ReadAllTextAsync(outFile, Encoding.UTF8); } catch { }
            }
            answer = Ansi.Replace(answer ?? "", "").Trim();
            if (p.ExitCode != 0 || answer.Length == 0)
            {
                var err = Ansi.Replace(stderr ?? "", "").Trim();
                if (err.Length > 600) err = err[^600..];
                var msg = answer.Length > 0 ? answer : (err.Length > 0 ? err : $"{cli.Name} exited with code {p.ExitCode}");
                return new { ok = false, message = msg, cli = cli.Id, exitCode = p.ExitCode };
            }
            return new { ok = true, answer, cli = cli.Id, cliName = cli.Name, elapsedMs = sw.ElapsedMilliseconds };
        }
        catch (Exception ex)
        {
            try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch { }
            return new { ok = false, message = ex.Message, cli = cli.Id };
        }
        finally
        {
            Running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(id, userCts));
            p?.Dispose();
            if (outFile != null) { try { File.Delete(outFile); } catch { } }
        }
    }

    public static bool Cancel(string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId)) return false;
        if (Running.TryRemove(requestId, out var cts))
        {
            try { cts.Cancel(); } catch { }
            return true;
        }
        return false;
    }

    /// <summary>Opens the CLI interactively in the user's home folder (Windows Terminal tab).</summary>
    public static (bool Ok, string Message) ContinueInTerminal(string cliId)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return AiCliLauncher.OpenCliInFolder(cliId, home);
    }
}
