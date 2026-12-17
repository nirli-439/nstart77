using Microsoft.Win32;
using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class SystemCommandService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    public (bool Ok, string Message) Execute(string actionId, string? argument = null)
    {
        try
        {
            switch (actionId)
            {
                case "nfence-open":
                case "nfence-toggle":
                case "nfence-new":
                    var fenceExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nFence", "nFence.exe");
                    if (!File.Exists(fenceExe))
                    {
                        Process.Start(new ProcessStartInfo("https://github.com/nirli-439/nfence/releases/latest") { UseShellExecute = true });
                        return (true, "Download and run nFence.exe to install the desktop organizer, then run this command again.");
                    }
                    var fenceArgument = actionId == "nfence-toggle" ? "--toggle" : actionId == "nfence-new" ? "--new-fence" : "--show";
                    Process.Start(new ProcessStartInfo(fenceExe, fenceArgument) { UseShellExecute = true });
                    return (true, actionId == "nfence-new" ? "Creating a desktop fence" : actionId == "nfence-toggle" ? "Toggling desktop fences" : "Opened nFence");

                case "nfence-storage":
                    var fenceStorage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "nFence Storage");
                    if (!Directory.Exists(fenceStorage)) return (false, "Open nFence first to create its storage folder.");
                    Process.Start(new ProcessStartInfo(fenceStorage) { UseShellExecute = true });
                    return (true, "Opened nFence storage");

                case "lock-screen":
                    Win32Native.LockWorkStation();
                    return (true, "Screen locked");

                case "sleep":
                    Win32Native.SetSuspendState(false, false, false);
                    return (true, "Sleeping");

                case "restart":
                    Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    return (true, "Restarting PC");

                case "shutdown":
                    Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    return (true, "Shutting down PC");

                case "sign-out":
                    Win32Native.ExitWindowsEx(0, 0);
                    return (true, "Signing out");

                case "empty-trash":
                    Win32Native.SHEmptyRecycleBin(0, null,
                        Win32Native.SHERB_NOCONFIRMATION | Win32Native.SHERB_NOPROGRESSUI | Win32Native.SHERB_NOSOUND);
                    return (true, "Recycle Bin emptied");

                case "toggle-system-theme":
                    var nowDark = ToggleWindowsTheme();
                    return (true, nowDark ? "Windows Dark Mode enabled" : "Windows Light Mode enabled");

                case "volume-up":
                    for (int i = 0; i < 3; i++) Win32Native.SendKeyStroke(Win32Native.VK_VOLUME_UP);
                    return (true, "Volume increased");

                case "volume-down":
                    for (int i = 0; i < 3; i++) Win32Native.SendKeyStroke(Win32Native.VK_VOLUME_DOWN);
                    return (true, "Volume decreased");

                case "volume-mute":
                    Win32Native.SendKeyStroke(Win32Native.VK_VOLUME_MUTE);
                    return (true, "Toggled Mute");

                case "show-desktop":
                    Type? shellType = Type.GetTypeFromProgID("Shell.Application");
                    if (shellType != null)
                    {
                        dynamic? shell = Activator.CreateInstance(shellType);
                        shell?.MinimizeAll();
                    }
                    return (true, "Minimized windows");

                case "screenshot":
                    Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
                    return (true, "Snipping Tool opened");

                case "task-manager":
                    Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
                    return (true, "Task Manager opened");

                case "windows-settings":
                    Process.Start(new ProcessStartInfo("ms-settings:") { UseShellExecute = true });
                    return (true, "Windows Settings opened");

                case "restart-explorer":
                    foreach (var p in Process.GetProcessesByName("explorer"))
                        try { p.Kill(); } catch { }
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                    return (true, "Explorer restarted");

                case "run-command":
                    if (string.IsNullOrWhiteSpace(argument))
                        return (false, "Enter a command to run");
                    Process.Start(new ProcessStartInfo(argument.Trim()) { UseShellExecute = true });
                    return (true, $"Ran: {argument.Trim()}");

                case "open-url":
                    if (string.IsNullOrWhiteSpace(argument))
                        return (false, "No URL provided");
                    Process.Start(new ProcessStartInfo(argument.Trim()) { UseShellExecute = true });
                    return (true, "Opened in browser");

                case "my-ip":
                    return GetIpAddresses();

                default:
                    return (false, $"Unknown system action: {actionId}");
            }
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static bool ToggleWindowsTheme()
    {
        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        if (key == null) return true;
        int current = key.GetValue("AppsUseLightTheme") is int v ? v : 0;
        int next = current == 0 ? 1 : 0;
        key.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
        key.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
        Win32Native.SendMessageTimeout(new nint(0xffff), Win32Native.WM_SETTINGCHANGE, 0, "ImmersiveColorSet", 2, 100, out _);
        return next == 0;
    }

    public List<ProcessInfoDto> GetProcesses()
    {
        var list = new List<ProcessInfoDto>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id <= 4) continue;
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { }
                list.Add(new ProcessInfoDto
                {
                    Pid = p.Id,
                    Name = p.ProcessName,
                    WindowTitle = string.IsNullOrWhiteSpace(p.MainWindowTitle) ? null : p.MainWindowTitle,
                    MemoryMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1),
                    Path = path
                });
            }
            catch { }
            finally
            {
                p.Dispose();
            }
        }
        return list.OrderByDescending(x => x.MemoryMb).Take(250).ToList();
    }

    public bool KillProcess(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<object?> DefineWordAsync(string word)
    {
        var w = (word ?? "").Trim();
        if (string.IsNullOrWhiteSpace(w)) return null;
        try
        {
            var resp = await Http.GetAsync($"https://api.dictionaryapi.dev/api/v2/entries/en/{Uri.EscapeDataString(w)}");
            if (!resp.IsSuccessStatusCode) return new { word = w, found = false, meanings = Array.Empty<object>() };
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return new { word = w, found = false, meanings = Array.Empty<object>() };

            var first = doc.RootElement[0];
            var wordOut = first.TryGetProperty("word", out var wEl) ? wEl.GetString() : w;
            var phonetic = first.TryGetProperty("phonetic", out var phEl) ? phEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(phonetic) && first.TryGetProperty("phonetics", out var phs) && phs.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in phs.EnumerateArray())
                {
                    if (p.TryGetProperty("text", out var t) && !string.IsNullOrWhiteSpace(t.GetString()))
                    {
                        phonetic = t.GetString();
                        break;
                    }
                }
            }

            var meanings = new List<object>();
            if (first.TryGetProperty("meanings", out var mArr) && mArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in mArr.EnumerateArray())
                {
                    var pos = m.TryGetProperty("partOfSpeech", out var posEl) ? posEl.GetString() : "";
                    var defs = new List<object>();
                    if (m.TryGetProperty("definitions", out var dArr) && dArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var d in dArr.EnumerateArray().Take(4))
                        {
                            defs.Add(new
                            {
                                definition = d.TryGetProperty("definition", out var defEl) ? defEl.GetString() : "",
                                example = d.TryGetProperty("example", out var exEl) ? exEl.GetString() : null
                            });
                        }
                    }
                    var syns = new List<string>();
                    if (m.TryGetProperty("synonyms", out var sArr) && sArr.ValueKind == JsonValueKind.Array)
                        syns.AddRange(sArr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").Take(6));

                    meanings.Add(new { partOfSpeech = pos, definitions = defs, synonyms = syns });
                }
            }

            return new { word = wordOut, phonetic, found = true, meanings };
        }
        catch (Exception ex)
        {
            return new { word = w, found = false, error = ex.Message, meanings = Array.Empty<object>() };
        }
    }

    private static (bool Ok, string Message) GetIpAddresses()
    {
        var localIps = new List<string>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up ||
                    ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                    continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        localIps.Add(ua.Address.ToString());
                }
            }
        }
        catch { }

        string? publicIp = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            publicIp = Http.GetStringAsync("https://api.ipify.org", cts.Token).GetAwaiter().GetResult().Trim();
        }
        catch { }

        var localStr = localIps.FirstOrDefault() ?? "Unavailable";
        var copyTarget = !string.IsNullOrWhiteSpace(publicIp) ? publicIp : localStr;
        var summary = !string.IsNullOrWhiteSpace(publicIp)
            ? $"Public: {publicIp} | Local: {localStr}"
            : $"Local IP: {localStr}";

        try
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Clipboard.SetText(copyTarget));
        }
        catch { }

        return (true, $"{summary} (Copied)");
    }

    public async Task<List<string>> GoogleSuggestAsync(string query)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrWhiteSpace(q)) return new List<string>();
        try
        {
            var url = $"https://suggestqueries.google.com/complete/search?client=firefox&q={Uri.EscapeDataString(q)}";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2)
            {
                var arr = doc.RootElement[1];
                if (arr.ValueKind == JsonValueKind.Array)
                    return arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)).Take(10).ToList();
            }
        }
        catch { }
        return new List<string> { q };
    }

    public async Task<object> TranslateAsync(string text, string sourceLang, string targetLang)
    {
        var q = (text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(q))
            return new { translatedText = "", detectedSource = sourceLang, targetLang };

        var src = string.IsNullOrWhiteSpace(sourceLang) || sourceLang == "auto" ? DetectScriptLang(q) : sourceLang;
        var tgt = string.IsNullOrWhiteSpace(targetLang) ? "es" : targetLang;
        if (src.Equals(tgt, StringComparison.OrdinalIgnoreCase))
            src = tgt == "en" ? "es" : "en";

        try
        {
            var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(q)}&langpair={Uri.EscapeDataString(src)}|{Uri.EscapeDataString(tgt)}";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            var translated = doc.RootElement.GetProperty("responseData").GetProperty("translatedText").GetString() ?? "";
            return new { translatedText = translated, detectedSource = src, targetLang = tgt };
        }
        catch (Exception ex)
        {
            return new { translatedText = "", detectedSource = src, targetLang = tgt, error = ex.Message };
        }
    }

    private static string DetectScriptLang(string text)
    {
        foreach (char c in text)
        {
            if (c >= '\u0590' && c <= '\u05FF') return "he";
            if (c >= '\u0600' && c <= '\u06FF') return "ar";
            if (c >= '\u0400' && c <= '\u04FF') return "ru";
            if ((c >= '\u3040' && c <= '\u30FF')) return "ja";
            if (c >= '\u4E00' && c <= '\u9FFF') return "zh";
            if (c >= '\uAC00' && c <= '\uD7AF') return "ko";
            if (c >= '\u0370' && c <= '\u03FF') return "el";
        }
        return "en";
    }
}
