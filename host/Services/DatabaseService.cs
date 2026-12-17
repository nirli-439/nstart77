using Microsoft.Data.Sqlite;
using RaycastPersonal.Models;
using System.IO;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class DatabaseService
{
    public string DataDirectory { get; }
    public string DbPath { get; }
    public string IconsDirectory { get; }
    public string ClipboardDirectory { get; }
    public string ScriptsDirectory { get; }

    private readonly object _lock = new();

    public DatabaseService()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // NSTART77_DATA_DIR runs an isolated instance (tests, measurements) that never touches the real data.
        var isolated = Environment.GetEnvironmentVariable("NSTART77_DATA_DIR");
        DataDirectory = string.IsNullOrWhiteSpace(isolated) ? Path.Combine(localApp, "nstart77") : isolated;
        IconsDirectory = Path.Combine(DataDirectory, "icons");
        ClipboardDirectory = Path.Combine(DataDirectory, "clipboard");
        ScriptsDirectory = Path.Combine(DataDirectory, "scripts");
        DbPath = Path.Combine(DataDirectory, "data.db");

        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(IconsDirectory);
        Directory.CreateDirectory(ClipboardDirectory);
        Directory.CreateDirectory(ScriptsDirectory);

        if (string.IsNullOrWhiteSpace(isolated)) MigrateLegacyDataIfNeeded(localApp, DataDirectory);
        InitializeSchema();
        SeedDefaultsIfFirstRun();
        MigrateFileScopesToHomeIfNeeded();
        MigrateKeyRemapsIfNeeded();
        RemoveLegacyCapsLockRemaps();
    }

    public static string DefaultKeyRemapsJson() => "[]";

    private void RemoveLegacyCapsLockRemaps()
    {
        if (GetSetting("capsLockWindowsDefault") == "1") return;
        var raw = GetSetting("keyRemaps");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            List<KeyRemapDto> rules;
            try
            {
                rules = JsonSerializer.Deserialize<List<KeyRemapDto>>(raw,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            }
            catch (JsonException) { rules = new(); }
            static bool ContainsCapsLock(string? shortcut) => (shortcut ?? "")
                .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(key => key.Equals("CapsLock", StringComparison.OrdinalIgnoreCase) || key.Equals("Caps", StringComparison.OrdinalIgnoreCase));
            var remaining = rules.Where(rule => rule.Id != "default-capslock-lang" &&
                !ContainsCapsLock(rule.Trigger) && !ContainsCapsLock(rule.Target)).ToList();
            SetSetting("keyRemaps", JsonSerializer.Serialize(remaining));
        }
        SetSetting("capsLockFeedback", "false");
        SetSetting("capsLockPrompted", "true");
        SetSetting("capsLockWindowsDefault", "1");
    }

    private void MigrateKeyRemapsIfNeeded()
    {
        try
        {
            if (GetSetting("keyRemapsSeeded") == "1") return;
            if (string.IsNullOrWhiteSpace(GetSetting("keyRemaps")))
                SetSetting("keyRemaps", DefaultKeyRemapsJson());
            SetSetting("keyRemapsSeeded", "1");
        }
        catch { }
    }

    private void MigrateFileScopesToHomeIfNeeded()
    {
        try
        {
            if (GetSetting("fileIndexHomeMigrated") == "1") return;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!Directory.Exists(home)) return;

            var raw = GetSetting("fileSearchScopes");
            List<string> scopes = new();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try { scopes = JsonSerializer.Deserialize<List<string>>(raw) ?? new(); } catch { }
            }

            if (!scopes.Any(s => string.Equals(s.TrimEnd('\\'), home.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            {
                var homePrefix = home.TrimEnd('\\') + "\\";
                var kept = scopes
                    .Where(s => !s.StartsWith(homePrefix, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                kept.Insert(0, home);
                SetSetting("fileSearchScopes", JsonSerializer.Serialize(kept));
            }
            SetSetting("fileIndexHomeMigrated", "1");
        }
        catch { }
    }

    private void MigrateLegacyDataIfNeeded(string localApp, string targetDir)
    {
        try
        {
            var legacyDir = Path.Combine(localApp, "RaycastPersonal");
            var legacyDb = Path.Combine(legacyDir, "data.db");
            if (File.Exists(DbPath) || !File.Exists(legacyDb)) return;

            File.Copy(legacyDb, DbPath, overwrite: false);
            foreach (var sub in new[] { "icons", "clipboard", "scripts", "captures", "extensions" })
            {
                var srcSub = Path.Combine(legacyDir, sub);
                if (!Directory.Exists(srcSub)) continue;
                var dstSub = Path.Combine(targetDir, sub);
                Directory.CreateDirectory(dstSub);
                foreach (var srcFile in Directory.GetFiles(srcSub, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(srcSub, srcFile);
                    var dstFile = Path.Combine(dstSub, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                    if (!File.Exists(dstFile)) File.Copy(srcFile, dstFile, overwrite: false);
                }
            }
        }
        catch { }
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection($"Data Source={DbPath};Cache=Shared");
        conn.Open();
        return conn;
    }

    private void InitializeSchema()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;

                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS clipboard_items (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    kind TEXT NOT NULL,
                    content TEXT NOT NULL,
                    preview TEXT NOT NULL,
                    image_file TEXT,
                    source_app TEXT,
                    char_count INTEGER NOT NULL DEFAULT 0,
                    word_count INTEGER NOT NULL DEFAULT 0,
                    image_width INTEGER,
                    image_height INTEGER,
                    ocr_text TEXT,
                    pinned INTEGER NOT NULL DEFAULT 0,
                    content_hash TEXT NOT NULL,
                    created_at INTEGER NOT NULL,
                    updated_at INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_clipboard_updated ON clipboard_items(pinned DESC, updated_at DESC);
                CREATE INDEX IF NOT EXISTS idx_clipboard_hash ON clipboard_items(content_hash);

                CREATE TABLE IF NOT EXISTS snippets (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    keyword TEXT NOT NULL,
                    content TEXT NOT NULL,
                    category TEXT NOT NULL DEFAULT 'General',
                    enabled INTEGER NOT NULL DEFAULT 1,
                    created_at INTEGER NOT NULL,
                    updated_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS quicklinks (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    link TEXT NOT NULL,
                    open_with TEXT,
                    icon TEXT NOT NULL DEFAULT 'link',
                    created_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS notes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    title TEXT NOT NULL,
                    content TEXT NOT NULL,
                    pinned INTEGER NOT NULL DEFAULT 0,
                    created_at INTEGER NOT NULL,
                    updated_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS frecency (
                    item_id TEXT PRIMARY KEY,
                    count INTEGER NOT NULL DEFAULT 1,
                    last_used_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS command_overrides (
                    command_id TEXT PRIMARY KEY,
                    alias TEXT,
                    hotkey TEXT,
                    enabled INTEGER NOT NULL DEFAULT 1,
                    pinned INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS calculator_history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    expression TEXT NOT NULL,
                    result TEXT NOT NULL,
                    kind TEXT NOT NULL DEFAULT 'math',
                    created_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS color_history (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    hex TEXT NOT NULL,
                    rgb TEXT NOT NULL,
                    hsl TEXT NOT NULL,
                    created_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS custom_themes (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    appearance TEXT NOT NULL DEFAULT 'dark',
                    background TEXT NOT NULL,
                    background_secondary TEXT NOT NULL,
                    foreground TEXT NOT NULL,
                    accent TEXT NOT NULL,
                    opacity REAL NOT NULL DEFAULT 0.92,
                    radius INTEGER NOT NULL DEFAULT 12,
                    font_scale REAL NOT NULL DEFAULT 1.0
                );

                CREATE TABLE IF NOT EXISTS focus_sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    label TEXT NOT NULL,
                    duration_minutes INTEGER NOT NULL,
                    completed INTEGER NOT NULL DEFAULT 1,
                    started_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS installed_extensions (
                    id TEXT PRIMARY KEY,
                    installed INTEGER NOT NULL DEFAULT 1,
                    updated_at INTEGER NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();

            // Safe migration for existing databases
            try
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE clipboard_items ADD COLUMN ocr_text TEXT";
                alter.ExecuteNonQuery();
            }
            catch { /* column already exists */ }

            // Usage history: comma-separated unix-ms timestamps of the last N uses (for time-of-day suggestions)
            try
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE frecency ADD COLUMN history TEXT";
                alter.ExecuteNonQuery();
            }
            catch { /* column already exists */ }
        }
    }

    private void SeedDefaultsIfFirstRun()
    {
        if (GetSetting("seeded_v1") == "1") return;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var defaultSettings = new Dictionary<string, string>
        {
            ["seeded_v1"] = "1",
            ["launcherHotkey"] = "Alt+Space",
            ["replaceStartMenu"] = "true",
            ["replaceAltTab"] = "true",
            ["keyRemaps"] = DefaultKeyRemapsJson(),
            ["notesHotkey"] = "Alt+Shift+N",
            ["clipboardHotkey"] = "Alt+Shift+V",
            ["dictationHotkey"] = "Alt+H",
            ["themeId"] = "raycast-dark",
            ["followSystemAppearance"] = "false",
            ["darkThemeId"] = "raycast-dark",
            ["lightThemeId"] = "raycast-light",
            ["interfaceSize"] = "medium",
            ["compactMode"] = "false",
            ["showFavoritesInCompact"] = "true",
            ["showInTray"] = "true",
            ["launchAtStartup"] = "true",
            ["showOnActiveMonitor"] = "true",
            ["timeFormat"] = "24h",
            ["appDeepSearch"] = "false",
            ["appHotkeyAction"] = "launch",
            ["confirmDestructive"] = "true",
            ["defaultTranslateSource"] = "auto",
            ["defaultTranslateTarget"] = "he",
            ["defaultSkinTone"] = "0",
            ["captureShowHud"] = "true",
            ["snippetAutoExpand"] = "true",
            ["clipboardRetentionDays"] = "30",
            ["clipboardMaxItems"] = "500",
            ["clipboardExcludedApps"] = "KeePass,1Password,Bitwarden",
            ["autoCheckUpdates"] = "true",
            ["notifyUpdates"] = "true",
            ["notifyNewApps"] = "true",
            ["windowGap"] = "8",
            ["almostMaximizeRatio"] = "0.9",
            ["notesOpacity"] = "0.96",
            ["notesAlwaysOnTop"] = "true",
            ["fileSearchScopes"] = JsonSerializer.Serialize(new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            }.Where(Directory.Exists).Distinct().ToArray()),
            ["scriptDirectories"] = JsonSerializer.Serialize(new[] { ScriptsDirectory }),
        };

        foreach (var kv in defaultSettings)
            SetSetting(kv.Key, kv.Value);

        var defaultLinks = new (string Name, string Link, string Icon)[]
        {
            ("Google Search", "https://www.google.com/search?q={query}", "search"),
            ("GitHub Search", "https://github.com/search?q={query}", "code"),
            ("YouTube Search", "https://www.youtube.com/results?search_query={query}", "play"),
            ("Wikipedia", "https://en.wikipedia.org/wiki/Special:Search?search={query}", "book"),
            ("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q={query}", "globe"),
            ("Google Maps", "https://www.google.com/maps/search/{query}", "map"),
        };
        foreach (var l in defaultLinks)
            UpsertQuicklink(new QuicklinkDto { Name = l.Name, Link = l.Link, Icon = l.Icon, CreatedAt = now });

        var defaultSnippets = new (string Name, string Keyword, string Content, string Category)[]
        {
            ("Today's Date", "!date", "{date}", "Dates"),
            ("Current Time", "!time", "{time}", "Dates"),
            ("ISO Timestamp", "!iso", "{datetime}", "Dates"),
            ("UUID v4", "!uuid", "{uuid}", "Dev"),
            ("Shrug", "!shrug", "¯\\_(ツ)_/¯", "Fun"),
            ("Markdown Checklist", "!todo", "- [ ] {cursor}", "Notes"),
        };
        foreach (var s in defaultSnippets)
            UpsertSnippet(new SnippetDto { Name = s.Name, Keyword = s.Keyword, Content = s.Content, Category = s.Category, Enabled = true });

        UpsertNote(new NoteDto
        {
            Title = "Welcome to Floating Notes",
            Content = "# Quick Scratchpad\n\n- Press `Alt+Shift+N` anytime to toggle Floating Notes.\n- Pin this window on top while working.\n- Everything saves locally to SQLite (`%LOCALAPPDATA%\\nstart77\\data.db`).\n\n- [ ] Try `Ctrl+K` in the launcher for Actions\n- [ ] Customize your theme in Settings → Theme Studio",
            Pinned = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        SeedSampleScripts();
    }

    private void SeedSampleScripts()
    {
        try
        {
            var ipScript = Path.Combine(ScriptsDirectory, "public-ip.ps1");
            if (!File.Exists(ipScript))
            {
                File.WriteAllText(ipScript, """
                    # @raycast.title Network Info
                    # @raycast.mode fullOutput
                    # @raycast.packageName System
                    # @raycast.description Show local IPv4 addresses and default gateway
                    Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -ne '127.0.0.1' } | Select-Object InterfaceAlias, IPAddress | Format-Table -AutoSize
                    """);
            }

            var uptimeScript = Path.Combine(ScriptsDirectory, "system-uptime.ps1");
            if (!File.Exists(uptimeScript))
            {
                File.WriteAllText(uptimeScript, """
                    # @raycast.title System Uptime
                    # @raycast.mode fullOutput
                    # @raycast.packageName System
                    # @raycast.description Print how long Windows has been running
                    $os = Get-CimInstance Win32_OperatingSystem
                    $up = (Get-Date) - $os.LastBootUpTime
                    Write-Output ("Uptime: {0}d {1}h {2}m (Booted: {3})" -f $up.Days, $up.Hours, $up.Minutes, $os.LastBootUpTime)
                    """);
            }

            var pingScript = Path.Combine(ScriptsDirectory, "quick-ping.ps1");
            if (!File.Exists(pingScript))
            {
                File.WriteAllText(pingScript, """
                    # @raycast.title Ping Host
                    # @raycast.mode fullOutput
                    # @raycast.packageName Network
                    # @raycast.description Ping a hostname or IP 3 times
                    # @raycast.argument1 { "placeholder": "Host (e.g. 1.1.1.1)", "optional": true }
                    param([string]$Target = "1.1.1.1")
                    if ([string]::IsNullOrWhiteSpace($Target)) { $Target = "1.1.1.1" }
                    Test-Connection -ComputerName $Target -Count 3 | Format-Table Address, Latency, Status -AutoSize
                    """);
            }
        }
        catch { /* non-fatal */ }
    }

    public string? GetSetting(string key)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public Dictionary<string, string> GetAllSettings()
    {
        lock (_lock)
        {
            var dict = new Dictionary<string, string>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM settings";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dict[r.GetString(0)] = r.GetString(1);
            return dict;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    public long UpsertClipboardItem(string kind, string content, string preview, string? imageFile, string? sourceApp, int charCount, int wordCount, int? imgW, int? imgH, string contentHash, int maxItems)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();

            using (var check = conn.CreateCommand())
            {
                check.CommandText = "SELECT id FROM clipboard_items WHERE content_hash = $h LIMIT 1";
                check.Parameters.AddWithValue("$h", contentHash);
                var existing = check.ExecuteScalar();
                if (existing is long id)
                {
                    using var upd = conn.CreateCommand();
                    upd.CommandText = "UPDATE clipboard_items SET updated_at = $t, source_app = COALESCE($app, source_app) WHERE id = $id";
                    upd.Parameters.AddWithValue("$t", now);
                    upd.Parameters.AddWithValue("$app", (object?)sourceApp ?? DBNull.Value);
                    upd.Parameters.AddWithValue("$id", id);
                    upd.ExecuteNonQuery();
                    return id;
                }
            }

            long insertedId;
            using (var ins = conn.CreateCommand())
            {
                ins.CommandText = """
                    INSERT INTO clipboard_items(kind, content, preview, image_file, source_app, char_count, word_count, image_width, image_height, pinned, content_hash, created_at, updated_at)
                    VALUES($kind, $content, $preview, $img, $app, $cc, $wc, $iw, $ih, 0, $hash, $now, $now);
                    SELECT last_insert_rowid();
                    """;
                ins.Parameters.AddWithValue("$kind", kind);
                ins.Parameters.AddWithValue("$content", content);
                ins.Parameters.AddWithValue("$preview", preview);
                ins.Parameters.AddWithValue("$img", (object?)imageFile ?? DBNull.Value);
                ins.Parameters.AddWithValue("$app", (object?)sourceApp ?? DBNull.Value);
                ins.Parameters.AddWithValue("$cc", charCount);
                ins.Parameters.AddWithValue("$wc", wordCount);
                ins.Parameters.AddWithValue("$iw", (object?)imgW ?? DBNull.Value);
                ins.Parameters.AddWithValue("$ih", (object?)imgH ?? DBNull.Value);
                ins.Parameters.AddWithValue("$hash", contentHash);
                ins.Parameters.AddWithValue("$now", now);
                insertedId = (long)(ins.ExecuteScalar() ?? 0L);
            }

            if (maxItems > 0)
            {
                using var prune = conn.CreateCommand();
                prune.CommandText = """
                    DELETE FROM clipboard_items
                    WHERE pinned = 0 AND id NOT IN (
                        SELECT id FROM clipboard_items WHERE pinned = 0 ORDER BY updated_at DESC LIMIT $lim
                    )
                    """;
                prune.Parameters.AddWithValue("$lim", maxItems);
                prune.ExecuteNonQuery();
            }

            return insertedId;
        }
    }

    public List<ClipboardItemDto> GetClipboardItems(string? query = null, string? kind = null, int limit = 200)
    {
        lock (_lock)
        {
            var items = new List<ClipboardItemDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            var sql = "SELECT id, kind, content, preview, image_file, source_app, char_count, word_count, image_width, image_height, pinned, created_at, updated_at, ocr_text FROM clipboard_items WHERE 1=1";
            if (!string.IsNullOrWhiteSpace(kind) && kind != "all")
            {
                if (kind == "pinned") sql += " AND pinned = 1";
                else sql += " AND kind = $kind";
            }
            if (!string.IsNullOrWhiteSpace(query))
            {
                sql += " AND (content LIKE $q OR preview LIKE $q OR source_app LIKE $q OR ocr_text LIKE $q)";
            }
            sql += " ORDER BY pinned DESC, updated_at DESC LIMIT $lim";
            cmd.CommandText = sql;
            if (!string.IsNullOrWhiteSpace(kind) && kind != "all" && kind != "pinned")
                cmd.Parameters.AddWithValue("$kind", kind);
            if (!string.IsNullOrWhiteSpace(query))
                cmd.Parameters.AddWithValue("$q", $"%{query}%");
            cmd.Parameters.AddWithValue("$lim", limit);

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var imgFile = r.IsDBNull(4) ? null : r.GetString(4);
                items.Add(new ClipboardItemDto
                {
                    Id = r.GetInt64(0),
                    Kind = r.GetString(1),
                    Content = r.GetString(2),
                    Preview = r.GetString(3),
                    ImageUrl = imgFile != null ? $"https://clipboard.local/{Uri.EscapeDataString(imgFile)}" : null,
                    SourceApp = r.IsDBNull(5) ? null : r.GetString(5),
                    CharCount = r.GetInt32(6),
                    WordCount = r.GetInt32(7),
                    ImageWidth = r.IsDBNull(8) ? null : r.GetInt32(8),
                    ImageHeight = r.IsDBNull(9) ? null : r.GetInt32(9),
                    Pinned = r.GetInt32(10) == 1,
                    CreatedAt = r.GetInt64(11),
                    UpdatedAt = r.GetInt64(12),
                    OcrText = r.IsDBNull(13) ? null : r.GetString(13)
                });
            }
            return items;
        }
    }

    public (ClipboardItemDto? Item, string? ImageFile) GetClipboardItemById(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, kind, content, preview, image_file, source_app, char_count, word_count, image_width, image_height, pinned, created_at, updated_at, ocr_text FROM clipboard_items WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return (null, null);
            var imgFile = r.IsDBNull(4) ? null : r.GetString(4);
            var dto = new ClipboardItemDto
            {
                Id = r.GetInt64(0),
                Kind = r.GetString(1),
                Content = r.GetString(2),
                Preview = r.GetString(3),
                ImageUrl = imgFile != null ? $"https://clipboard.local/{Uri.EscapeDataString(imgFile)}" : null,
                SourceApp = r.IsDBNull(5) ? null : r.GetString(5),
                CharCount = r.GetInt32(6),
                WordCount = r.GetInt32(7),
                ImageWidth = r.IsDBNull(8) ? null : r.GetInt32(8),
                ImageHeight = r.IsDBNull(9) ? null : r.GetInt32(9),
                Pinned = r.GetInt32(10) == 1,
                CreatedAt = r.GetInt64(11),
                UpdatedAt = r.GetInt64(12),
                OcrText = r.IsDBNull(13) ? null : r.GetString(13)
            };
            return (dto, imgFile);
        }
    }

    public void UpdateClipboardOcrText(long id, string ocrText)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE clipboard_items SET ocr_text = $txt WHERE id = $id";
            cmd.Parameters.AddWithValue("$txt", ocrText);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void ToggleClipboardPin(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE clipboard_items SET pinned = CASE WHEN pinned = 1 THEN 0 ELSE 1 END WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteClipboardItem(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var sel = conn.CreateCommand();
            sel.CommandText = "SELECT image_file FROM clipboard_items WHERE id = $id";
            sel.Parameters.AddWithValue("$id", id);
            var img = sel.ExecuteScalar() as string;

            using var del = conn.CreateCommand();
            del.CommandText = "DELETE FROM clipboard_items WHERE id = $id";
            del.Parameters.AddWithValue("$id", id);
            del.ExecuteNonQuery();

            if (!string.IsNullOrEmpty(img))
            {
                var full = Path.Combine(ClipboardDirectory, img);
                if (File.Exists(full)) File.Delete(full);
            }
        }
    }

    public void ClearClipboardHistory(bool includePinned = false)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = includePinned ? "DELETE FROM clipboard_items" : "DELETE FROM clipboard_items WHERE pinned = 0";
            cmd.ExecuteNonQuery();
        }
    }

    public List<SnippetDto> GetSnippets()
    {
        lock (_lock)
        {
            var list = new List<SnippetDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, keyword, content, category, enabled, created_at, updated_at FROM snippets ORDER BY name COLLATE NOCASE";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new SnippetDto
                {
                    Id = r.GetInt64(0),
                    Name = r.GetString(1),
                    Keyword = r.GetString(2),
                    Content = r.GetString(3),
                    Category = r.GetString(4),
                    Enabled = r.GetInt32(5) == 1,
                    CreatedAt = r.GetInt64(6),
                    UpdatedAt = r.GetInt64(7)
                });
            }
            return list;
        }
    }

    public long UpsertSnippet(SnippetDto s)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            if (s.Id > 0)
            {
                cmd.CommandText = "UPDATE snippets SET name=$n, keyword=$k, content=$c, category=$cat, enabled=$e, updated_at=$u WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", s.Id);
            }
            else
            {
                cmd.CommandText = "INSERT INTO snippets(name, keyword, content, category, enabled, created_at, updated_at) VALUES($n,$k,$c,$cat,$e,$u,$u); SELECT last_insert_rowid();";
            }
            cmd.Parameters.AddWithValue("$n", s.Name);
            cmd.Parameters.AddWithValue("$k", s.Keyword);
            cmd.Parameters.AddWithValue("$c", s.Content);
            cmd.Parameters.AddWithValue("$cat", string.IsNullOrWhiteSpace(s.Category) ? "General" : s.Category);
            cmd.Parameters.AddWithValue("$e", s.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$u", now);
            return s.Id > 0 ? (cmd.ExecuteNonQuery() > 0 ? s.Id : s.Id) : (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    public void DeleteSnippet(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM snippets WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public List<QuicklinkDto> GetQuicklinks()
    {
        lock (_lock)
        {
            var list = new List<QuicklinkDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, link, open_with, icon, created_at FROM quicklinks ORDER BY name COLLATE NOCASE";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new QuicklinkDto
                {
                    Id = r.GetInt64(0),
                    Name = r.GetString(1),
                    Link = r.GetString(2),
                    OpenWith = r.IsDBNull(3) ? null : r.GetString(3),
                    Icon = r.GetString(4),
                    CreatedAt = r.GetInt64(5)
                });
            }
            return list;
        }
    }

    public long UpsertQuicklink(QuicklinkDto q)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            if (q.Id > 0)
            {
                cmd.CommandText = "UPDATE quicklinks SET name=$n, link=$l, open_with=$ow, icon=$ic WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", q.Id);
            }
            else
            {
                cmd.CommandText = "INSERT INTO quicklinks(name, link, open_with, icon, created_at) VALUES($n,$l,$ow,$ic,$now); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$now", now);
            }
            cmd.Parameters.AddWithValue("$n", q.Name);
            cmd.Parameters.AddWithValue("$l", q.Link);
            cmd.Parameters.AddWithValue("$ow", (object?)q.OpenWith ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ic", string.IsNullOrWhiteSpace(q.Icon) ? "link" : q.Icon);
            return q.Id > 0 ? (cmd.ExecuteNonQuery() > 0 ? q.Id : q.Id) : (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    public void DeleteQuicklink(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM quicklinks WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public List<NoteDto> GetNotes()
    {
        lock (_lock)
        {
            var list = new List<NoteDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, title, content, pinned, created_at, updated_at FROM notes ORDER BY pinned DESC, updated_at DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new NoteDto
                {
                    Id = r.GetInt64(0),
                    Title = r.GetString(1),
                    Content = r.GetString(2),
                    Pinned = r.GetInt32(3) == 1,
                    CreatedAt = r.GetInt64(4),
                    UpdatedAt = r.GetInt64(5)
                });
            }
            return list;
        }
    }

    public NoteDto UpsertNote(NoteDto n)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            if (n.Id > 0)
            {
                cmd.CommandText = "UPDATE notes SET title=$t, content=$c, pinned=$p, updated_at=$u WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", n.Id);
            }
            else
            {
                cmd.CommandText = "INSERT INTO notes(title, content, pinned, created_at, updated_at) VALUES($t,$c,$p,$u,$u); SELECT last_insert_rowid();";
            }
            cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(n.Title) ? "Untitled Note" : n.Title);
            cmd.Parameters.AddWithValue("$c", n.Content ?? "");
            cmd.Parameters.AddWithValue("$p", n.Pinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$u", now);
            if (n.Id <= 0)
            {
                n.Id = (long)(cmd.ExecuteScalar() ?? 0L);
                n.CreatedAt = now;
            }
            else
            {
                cmd.ExecuteNonQuery();
            }
            n.UpdatedAt = now;
            return n;
        }
    }

    public void DeleteNote(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM notes WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public List<FrecencyEntryDto> GetFrecency()
    {
        lock (_lock)
        {
            var list = new List<FrecencyEntryDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            // Top items by count, plus the most recently used ones (so the "Recent" section never misses fresh one-off uses)
            cmd.CommandText = """
                SELECT item_id, count, last_used_at, history FROM frecency
                WHERE item_id IN (SELECT item_id FROM frecency ORDER BY count DESC, last_used_at DESC LIMIT 200)
                   OR item_id IN (SELECT item_id FROM frecency ORDER BY last_used_at DESC LIMIT 30)
                ORDER BY count DESC, last_used_at DESC
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new FrecencyEntryDto
                {
                    ItemId = r.GetString(0),
                    Count = r.GetInt32(1),
                    LastUsedAt = r.GetInt64(2),
                    History = r.IsDBNull(3) ? null : ParseHistory(r.GetString(3))
                });
            }
            return list;
        }
    }

    /// <summary>Raised after a use is recorded: (itemId, use count including this one). Fired outside the DB lock.</summary>
    public event Action<string, int>? FrecencyRecorded;

    public void RecordFrecency(string itemId)
    {
        int newCount;
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            string? prevHistory = null;
            int prevCount = 0;
            using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT history, count FROM frecency WHERE item_id = $id";
                sel.Parameters.AddWithValue("$id", itemId);
                using var rd = sel.ExecuteReader();
                if (rd.Read())
                {
                    if (!rd.IsDBNull(0)) prevHistory = rd.GetString(0);
                    if (!rd.IsDBNull(1)) prevCount = rd.GetInt32(1);
                }
            }
            newCount = prevCount + 1;
            var hist = prevHistory is null ? new List<long>() : ParseHistory(prevHistory);
            hist.Add(now);
            if (hist.Count > FrecencyHistoryMax) hist.RemoveRange(0, hist.Count - FrecencyHistoryMax);
            var histStr = string.Join(",", hist);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO frecency(item_id, count, last_used_at, history) VALUES($id, 1, $now, $hist)
                ON CONFLICT(item_id) DO UPDATE SET count = frecency.count + 1, last_used_at = excluded.last_used_at, history = excluded.history
                """;
            cmd.Parameters.AddWithValue("$id", itemId);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.Parameters.AddWithValue("$hist", histStr);
            cmd.ExecuteNonQuery();
        }
        try { FrecencyRecorded?.Invoke(itemId, newCount); } catch { }
    }

    private const int FrecencyHistoryMax = 20;

    private static List<long> ParseHistory(string s)
    {
        var list = new List<long>();
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (long.TryParse(part, out var t)) list.Add(t);
        return list;
    }

    public List<CommandOverrideDto> GetCommandOverrides()
    {
        lock (_lock)
        {
            var list = new List<CommandOverrideDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT command_id, alias, hotkey, enabled, pinned FROM command_overrides";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new CommandOverrideDto
                {
                    CommandId = r.GetString(0),
                    Alias = r.IsDBNull(1) ? null : r.GetString(1),
                    Hotkey = r.IsDBNull(2) ? null : r.GetString(2),
                    Enabled = r.GetInt32(3) == 1,
                    Pinned = r.GetInt32(4) == 1
                });
            }
            return list;
        }
    }

    public void UpsertCommandOverride(CommandOverrideDto o)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO command_overrides(command_id, alias, hotkey, enabled, pinned) VALUES($id, $a, $h, $e, $p)
                ON CONFLICT(command_id) DO UPDATE SET alias=excluded.alias, hotkey=excluded.hotkey, enabled=excluded.enabled, pinned=excluded.pinned
                """;
            cmd.Parameters.AddWithValue("$id", o.CommandId);
            cmd.Parameters.AddWithValue("$a", string.IsNullOrWhiteSpace(o.Alias) ? DBNull.Value : o.Alias.Trim());
            cmd.Parameters.AddWithValue("$h", string.IsNullOrWhiteSpace(o.Hotkey) ? DBNull.Value : o.Hotkey.Trim());
            cmd.Parameters.AddWithValue("$e", o.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$p", o.Pinned ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public List<CalcHistoryDto> GetCalculatorHistory(int limit = 50)
    {
        lock (_lock)
        {
            var list = new List<CalcHistoryDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, expression, result, kind, created_at FROM calculator_history ORDER BY created_at DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new CalcHistoryDto
                {
                    Id = r.GetInt64(0),
                    Expression = r.GetString(1),
                    Result = r.GetString(2),
                    Kind = r.GetString(3),
                    CreatedAt = r.GetInt64(4)
                });
            }
            return list;
        }
    }

    public void AddCalculatorHistory(string expression, string result, string kind)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO calculator_history(expression, result, kind, created_at) VALUES($e, $r, $k, $now)";
            cmd.Parameters.AddWithValue("$e", expression);
            cmd.Parameters.AddWithValue("$r", result);
            cmd.Parameters.AddWithValue("$k", kind);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
    }

    public List<ColorHistoryDto> GetColorHistory(int limit = 60)
    {
        lock (_lock)
        {
            var list = new List<ColorHistoryDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, hex, rgb, hsl, created_at FROM color_history ORDER BY created_at DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new ColorHistoryDto
                {
                    Id = r.GetInt64(0),
                    Hex = r.GetString(1),
                    Rgb = r.GetString(2),
                    Hsl = r.GetString(3),
                    CreatedAt = r.GetInt64(4)
                });
            }
            return list;
        }
    }

    public long AddColorHistory(string hex, string rgb, string hsl)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO color_history(hex, rgb, hsl, created_at) VALUES($hex, $rgb, $hsl, $now); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$hex", hex);
            cmd.Parameters.AddWithValue("$rgb", rgb);
            cmd.Parameters.AddWithValue("$hsl", hsl);
            cmd.Parameters.AddWithValue("$now", now);
            return (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    public List<CustomThemeDto> GetCustomThemes()
    {
        lock (_lock)
        {
            var list = new List<CustomThemeDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, appearance, background, background_secondary, foreground, accent, opacity, radius, font_scale FROM custom_themes";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new CustomThemeDto
                {
                    Id = r.GetString(0),
                    Name = r.GetString(1),
                    Appearance = r.GetString(2),
                    Background = r.GetString(3),
                    BackgroundSecondary = r.GetString(4),
                    Foreground = r.GetString(5),
                    Accent = r.GetString(6),
                    Opacity = r.GetDouble(7),
                    Radius = r.GetInt32(8),
                    FontScale = r.GetDouble(9)
                });
            }
            return list;
        }
    }

    public void UpsertCustomTheme(CustomThemeDto t)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO custom_themes(id, name, appearance, background, background_secondary, foreground, accent, opacity, radius, font_scale)
                VALUES($id,$n,$ap,$bg,$bgs,$fg,$ac,$op,$rad,$fs)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, appearance=excluded.appearance, background=excluded.background,
                    background_secondary=excluded.background_secondary, foreground=excluded.foreground, accent=excluded.accent,
                    opacity=excluded.opacity, radius=excluded.radius, font_scale=excluded.font_scale
                """;
            cmd.Parameters.AddWithValue("$id", t.Id);
            cmd.Parameters.AddWithValue("$n", t.Name);
            cmd.Parameters.AddWithValue("$ap", t.Appearance);
            cmd.Parameters.AddWithValue("$bg", t.Background);
            cmd.Parameters.AddWithValue("$bgs", t.BackgroundSecondary);
            cmd.Parameters.AddWithValue("$fg", t.Foreground);
            cmd.Parameters.AddWithValue("$ac", t.Accent);
            cmd.Parameters.AddWithValue("$op", t.Opacity);
            cmd.Parameters.AddWithValue("$rad", t.Radius);
            cmd.Parameters.AddWithValue("$fs", t.FontScale);
            cmd.ExecuteNonQuery();
        }
    }

    public List<FocusSessionDto> GetFocusSessions(int limit = 20)
    {
        lock (_lock)
        {
            var list = new List<FocusSessionDto>();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, label, duration_minutes, completed, started_at FROM focus_sessions ORDER BY started_at DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new FocusSessionDto
                {
                    Id = r.GetInt64(0),
                    Label = r.GetString(1),
                    DurationMinutes = r.GetInt32(2),
                    Completed = r.GetInt32(3) == 1,
                    StartedAt = r.GetInt64(4)
                });
            }
            return list;
        }
    }

    public void AddFocusSession(string label, int durationMinutes, bool completed)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO focus_sessions(label, duration_minutes, completed, started_at) VALUES($l,$d,$c,$s)";
            cmd.Parameters.AddWithValue("$l", label);
            cmd.Parameters.AddWithValue("$d", durationMinutes);
            cmd.Parameters.AddWithValue("$c", completed ? 1 : 0);
            cmd.Parameters.AddWithValue("$s", now);
            cmd.ExecuteNonQuery();
        }
    }

    public string ExportBackupJson()
    {
        var payload = new
        {
            exportedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            settings = GetAllSettings(),
            snippets = GetSnippets(),
            quicklinks = GetQuicklinks(),
            notes = GetNotes(),
            commandOverrides = GetCommandOverrides(),
            customThemes = GetCustomThemes()
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    public void ImportBackupJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (root.TryGetProperty("settings", out var sEl) && sEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in sEl.EnumerateObject())
                SetSetting(p.Name, p.Value.GetString() ?? "");
        }
        if (root.TryGetProperty("snippets", out var snEl))
        {
            var items = JsonSerializer.Deserialize<List<SnippetDto>>(snEl.GetRawText(), opts);
            if (items != null) foreach (var s in items) { s.Id = 0; UpsertSnippet(s); }
        }
        if (root.TryGetProperty("quicklinks", out var qEl))
        {
            var items = JsonSerializer.Deserialize<List<QuicklinkDto>>(qEl.GetRawText(), opts);
            if (items != null) foreach (var q in items) { q.Id = 0; UpsertQuicklink(q); }
        }
        if (root.TryGetProperty("notes", out var nEl))
        {
            var items = JsonSerializer.Deserialize<List<NoteDto>>(nEl.GetRawText(), opts);
            if (items != null) foreach (var n in items) { n.Id = 0; UpsertNote(n); }
        }
        if (root.TryGetProperty("commandOverrides", out var cEl))
        {
            var items = JsonSerializer.Deserialize<List<CommandOverrideDto>>(cEl.GetRawText(), opts);
            if (items != null) foreach (var c in items) UpsertCommandOverride(c);
        }
        if (root.TryGetProperty("customThemes", out var tEl))
        {
            var items = JsonSerializer.Deserialize<List<CustomThemeDto>>(tEl.GetRawText(), opts);
            if (items != null) foreach (var t in items) UpsertCustomTheme(t);
        }
    }

    public Dictionary<string, bool> GetExtensionInstallStates()
    {
        lock (_lock)
        {
            var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, installed FROM installed_extensions";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dict[r.GetString(0)] = r.GetInt32(1) == 1;
            return dict;
        }
    }

    public void SetExtensionInstalled(string id, bool installed)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO installed_extensions(id, installed, updated_at) VALUES($id, $inst, $now)
                ON CONFLICT(id) DO UPDATE SET installed=excluded.installed, updated_at=excluded.updated_at
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$inst", installed ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
    }
}
