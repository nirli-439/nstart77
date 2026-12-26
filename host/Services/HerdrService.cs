using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

/// <summary>
/// Herdr integration (https://herdr.dev): a desktop terminal-workspace manager for AI coding
/// agents. The window app (<c>herdr-app</c>) arranges spaces / tabs / terminals; the core
/// (<c>herdr-core</c>, aka <c>hc</c>) runs the terminals and talks to agents.
///
/// Everything goes through the two CLIs with <see cref="ProcessStartInfo.ArgumentList"/>
/// (never a shell string), so space names and prompts can't be interpreted by a shell.
/// </summary>
public sealed class HerdrService
{
    public sealed record HerdrTerminal(string Terminal, string? Pane, string? Status, string? App, string? Name);
    public sealed record HerdrTab(string Id, string Name, bool Active, List<HerdrTerminal> Terminals);
    public sealed record HerdrSpace(string Id, string Name, string Folder, string? Machine, bool Active, List<HerdrTab> Tabs);

    private readonly DatabaseService _db;
    private readonly SemaphoreSlim _listLock = new(1, 1);
    private (DateTime At, object Result)? _cache;
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(3);

    public HerdrService(DatabaseService db) => _db = db;

    private static string Local(params string[] parts) =>
        Path.Combine(new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }.Concat(parts).ToArray());

    public static string? AppExe() =>
        FindOnPath("herdr-app.exe") ?? FirstExisting(Local("Programs", "herdr-app", "herdr-app.exe"));

    public static string? CoreExe() =>
        FindOnPath("herdr-core.exe") ?? FindOnPath("hc.exe")
        ?? FirstExisting(Local("Programs", "herdr-core", "herdr-core.exe"), Local("Programs", "herdr-core", "hc.exe"));

    public static bool IsRunning()
    {
        try { return Process.GetProcessesByName("herdr-app").Length > 0; }
        catch { return false; }
    }

    public object GetStatus()
    {
        var app = AppExe();
        var core = CoreExe();
        return new
        {
            installed = app != null,
            appPath = app ?? "",
            corePath = core ?? "",
            coreInstalled = core != null,
            running = IsRunning(),
        };
    }

    public void Invalidate() => _cache = null;

    /// <summary>Spaces / tabs / terminals from <c>herdr-app ls</c> (only works while the window app runs).</summary>
    public async Task<object> ListAsync(bool force = false)
    {
        if (!force && _cache is { } c && DateTime.UtcNow - c.At < CacheFor) return c.Result;
        await _listLock.WaitAsync();
        try
        {
            if (!force && _cache is { } c2 && DateTime.UtcNow - c2.At < CacheFor) return c2.Result;
            object result;
            var app = AppExe();
            if (app == null)
                result = new { ok = false, installed = false, running = false, spaces = Array.Empty<HerdrSpace>(), error = "Herdr is not installed" };
            else if (!IsRunning())
                result = new { ok = true, installed = true, running = false, spaces = Array.Empty<HerdrSpace>(), error = (string?)null };
            else
            {
                var (code, stdout, stderr) = await RunAsync(app, new[] { "ls" }, TimeSpan.FromSeconds(3));
                if (code != 0)
                    result = new { ok = false, installed = true, running = true, spaces = Array.Empty<HerdrSpace>(), error = FirstLine(stderr, stdout) ?? "herdr-app ls failed" };
                else
                {
                    try
                    {
                        result = new { ok = true, installed = true, running = true, spaces = ParseLs(stdout), error = (string?)null };
                    }
                    catch (Exception ex)
                    {
                        result = new { ok = false, installed = true, running = true, spaces = Array.Empty<HerdrSpace>(), error = $"Could not read herdr-app ls: {ex.Message}" };
                    }
                }
            }
            _cache = (DateTime.UtcNow, result);
            return result;
        }
        finally
        {
            _listLock.Release();
        }
    }

    /// <summary>Parses <c>herdr-app ls</c> JSON. Public + static so it can be checked against real output.</summary>
    public static List<HerdrSpace> ParseLs(string json)
    {
        var list = new List<HerdrSpace>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("spaces", out var spaces) || spaces.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in spaces.EnumerateArray())
        {
            var tabs = new List<HerdrTab>();
            if (s.TryGetProperty("tabs", out var tabsEl) && tabsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in tabsEl.EnumerateArray())
                {
                    var terms = new List<HerdrTerminal>();
                    if (t.TryGetProperty("terminals", out var termsEl) && termsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var term in termsEl.EnumerateArray())
                        {
                            var addr = Str(term, "terminal");
                            if (string.IsNullOrEmpty(addr)) continue;
                            terms.Add(new HerdrTerminal(addr, Str(term, "pane"), Str(term, "status"), Str(term, "app"), Str(term, "name")));
                        }
                    }
                    tabs.Add(new HerdrTab(Str(t, "id") ?? "", Str(t, "name") ?? "", Bool(t, "active"), terms));
                }
            }
            var id = Str(s, "id");
            if (string.IsNullOrEmpty(id)) continue;
            list.Add(new HerdrSpace(id, Str(s, "name") ?? id, Str(s, "folder") ?? "", Str(s, "machine"), Bool(s, "active"), tabs));
        }
        return list;
    }

    // ---------------- Actions ----------------

    /// <summary>Starts the window app if needed and waits until it answers <c>ls</c>.</summary>
    public async Task<(bool Ok, string Message)> EnsureRunningAsync()
    {
        var app = AppExe();
        if (app == null) return (false, "Herdr is not installed");
        if (IsRunning())
        {
            var (code, _, _) = await RunAsync(app, new[] { "ls" }, TimeSpan.FromSeconds(3));
            if (code == 0) return (true, "Herdr is running");
        }
        else
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = app, UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = Path.GetDirectoryName(app) ?? "" });
            }
            catch (Exception ex)
            {
                return (false, $"Could not start Herdr: {ex.Message}");
            }
        }
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            if (!IsRunning()) continue;
            var (code, _, _) = await RunAsync(app, new[] { "ls" }, TimeSpan.FromSeconds(3));
            if (code == 0) return (true, "Herdr started");
        }
        return (false, "Herdr didn't respond in time");
    }

    /// <summary>Opens (or raises) the Herdr window and brings it to the foreground.</summary>
    public async Task<(bool Ok, string Message)> OpenAsync(Action hideLauncher)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(hideLauncher);
        var (ok, msg) = await EnsureRunningAsync();
        if (!ok) return (false, msg);
        await BringToFrontAsync();
        return (true, "Opened Herdr");
    }

    public Task<(bool Ok, string Message)> SelectSpaceAsync(string id, Action hideLauncher) =>
        DoAndShowAsync("space.select", new Dictionary<string, object?> { ["id"] = id }, hideLauncher, "Switched space");

    public Task<(bool Ok, string Message)> FocusAgentAsync(string terminal, Action hideLauncher) =>
        DoAndShowAsync("agent.focus", new Dictionary<string, object?> { ["terminal"] = terminal }, hideLauncher, "Showing agent");

    /// <summary>Only a recognized agent can receive a first message. Never type it into a shell.</summary>
    public async Task<(bool Ok, string Message)> NewSpaceAsync(string? name, string? folder, string agent, string? task, Action hideLauncher)
    {
        if (_db.GetSetting("herdrEnabled") == "false") return (false, "Enable Herdr in Settings first");
        if (string.IsNullOrWhiteSpace(folder)) folder = _db.GetSetting("herdrDefaultFolder");
        folder = string.IsNullOrWhiteSpace(folder)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : FileSearchService.ExpandUserPath(folder);
        if (!Directory.Exists(folder)) return (false, "Herdr folder unavailable. Press Ctrl+O to choose another folder.");

        var args = new Dictionary<string, object?> { ["folder"] = folder, ["machine"] = "", ["focus"] = true };
        if (!string.IsNullOrWhiteSpace(name)) args["name"] = name.Trim();
        if (agent != "none")
        {
            var cli = AiCliLauncher.Detect().FirstOrDefault(c => c.Id == agent);
            if (cli == null) return (false, "Unknown Herdr agent");
            if (!cli.Installed) cli = AiCliLauncher.Detect(force: true).First(c => c.Id == agent);
            if (!cli.Installed) return (false, $"{cli.Name} CLI not found. Install {cli.Command} first.");
            // Herdr appends "task" as a positional argument. Antigravity only accepts
            // an interactive prompt via -i, so supply it once in argv instead.
            var prompt = task?.Trim();
            if (agent == "agy" && !string.IsNullOrEmpty(prompt))
                args["argv"] = new[] { cli.Command, "-i", prompt };
            else
            {
                args["argv"] = new[] { cli.Command };
                if (!string.IsNullOrEmpty(prompt)) args["task"] = prompt;
            }
        }
        else if (!string.IsNullOrWhiteSpace(task)) return (false, "Choose an agent for this task");
        return await DoAndShowAsync("space.new", args, hideLauncher, agent == "none" ? "Created a Herdr space" : $"Started {agent} in a new Herdr space");
    }

    /// <summary>Types <paramref name="text"/> into a terminal and presses Enter (<c>herdr-core send</c>).</summary>
    public async Task<(bool Ok, string Message)> SendPromptAsync(string terminal, string text)
    {
        if (string.IsNullOrWhiteSpace(terminal)) return (false, "No terminal");
        if (string.IsNullOrWhiteSpace(text)) return (false, "Nothing to send");
        var core = CoreExe();
        if (core == null) return (false, "herdr-core (hc) is not installed");
        // `send` waits for a person's unfinished draft in that terminal. Don't block the bridge
        // for long: if it's still waiting, let it finish delivering in the background.
        var (code, stdout, stderr, timedOut) = await RunCoreSendAsync(core, terminal, text, TimeSpan.FromSeconds(8));
        Invalidate();
        if (timedOut) return (true, "Queued: it will be sent when the terminal's draft is done");
        if (code != 0) return (false, ErrorText(stdout, stderr) ?? $"herdr-core send exited with code {code}");
        return (true, "Prompt sent");
    }

    private async Task<(bool Ok, string Message)> DoAndShowAsync(string command, Dictionary<string, object?> args, Action hideLauncher, string okMessage)
    {
        var (running, runMsg) = await EnsureRunningAsync();
        if (!running) return (false, runMsg);
        var app = AppExe()!;
        var json = JsonSerializer.Serialize(args);
        var (code, stdout, stderr) = await RunAsync(app, new[] { "do", command, json }, TimeSpan.FromSeconds(10));
        Invalidate();
        var err = ErrorText(stdout, stderr);
        if (code != 0) return (false, err ?? $"herdr-app do {command} failed ({code})");
        System.Windows.Application.Current.Dispatcher.Invoke(hideLauncher);
        await BringToFrontAsync();
        return (true, okMessage);
    }

    private async Task BringToFrontAsync()
    {
        for (int i = 0; i < 20; i++)
        {
            var hwnd = Win32Native.FindVisibleWindowByProcessName("herdr-app");
            if (hwnd != 0)
            {
                Win32Native.ForceForeground(hwnd);
                return;
            }
            // Window closed/hidden while the app keeps running: bare `herdr-app` opens/raises it.
            if (i == 2)
            {
                try
                {
                    var app = AppExe();
                    if (app != null) Process.Start(new ProcessStartInfo { FileName = app, UseShellExecute = false, CreateNoWindow = false });
                }
                catch { }
            }
            await Task.Delay(120);
        }
    }

    // ---------------- Process helpers ----------------

    private static async Task<(int Code, string Stdout, string Stderr)> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout)
    {
        var (code, so, se, timedOut) = await RunCoreAsync(exe, args, timeout, killOnTimeout: true);
        return timedOut ? (-1, so, "Timed out") : (code, so, se);
    }

    private static Task<(int Code, string Stdout, string Stderr, bool TimedOut)> RunCoreSendAsync(string core, string terminal, string text, TimeSpan timeout) =>
        RunCoreAsync(core, new[] { "send", "--json", terminal, text }, timeout, killOnTimeout: false);

    private static async Task<(int Code, string Stdout, string Stderr, bool TimedOut)> RunCoreAsync(string exe, IEnumerable<string> args, TimeSpan timeout, bool killOnTimeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            var p = Process.Start(psi);
            if (p == null) return (-1, "", "Could not start process", false);
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                if (killOnTimeout)
                {
                    try { p.Kill(true); } catch { }
                    p.Dispose();
                }
                // else: leave it running (e.g. a queued `send`) and let it exit on its own.
                return (-1, "", "", true);
            }
            var so = await outTask;
            var se = await errTask;
            var code = p.ExitCode;
            p.Dispose();
            return (code, so, se, false);
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message, false);
        }
    }

    /// <summary>herdr-app prints <c>{"error": "..."}</c> and exits 1 on failure.</summary>
    private static string? ErrorText(string stdout, string stderr)
    {
        foreach (var raw in new[] { stdout, stderr })
        {
            var s = (raw ?? "").Trim();
            if (s.StartsWith("{"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(s);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                        return e.GetString();
                }
                catch { }
            }
        }
        return FirstLine(stderr, null);
    }

    private static string? FirstLine(string? a, string? b)
    {
        foreach (var s in new[] { a, b })
        {
            var line = (s ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (line != null) return line;
        }
        return null;
    }

    private static string? Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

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
