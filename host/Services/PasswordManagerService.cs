using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Application = System.Windows.Application;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;
using TextDataFormat = System.Windows.TextDataFormat;

namespace RaycastPersonal.Services;

/// <summary>
/// Read-only access to Bitwarden (via the official <c>bw</c> CLI) and KeePass
/// databases (via <c>keepassxc-cli</c>).
///
/// Security model:
/// - Master passwords and Bitwarden session keys are held in memory only, never
///   written to disk or the settings DB, and are wiped on lock / auto-lock.
/// - Entry lists sent to the UI contain metadata only; secrets are fetched on
///   demand for copy / reveal.
/// - Copied secrets are excluded from nstart77 and Windows clipboard history and
///   cleared from the clipboard after <see cref="ClipboardClearSeconds"/>.
/// </summary>
public sealed class PasswordManagerService
{
    public const int AutoLockMinutes = 15;
    public const int ClipboardClearSeconds = 30;

    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private readonly object _lock = new();

    // Bitwarden (in-memory only)
    private string? _bwSession;
    private List<VaultItem> _bwItems = new();

    // KeePass (in-memory only)
    private string? _kpPassword;
    private List<VaultItem> _kpItems = new();

    private DateTime _lastActivity = DateTime.UtcNow;
    private readonly System.Threading.Timer _autoLock;
    private CancellationTokenSource? _clipClearCts;

    public PasswordManagerService(DatabaseService db, ClipboardMonitorService clipboard)
    {
        _db = db;
        _clipboard = clipboard;
        _indexPath = Path.Combine(_db.DataDirectory, "vault_index.dat");
        _ = Task.Run(LoadIndex);
        _autoLock = new System.Threading.Timer(_ =>
        {
            if (IsAnyUnlocked && DateTime.UtcNow - _lastActivity > TimeSpan.FromMinutes(AutoLockMinutes))
                LockAll();
        }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    // ── Search index (names / usernames / URLs only, never secrets) ───────
    // Lets vault entries appear in root search while the vault is locked.
    // Stored encrypted with Windows DPAPI (current user) and refreshed on every unlock.
    private readonly string _indexPath;
    private List<VaultItem> _indexItems = new();

    private bool IndexEnabled => (_db.GetSetting("passwordsSearchIndex") ?? "true") != "false";

    private void LoadIndex()
    {
        try
        {
            if (!IndexEnabled || !File.Exists(_indexPath)) return;
            var plain = System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(_indexPath), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            var items = JsonSerializer.Deserialize<List<VaultItem>>(plain) ?? new();
            lock (_lock) _indexItems = items;
        }
        catch { /* unreadable index: rebuilt on next unlock */ }
    }

    private void SaveIndex()
    {
        try
        {
            if (!IndexEnabled) { ClearIndex(); return; }
            List<VaultItem> meta;
            lock (_lock)
            {
                // Keep entries of a provider that is currently locked; replace the unlocked ones.
                var keep = _indexItems.Where(i => (i.Source == "bitwarden" && _bwSession == null) || (i.Source == "keepass" && _kpPassword == null));
                meta = keep.Concat(_bwItems).Concat(_kpItems)
                    .Select(i => new VaultItem { Id = i.Id, Source = i.Source, Name = i.Name, Username = i.Username, Url = i.Url, Folder = i.Folder, HasTotp = i.HasTotp })
                    .ToList();
                _indexItems = meta;
            }
            var bytes = JsonSerializer.SerializeToUtf8Bytes(meta); // secrets are [JsonIgnore]
            var enc = System.Security.Cryptography.ProtectedData.Protect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            File.WriteAllBytes(_indexPath, enc);
        }
        catch { }
    }

    public void ClearIndex()
    {
        lock (_lock) _indexItems = new();
        try { if (File.Exists(_indexPath)) File.Delete(_indexPath); } catch { }
    }

    private bool IsAnyUnlocked { get { lock (_lock) return _bwSession != null || _kpPassword != null; } }
    private void Touch() => _lastActivity = DateTime.UtcNow;

    // ── DTOs ────────────────────────────────────────────────────────────

    public sealed class VaultItem
    {
        /// <summary>True when returned from the search index while its vault is locked.</summary>
        public bool Locked { get; set; }
        public string Id { get; set; } = "";
        public string Source { get; set; } = "";      // bitwarden | keepass
        public string Name { get; set; } = "";
        public string Username { get; set; } = "";
        public string Url { get; set; } = "";
        public string Folder { get; set; } = "";
        public bool HasTotp { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public string Password { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public string Totp { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public string Notes { get; set; } = "";
    }

    public sealed class ProviderStatus
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool CliInstalled { get; set; }
        public string CliPath { get; set; } = "";
        /// <summary>not-installed | not-configured | unauthenticated | locked | unlocked</summary>
        public string State { get; set; } = "";
        public string Detail { get; set; } = "";
        public int ItemCount { get; set; }
    }

    // ── Status ──────────────────────────────────────────────────────────

    public async Task<List<ProviderStatus>> GetStatusAsync()
    {
        var result = new List<ProviderStatus>();

        var bw = FindBw();
        var bwStatus = new ProviderStatus { Id = "bitwarden", Name = "Bitwarden", CliInstalled = bw != null, CliPath = bw ?? "" };
        if (bw != null && _bwSession == null) await TryAdoptEnvironmentSessionAsync(bw);
        if (bw == null)
        {
            bwStatus.State = "not-installed";
            bwStatus.Detail = "Install the Bitwarden CLI (bw) to search your vault";
        }
        else if (_bwSession != null)
        {
            bwStatus.State = "unlocked";
            bwStatus.ItemCount = _bwItems.Count;
        }
        else
        {
            var (code, stdout, _) = await RunAsync(bw, "status", null, null, 15000);
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                var st = doc.RootElement.GetProperty("status").GetString() ?? "locked";
                bwStatus.State = st == "unauthenticated" ? "unauthenticated" : "locked";
                if (doc.RootElement.TryGetProperty("userEmail", out var em) && em.ValueKind == JsonValueKind.String)
                    bwStatus.Detail = em.GetString() ?? "";
            }
            catch
            {
                bwStatus.State = code == 0 ? "locked" : "unauthenticated";
            }
        }
        result.Add(bwStatus);

        var kp = FindKeePassXcCli();
        var dbPath = _db.GetSetting("keepassDbPath") ?? "";
        var kpStatus = new ProviderStatus { Id = "keepass", Name = "KeePass", CliInstalled = kp != null, CliPath = kp ?? "", Detail = dbPath };
        if (kp == null) { kpStatus.State = "not-installed"; kpStatus.Detail = "Install KeePassXC (includes keepassxc-cli) to open .kdbx databases"; }
        else if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath)) kpStatus.State = "not-configured";
        else if (_kpPassword != null) { kpStatus.State = "unlocked"; kpStatus.ItemCount = _kpItems.Count; }
        else kpStatus.State = "locked";
        result.Add(kpStatus);

        return result;
    }

    // ── Unlock / lock ───────────────────────────────────────────────────

    public async Task<(bool Ok, string Message)> UnlockAsync(string provider, string masterPassword)
    {
        if (string.IsNullOrEmpty(masterPassword)) return (false, "Enter your master password");
        Touch();
        return provider switch
        {
            "bitwarden" => await UnlockBitwardenAsync(masterPassword),
            "keepass" => await UnlockKeePassAsync(masterPassword),
            _ => (false, "Unknown password manager")
        };
    }

    private async Task<(bool, string)> UnlockBitwardenAsync(string masterPassword)
    {
        var bw = FindBw();
        if (bw == null) return (false, "Bitwarden CLI not installed");

        // Pass the password via an environment variable, never the command line.
        var env = new Dictionary<string, string> { ["NSTART77_BW_PW"] = masterPassword };
        var (code, stdout, stderr) = await RunAsync(bw, "unlock --raw --passwordenv NSTART77_BW_PW", env, null, 90000);
        var session = ExtractSessionKey(stdout);
        if (code != 0 || session == null)
            return (false, FriendlyBwError(stderr, stdout));
        return await AdoptSessionAsync(bw, session, "Bitwarden unlocked");
    }

    /// <summary>Uses an existing BW_SESSION key (pasted, or from the environment) if it is valid.</summary>
    public async Task<(bool Ok, string Message)> UseSessionKeyAsync(string sessionKey)
    {
        var bw = FindBw();
        if (bw == null) return (false, "Bitwarden CLI not installed");
        var key = (sessionKey ?? "").Trim().Trim('"');
        if (key.StartsWith("BW_SESSION=", StringComparison.OrdinalIgnoreCase)) key = key["BW_SESSION=".Length..].Trim('"');
        if (key.Length < 20 || key.Contains(' ')) return (false, "That doesn't look like a Bitwarden session key");
        var env = new Dictionary<string, string> { ["BW_SESSION"] = key };
        var (code, _, stderr) = await RunAsync(bw, "unlock --check", env, null, 20000);
        if (code != 0) return (false, "Session key is expired or invalid. Unlock with your master password instead.");
        Touch();
        return await AdoptSessionAsync(bw, key, "Bitwarden unlocked with session key");
    }

    /// <summary>
    /// Logs in without a terminal: email + master password (+ optional 2FA code), or a
    /// personal API key (bypasses new-device email verification). Optionally points the
    /// CLI at bitwarden.eu or a self-hosted server first. A successful login also unlocks.
    /// </summary>
    public async Task<(bool Ok, string Message, string Next)> LoginAsync(
        string server, string email, string masterPassword, string? twoFactorCode, int twoFactorMethod,
        string? clientId, string? clientSecret)
    {
        var bw = FindBw();
        if (bw == null) return (false, "Bitwarden CLI not installed", "install");
        if (string.IsNullOrEmpty(masterPassword)) return (false, "Enter your master password", "");
        Touch();

        // Server: "" / "us" = bitwarden.com, "eu" = bitwarden.eu, otherwise a self-hosted URL.
        var serverUrl = server?.Trim() switch
        {
            null or "" or "us" => "https://vault.bitwarden.com",
            "eu" => "https://vault.bitwarden.eu",
            var s => s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : $"https://{s}",
        };
        // The URL goes on a command line (through cmd.exe when bw is the npm shim): only accept a plain http(s) URL.
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var su) || (su.Scheme != Uri.UriSchemeHttps && su.Scheme != Uri.UriSchemeHttp)
            || serverUrl.IndexOfAny(new[] { ' ', '"', '&', '|', '<', '>', '^', '%' }) >= 0)
            return (false, "Invalid server URL", "");
        var (stCode, stOut, _) = await RunAsync(bw, "status", null, null, 15000);
        var alreadyLoggedIn = stCode == 0 && !stOut.Contains("\"unauthenticated\"", StringComparison.OrdinalIgnoreCase);
        if (alreadyLoggedIn)
        {
            var (ok, msg) = await UnlockBitwardenAsync(masterPassword);
            return (ok, msg, ok ? "" : "unlock");
        }
        await RunAsync(bw, $"config server {serverUrl}", null, null, 15000);

        var env = new Dictionary<string, string> { ["NSTART77_BW_PW"] = masterPassword };
        string args;
        if (!string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret))
        {
            env["BW_CLIENTID"] = clientId.Trim();
            env["BW_CLIENTSECRET"] = clientSecret.Trim();
            var (lc, lo, le) = await RunAsync(bw, "login --apikey", env, null, 90000);
            if (lc != 0 && !(lo + le).Contains("already logged in", StringComparison.OrdinalIgnoreCase))
                return (false, FriendlyBwError(le, lo), "");
            var (ok, msg) = await UnlockBitwardenAsync(masterPassword);
            return (ok, ok ? $"Logged in with API key · {msg}" : msg, ok ? "" : "unlock");
        }

        if (string.IsNullOrWhiteSpace(email)) return (false, "Enter your Bitwarden email", "");
        if (email.Contains('"') || email.Contains(' ')) return (false, "Invalid email", "");
        args = $"login \"{email.Trim()}\" --passwordenv NSTART77_BW_PW --raw";
        if (!string.IsNullOrWhiteSpace(twoFactorCode))
        {
            var codeDigits = new string(twoFactorCode.Where(char.IsLetterOrDigit).ToArray());
            args += $" --method {twoFactorMethod} --code {codeDigits}";
        }
        var (code, stdout, stderr) = await RunAsync(bw, args, env, null, 90000);
        var session = ExtractSessionKey(stdout);
        if (code == 0 && session != null)
        {
            var (ok, msg) = await AdoptSessionAsync(bw, session, "Logged in to Bitwarden");
            return (ok, msg, "");
        }
        var all = stderr + "\n" + stdout;
        if (all.Contains("new device", StringComparison.OrdinalIgnoreCase) || all.Contains("device verification", StringComparison.OrdinalIgnoreCase))
            return (false, "Bitwarden wants to verify this new device by email. Use API key login instead (Bitwarden web vault → Account settings → Security → Keys → View API key).", "apikey");
        if (all.Contains("two-step", StringComparison.OrdinalIgnoreCase) || all.Contains("two step", StringComparison.OrdinalIgnoreCase) || all.Contains("2fa", StringComparison.OrdinalIgnoreCase) || all.Contains("code is required", StringComparison.OrdinalIgnoreCase))
            return (false, "Enter your two-step login code (authenticator app or email) and try again.", "2fa");
        return (false, FriendlyBwError(stderr, stdout), "");
    }

    private async Task<(bool, string)> AdoptSessionAsync(string bw, string session, string label)
    {
        var env = new Dictionary<string, string> { ["BW_SESSION"] = session };
        // Pull the latest vault before listing, so new items show up without a manual sync.
        await RunAsync(bw, "sync", env, null, 60000);
        var items = await LoadBitwardenItemsAsync(bw, session);
        if (items == null) return (false, "Unlocked, but could not read the vault");
        lock (_lock) { _bwSession = session; _bwItems = items; }
        SaveIndex();
        Touch();
        return (true, $"{label} · {items.Count} items");
    }

    /// <summary>Adopts a valid BW_SESSION from the user/machine environment (set by the user in a terminal).</summary>
    private async Task TryAdoptEnvironmentSessionAsync(string bw)
    {
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User })
        {
            var key = Environment.GetEnvironmentVariable("BW_SESSION", target);
            if (string.IsNullOrWhiteSpace(key)) continue;
            var env = new Dictionary<string, string> { ["BW_SESSION"] = key.Trim() };
            var (code, _, _) = await RunAsync(bw, "unlock --check", env, null, 20000);
            if (code == 0) { await AdoptSessionAsync(bw, key.Trim(), "Bitwarden unlocked"); return; }
        }
    }

    private static string? ExtractSessionKey(string stdout)
    {
        // --raw prints just the key; be tolerant of log lines around it.
        var line = (stdout ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.Length >= 20 && !l.Contains(' ') && !l.StartsWith("ERROR", StringComparison.Ordinal) && !l.StartsWith("WARN", StringComparison.Ordinal));
        return string.IsNullOrEmpty(line) ? null : line;
    }

    private static string FriendlyBwError(string stderr, string stdout)
    {
        var all = (stderr ?? "") + "\n" + (stdout ?? "");
        if (all.Contains("decryption operation failed", StringComparison.OrdinalIgnoreCase) || all.Contains("Invalid master password", StringComparison.OrdinalIgnoreCase))
            return "Wrong master password";
        if (all.Contains("not logged in", StringComparison.OrdinalIgnoreCase) || all.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase))
            return "Not logged in to Bitwarden yet — sign in below";
        if (all.Contains("Username or password is incorrect", StringComparison.OrdinalIgnoreCase))
            return "Email or master password is incorrect";
        if (all.Contains("client_id", StringComparison.OrdinalIgnoreCase) || all.Contains("invalid_client", StringComparison.OrdinalIgnoreCase))
            return "API key (client_id / client_secret) is incorrect";
        if (all.Contains("Timed out", StringComparison.OrdinalIgnoreCase)) return "Bitwarden CLI timed out. Check your connection and try again.";
        if (all.Contains("ENOTFOUND", StringComparison.OrdinalIgnoreCase) || all.Contains("fetch failed", StringComparison.OrdinalIgnoreCase))
            return "Can't reach the Bitwarden server. Check your connection or server setting.";
        var last = all.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => !l.StartsWith("ERROR bitwarden_", StringComparison.Ordinal)) ?? "";
        return string.IsNullOrWhiteSpace(last) ? "Bitwarden CLI error" : last;
    }

    private static async Task<List<VaultItem>?> LoadBitwardenItemsAsync(string bw, string session)
    {
        var env = new Dictionary<string, string> { ["BW_SESSION"] = session };
        var (code, stdout, _) = await RunAsync(bw, "list items", env, null, 120000);
        if (code != 0) return null;
        var items = new List<VaultItem>();
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            foreach (var it in doc.RootElement.EnumerateArray())
            {
                var item = new VaultItem
                {
                    Id = Str(it, "id"),
                    Source = "bitwarden",
                    Name = Str(it, "name"),
                    Notes = Str(it, "notes"),
                };
                if (it.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.Object)
                {
                    item.Username = Str(login, "username");
                    item.Password = Str(login, "password");
                    item.Totp = Str(login, "totp");
                    item.HasTotp = item.Totp.Length > 0;
                    if (login.TryGetProperty("uris", out var uris) && uris.ValueKind == JsonValueKind.Array)
                        foreach (var u in uris.EnumerateArray()) { item.Url = Str(u, "uri"); break; }
                }
                else if (it.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Number && t.GetInt32() == 1)
                {
                    // login without fields: keep it listed
                }
                items.Add(item);
            }
        }
        catch { return null; }
        return items;
    }

    private async Task<(bool, string)> UnlockKeePassAsync(string masterPassword)
    {
        var cli = FindKeePassXcCli();
        if (cli == null) return (false, "KeePassXC not installed");
        var dbPath = _db.GetSetting("keepassDbPath") ?? "";
        if (!File.Exists(dbPath)) return (false, "Choose your .kdbx database first");

        var args = new StringBuilder("export -f csv ");
        var keyFile = _db.GetSetting("keepassKeyFile") ?? "";
        if (!string.IsNullOrWhiteSpace(keyFile) && File.Exists(keyFile)) args.Append($"-k \"{keyFile}\" ");
        args.Append($"\"{dbPath}\"");

        // keepassxc-cli reads the database password from stdin.
        var (code, stdout, stderr) = await RunAsync(cli, args.ToString(), null, masterPassword + "\n", 60000);
        if (code != 0)
        {
            var msg = FirstLine(stderr.Replace("Enter password to unlock", "").Trim(' ', ':', '\r', '\n'));
            return (false, string.IsNullOrEmpty(msg) ? "Invalid password or key file" : msg);
        }

        var items = ParseKeePassCsv(stdout);
        lock (_lock) { _kpPassword = masterPassword; _kpItems = items; }
        SaveIndex();
        return (true, $"KeePass unlocked · {items.Count} entries");
    }

    private static List<VaultItem> ParseKeePassCsv(string csv)
    {
        var rows = ParseCsv(csv);
        var items = new List<VaultItem>();
        if (rows.Count == 0) return items;
        var header = rows[0].Select(h => h.Trim()).ToList();
        int Col(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        int cGroup = Col("Group"), cTitle = Col("Title"), cUser = Col("Username"), cPass = Col("Password"),
            cUrl = Col("URL"), cNotes = Col("Notes"), cTotp = Col("TOTP");
        string Get(List<string> r, int i) => i >= 0 && i < r.Count ? r[i] : "";
        for (var i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            var group = Get(r, cGroup);
            if (group.Contains("Recycle Bin", StringComparison.OrdinalIgnoreCase)) continue;
            var totp = Get(r, cTotp);
            items.Add(new VaultItem
            {
                Id = "kp:" + StableId(group, Get(r, cTitle), Get(r, cUser), i),
                Source = "keepass",
                Folder = group,
                Name = Get(r, cTitle),
                Username = Get(r, cUser),
                Password = Get(r, cPass),
                Url = Get(r, cUrl),
                Notes = Get(r, cNotes),
                Totp = totp,
                HasTotp = totp.Length > 0,
            });
        }
        return items;
    }

    public void LockAll()
    {
        lock (_lock)
        {
            _bwSession = null;
            _bwItems = new();
            _kpPassword = null;
            _kpItems = new();
        }
        var bw = FindBw();
        if (bw != null) _ = RunAsync(bw, "lock", null, null, 10000);
    }

    public void Lock(string provider)
    {
        lock (_lock)
        {
            if (provider == "bitwarden") { _bwSession = null; _bwItems = new(); }
            else if (provider == "keepass") { _kpPassword = null; _kpItems = new(); }
        }
        if (provider == "bitwarden" && FindBw() is { } bw) _ = RunAsync(bw, "lock", null, null, 10000);
    }

    public async Task<(bool Ok, string Message)> SyncBitwardenAsync()
    {
        var bw = FindBw();
        string? session; lock (_lock) session = _bwSession;
        if (bw == null || session == null) return (false, "Unlock Bitwarden first");
        Touch();
        var env = new Dictionary<string, string> { ["BW_SESSION"] = session };
        await RunAsync(bw, "sync", env, null, 120000);
        var items = await LoadBitwardenItemsAsync(bw, session);
        if (items == null) return (false, "Sync failed");
        lock (_lock) _bwItems = items;
        SaveIndex();
        return (true, $"Synced · {items.Count} items");
    }

    // ── Search / secrets ────────────────────────────────────────────────

    /// <summary>Cheap in-memory search for root results: never starts a CLI process.</summary>
    public (bool Unlocked, List<VaultItem> Items) RootSearch(string query, int limit = 6)
    {
        List<VaultItem> live, indexed;
        bool unlocked;
        lock (_lock)
        {
            unlocked = _bwSession != null || _kpPassword != null;
            live = _bwItems.Concat(_kpItems).ToList();
            indexed = _indexItems
                .Where(i => (i.Source == "bitwarden" && _bwSession == null) || (i.Source == "keepass" && _kpPassword == null))
                .Select(i => new VaultItem { Id = i.Id, Source = i.Source, Name = i.Name, Username = i.Username, Url = i.Url, Folder = i.Folder, HasTotp = i.HasTotp, Locked = true })
                .ToList();
        }
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return (unlocked, new());
        // Root typing doesn't count as vault activity (doesn't postpone auto-lock).
        return (unlocked, Rank(live.Concat(indexed), query, limit));
    }

    private static List<VaultItem> Rank(IEnumerable<VaultItem> all, string query, int limit)
    {
        var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all
            .Select(i => (i, score: Score(i, terms)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(x => x.i)
            .ToList();
    }

    private static string StableId(string group, string title, string user, int row)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{group}\u001f{title}\u001f{user}"));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    /// <summary>Unlocks the item's vault with the master password, then copies the field: one step from root search.</summary>
    public async Task<(bool Ok, string Message)> UnlockAndCopyAsync(string id, string field, string masterPassword)
    {
        VaultItem? meta;
        lock (_lock) meta = _indexItems.FirstOrDefault(i => i.Id == id);
        var provider = meta?.Source ?? (id.StartsWith("kp:", StringComparison.Ordinal) ? "keepass" : "bitwarden");
        if (Find(id) == null)
        {
            var (ok, msg) = await UnlockAsync(provider, masterPassword);
            if (!ok) return (false, msg);
        }
        if (Find(id) == null) return (false, "Unlocked, but that entry no longer exists");
        return await CopyFieldAsync(id, field);
    }

    public List<VaultItem> Search(string query, int limit = 80)
    {
        Touch();
        List<VaultItem> all;
        lock (_lock) all = _bwItems.Concat(_kpItems).ToList();
        var q = (query ?? "").Trim();
        if (q.Length == 0) return all.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Take(limit).ToList();
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all
            .Select(i => (i, score: Score(i, terms)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(x => x.i)
            .ToList();
    }

    private static int Score(VaultItem i, string[] terms)
    {
        var total = 0;
        foreach (var t in terms)
        {
            var s = 0;
            if (i.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase)) s = 100;
            else if (i.Name.Contains(t, StringComparison.OrdinalIgnoreCase)) s = 60;
            else if (i.Url.Contains(t, StringComparison.OrdinalIgnoreCase)) s = 40;
            else if (i.Username.Contains(t, StringComparison.OrdinalIgnoreCase)) s = 30;
            else if (i.Folder.Contains(t, StringComparison.OrdinalIgnoreCase)) s = 15;
            if (s == 0) return 0;
            total += s;
        }
        return total;
    }

    private VaultItem? Find(string id)
    {
        lock (_lock) return _bwItems.FirstOrDefault(i => i.Id == id) ?? _kpItems.FirstOrDefault(i => i.Id == id);
    }

    /// <summary>Returns a secret field (password, username, url, notes, totp) for reveal.</summary>
    public async Task<string?> GetFieldAsync(string id, string field)
    {
        Touch();
        var item = Find(id);
        if (item == null) return null;
        return field switch
        {
            "password" => item.Password,
            "username" => item.Username,
            "url" => item.Url,
            "notes" => item.Notes,
            "totp" => await GetTotpCodeAsync(item),
            _ => null
        };
    }

    private async Task<string?> GetTotpCodeAsync(VaultItem item)
    {
        if (!item.HasTotp) return null;
        if (item.Source == "bitwarden")
        {
            var bw = FindBw();
            string? session; lock (_lock) session = _bwSession;
            if (bw == null || session == null) return null;
            var env = new Dictionary<string, string> { ["BW_SESSION"] = session };
            var (code, stdout, _) = await RunAsync(bw, $"get totp {item.Id}", env, null, 20000);
            return code == 0 ? stdout.Trim() : null;
        }
        return Totp.FromOtpAuthOrSecret(item.Totp);
    }

    /// <summary>Copies a field to the clipboard, hidden from clipboard history, auto-cleared later.</summary>
    public async Task<(bool Ok, string Message)> CopyFieldAsync(string id, string field)
    {
        var value = await GetFieldAsync(id, field);
        if (string.IsNullOrEmpty(value)) return (false, $"No {field} saved for this item");
        // Notes often hold recovery codes / secrets too.
        var sensitive = field is "password" or "totp" or "notes";
        Application.Current.Dispatcher.Invoke(() => CopySecret(value, sensitive));
        var label = field switch { "totp" => "One-time code", "password" => "Password", "username" => "Username", "url" => "URL", "notes" => "Notes", _ => "Value" };
        return (true, sensitive ? $"{label} copied · clears in {ClipboardClearSeconds}s" : $"{label} copied");
    }

    private void CopySecret(string value, bool sensitive)
    {
        _clipboard.SuppressNextUpdate();
        var data = new DataObject();
        data.SetText(value, TextDataFormat.UnicodeText);
        if (sensitive)
        {
            // Keep secrets out of Windows clipboard history / cloud sync.
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0 }));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        }
        try { Clipboard.SetDataObject(data, true); }
        catch
        {
            // Nothing was copied, so don't swallow the user's next real copy.
            _clipboard.ClearSuppression();
            return;
        }

        if (!sensitive) return;
        _clipClearCts?.Cancel();
        var cts = _clipClearCts = new CancellationTokenSource();
        _ = Task.Delay(TimeSpan.FromSeconds(ClipboardClearSeconds), cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            Application.Current.Dispatcher.Invoke(() =>
            {
                try
                {
                    if (Clipboard.ContainsText() && Clipboard.GetText() == value)
                    {
                        _clipboard.SuppressNextUpdate();
                        Clipboard.Clear();
                    }
                }
                catch { }
            });
        }, TaskScheduler.Default);
    }

    // ── Setup helpers ───────────────────────────────────────────────────

    public bool OpenBitwardenLogin()
    {
        var bw = FindBw();
        if (bw == null) return false;
        return OpenTerminal($"\"{bw}\" login");
    }

    private static bool OpenTerminal(string command)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"cmd /k {command}",
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = $"/k {command}", UseShellExecute = true });
                return true;
            }
            catch { return false; }
        }
    }

    public static string? FindBw()
    {
        var onPath = FindOnPath("bw.exe") ?? FindOnPath("bw.cmd");
        if (onPath != null) return onPath;
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "bw.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "bw.cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", "bw.exe"),
            @"C:\ProgramData\chocolatey\bin\bw.exe",
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string? FindKeePassXcCli()
    {
        var onPath = FindOnPath("keepassxc-cli.exe");
        if (onPath != null) return onPath;
        var candidates = new[]
        {
            @"C:\Program Files\KeePassXC\keepassxc-cli.exe",
            @"C:\Program Files (x86)\KeePassXC\keepassxc-cli.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "KeePassXC", "keepassxc-cli.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindOnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        // Also read the persisted user/machine PATH so tools installed after nstart77 started are found.
        path += ";" + Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)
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

    // ── Process / parsing helpers ───────────────────────────────────────

    private static async Task<(int Code, string StdOut, string StdErr)> RunAsync(
        string exe, string args, Dictionary<string, string>? env, string? stdin, int timeoutMs)
    {
        try
        {
            var isCmd = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo
            {
                FileName = isCmd ? "cmd.exe" : exe,
                Arguments = isCmd ? $"/c \"\"{exe}\" {args}\"" : args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.Environment["BW_NOINTERACTION"] = "true";
            if (env != null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;

            using var p = Process.Start(psi)!;
            if (stdin != null) await p.StandardInput.WriteAsync(stdin);
            p.StandardInput.Close();
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, "", "Timed out"); }
            return (p.ExitCode, await outTask, await errTask);
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string FirstLine(string s) =>
        (s ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";

    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n')
            {
                row.Add(field.ToString()); field.Clear();
                rows.Add(row); row = new List<string>();
            }
            else if (c != '\r') field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }

    /// <summary>RFC 6238 TOTP for KeePass entries (Bitwarden codes come from the bw CLI).</summary>
    private static class Totp
    {
        public static string? FromOtpAuthOrSecret(string raw)
        {
            try
            {
                var secret = raw.Trim();
                int digits = 6, period = 30;
                if (secret.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
                {
                    var q = new Uri(secret).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                        .Select(kv => kv.Split('=', 2))
                        .ToDictionary(kv => Uri.UnescapeDataString(kv[0]).ToLowerInvariant(), kv => kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "");
                    secret = q.GetValueOrDefault("secret", "");
                    if (int.TryParse(q.GetValueOrDefault("digits"), out var d)) digits = d;
                    if (int.TryParse(q.GetValueOrDefault("period"), out var pr)) period = pr;
                }
                var key = Base32Decode(secret);
                if (key.Length == 0) return null;
                var counter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / period;
                var msg = BitConverter.GetBytes(counter);
                if (BitConverter.IsLittleEndian) Array.Reverse(msg);
                using var hmac = new System.Security.Cryptography.HMACSHA1(key);
                var hash = hmac.ComputeHash(msg);
                var offset = hash[^1] & 0x0F;
                var bin = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
                var code = bin % (int)Math.Pow(10, digits);
                return code.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
            }
            catch { return null; }
        }

        private static byte[] Base32Decode(string s)
        {
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            s = s.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
            var bytes = new List<byte>();
            int buffer = 0, bits = 0;
            foreach (var c in s)
            {
                var v = alphabet.IndexOf(c);
                if (v < 0) continue;
                buffer = (buffer << 5) | v;
                bits += 5;
                if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
            }
            return bytes.ToArray();
        }
    }
}
