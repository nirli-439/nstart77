using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Windows;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

/// <summary>A task in the local nstart77 task list.</summary>
public sealed class LocalTaskDto
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    /// <summary>Due date/time as Unix milliseconds (local wall-clock converted by the frontend), or null.</summary>
    public long? DueAt { get; set; }
    public bool HasTime { get; set; }
    public bool Completed { get; set; }
    public long? CompletedAt { get; set; }
    public long CreatedAt { get; set; }
}

/// <summary>
/// Local task list stored in its own table inside the shared nstart77 SQLite database.
/// Kept separate from DatabaseService so it can evolve without touching shared code.
/// </summary>
public sealed class LocalTasksStore
{
    private readonly string _dbPath;
    private readonly object _lock = new();

    public LocalTasksStore(DatabaseService db)
    {
        _dbPath = db.DbPath;
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS local_tasks (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    title TEXT NOT NULL,
                    notes TEXT NOT NULL DEFAULT '',
                    due_at INTEGER NULL,
                    has_time INTEGER NOT NULL DEFAULT 0,
                    completed INTEGER NOT NULL DEFAULT 0,
                    completed_at INTEGER NULL,
                    created_at INTEGER NOT NULL
                );";
            cmd.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection($"Data Source={_dbPath};Cache=Shared");
        conn.Open();
        return conn;
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public List<LocalTaskDto> List()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT id, title, notes, due_at, has_time, completed, completed_at, created_at FROM local_tasks
                                ORDER BY completed ASC,
                                         CASE WHEN completed = 1 THEN -COALESCE(completed_at, 0) ELSE 0 END,
                                         CASE WHEN due_at IS NULL THEN 1 ELSE 0 END, due_at ASC, created_at DESC";
            using var r = cmd.ExecuteReader();
            var list = new List<LocalTaskDto>();
            while (r.Read())
            {
                list.Add(new LocalTaskDto
                {
                    Id = r.GetInt64(0),
                    Title = r.GetString(1),
                    Notes = r.GetString(2),
                    DueAt = r.IsDBNull(3) ? null : r.GetInt64(3),
                    HasTime = r.GetInt64(4) == 1,
                    Completed = r.GetInt64(5) == 1,
                    CompletedAt = r.IsDBNull(6) ? null : r.GetInt64(6),
                    CreatedAt = r.GetInt64(7),
                });
            }
            return list;
        }
    }

    public LocalTaskDto Add(string title, string notes, long? dueAt, bool hasTime)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new InvalidOperationException("Task title is empty");
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO local_tasks (title, notes, due_at, has_time, completed, created_at)
                                VALUES ($t, $n, $d, $h, 0, $c); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$t", title.Trim());
            cmd.Parameters.AddWithValue("$n", notes ?? "");
            cmd.Parameters.AddWithValue("$d", dueAt.HasValue && dueAt.Value > 0 ? dueAt.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$h", hasTime && dueAt.HasValue ? 1 : 0);
            cmd.Parameters.AddWithValue("$c", Now());
            var id = (long)(cmd.ExecuteScalar() ?? 0L);
            return List().First(t => t.Id == id);
        }
    }

    public void Update(long id, string? title, string? notes, bool setDue, long? dueAt, bool? hasTime, bool? completed)
    {
        lock (_lock)
        {
            using var conn = Open();
            var sets = new List<string>();
            using var cmd = conn.CreateCommand();
            if (title != null && title.Trim().Length > 0) { sets.Add("title = $t"); cmd.Parameters.AddWithValue("$t", title.Trim()); }
            if (notes != null) { sets.Add("notes = $n"); cmd.Parameters.AddWithValue("$n", notes); }
            if (setDue)
            {
                sets.Add("due_at = $d");
                cmd.Parameters.AddWithValue("$d", dueAt.HasValue && dueAt.Value > 0 ? dueAt.Value : DBNull.Value);
                sets.Add("has_time = $h");
                cmd.Parameters.AddWithValue("$h", hasTime == true && dueAt.HasValue && dueAt.Value > 0 ? 1 : 0);
            }
            if (completed.HasValue)
            {
                sets.Add("completed = $c");
                cmd.Parameters.AddWithValue("$c", completed.Value ? 1 : 0);
                sets.Add("completed_at = $ca");
                cmd.Parameters.AddWithValue("$ca", completed.Value ? Now() : DBNull.Value);
            }
            if (sets.Count == 0) return;
            cmd.CommandText = $"UPDATE local_tasks SET {string.Join(", ", sets)} WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void Delete(long id)
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM local_tasks WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public int ClearCompleted()
    {
        lock (_lock)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM local_tasks WHERE completed = 1";
            return cmd.ExecuteNonQuery();
        }
    }
}

/// <summary>
/// Bridge handler for productivity features (local tasks, TickTick / Google Tasks hand-off,
/// calendar events, desktop widgets). BridgeDispatcher forwards unknown methods here.
/// </summary>
public sealed class ProductivityBridge
{
    public static ProductivityBridge? Current { get; set; }

    private readonly DatabaseService _db;
    private readonly ClipboardMonitorService _clipboard;
    private readonly Action<string, object?> _broadcast;
    private readonly Action _hideLauncher;
    public LocalTasksStore Tasks { get; }
    public DesktopWidgetManager Widgets { get; }

    private const string TickTickExe = @"C:\Program Files (x86)\TickTick\TickTick.exe";

    public ProductivityBridge(DatabaseService db, ClipboardMonitorService clipboard, Action<string, object?> broadcast,
        Action hideLauncher, CoreWebView2Environment env, BridgeDispatcher dispatcher)
    {
        _db = db;
        _clipboard = clipboard;
        _broadcast = broadcast;
        _hideLauncher = hideLauncher;
        Tasks = new LocalTasksStore(db);
        Widgets = new DesktopWidgetManager(db, env, dispatcher);
    }

    public bool TryHandle(string method, JsonElement? p, out Task<object?> result)
    {
        result = Task.FromResult<object?>(null);
        if (!(method.StartsWith("tasks.") || method.StartsWith("productivity.") || method.StartsWith("calendar.") || method.StartsWith("widgets.")))
            return false;
        result = Task.Run(() => Handle(method, p));
        return true;
    }

    private object? Handle(string method, JsonElement? p)
    {
        switch (method)
        {
            // ---- Local tasks ----
            case "tasks.list":
                return Tasks.List();
            case "tasks.add":
                {
                    var due = GetLong(p, "dueAt");
                    var t = Tasks.Add(GetString(p, "title") ?? "", GetString(p, "notes") ?? "", due > 0 ? due : null, GetBool(p, "hasTime"));
                    TasksChanged();
                    return t;
                }
            case "tasks.update":
                {
                    bool setDue = Has(p, "dueAt");
                    var due = GetLong(p, "dueAt");
                    Tasks.Update(GetLong(p, "id"), GetString(p, "title"), GetString(p, "notes"), setDue, due > 0 ? due : null,
                        Has(p, "hasTime") ? GetBool(p, "hasTime") : null,
                        Has(p, "completed") ? GetBool(p, "completed") : null);
                    TasksChanged();
                    return true;
                }
            case "tasks.delete":
                Tasks.Delete(GetLong(p, "id"));
                TasksChanged();
                return true;
            case "tasks.clearCompleted":
                {
                    var n = Tasks.ClearCompleted();
                    TasksChanged();
                    return n;
                }

            // ---- External task apps (no-auth hand-off) ----
            case "productivity.tickTickStatus":
                return new { installed = IsTickTickInstalled() };
            case "productivity.addToTickTick":
                return AddToTickTick(GetString(p, "text") ?? "", GetBool(p, "web"));
            case "productivity.addToGoogleTasks":
                return AddToGoogleTasks(GetString(p, "title") ?? "", GetString(p, "dueLabel"));

            // ---- Calendar ----
            case "calendar.addOutlook":
                return AddToOutlook(p, GetBool(p, "forceIcs"));

            // ---- Desktop widgets ----
            case "widgets.list":
                return Widgets.List();
            case "widgets.get":
                return Widgets.Get(GetString(p, "wid") ?? "");
            case "widgets.newNote":
                {
                    var id = OnUi(() => Widgets.NewStickyNote(GetLong(p, "noteId")));
                    _broadcast("notes:changed", _db.GetNotes());
                    HideLauncherIf(p);
                    return new { ok = true, wid = id };
                }
            case "widgets.showTasks":
                OnUi(() => { Widgets.ShowTasks(); return true; });
                HideLauncherIf(p);
                return true;
            case "widgets.hideAll":
                return OnUi(() => Widgets.HideAll());
            case "widgets.showAll":
                {
                    var n = OnUi(() => Widgets.ShowAll());
                    HideLauncherIf(p);
                    return n;
                }
            case "widgets.close":
                OnUi(() => { Widgets.Close(GetString(p, "wid") ?? ""); return true; });
                return true;
            case "widgets.setColor":
                OnUi(() => { Widgets.SetColor(GetString(p, "wid") ?? "", GetString(p, "color") ?? ""); return true; });
                return true;
            case "widgets.startDrag":
                OnUi(() => { Widgets.StartDrag(GetString(p, "wid") ?? "", resize: false); return true; });
                return true;
            case "widgets.startResize":
                OnUi(() => { Widgets.StartDrag(GetString(p, "wid") ?? "", resize: true); return true; });
                return true;
        }
        throw new InvalidOperationException($"Unknown bridge method: {method}");
    }

    private void TasksChanged() => _broadcast("tasks:changed", Tasks.List());

    private void HideLauncherIf(JsonElement? p)
    {
        if (GetBool(p, "hideLauncher")) OnUi(() => { _hideLauncher(); return true; });
    }

    private static T OnUi<T>(Func<T> fn) => System.Windows.Application.Current.Dispatcher.Invoke(fn);

    private bool CopyText(string text) => OnUi(() => _clipboard.CopyTextToClipboard(text));

    private static bool ShellOpen(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    private static void Toast(string title, string body)
    {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (TipsAssistantService.Current?.Notify(title, body) == true) return;
                new NotificationToastWindow(title, body, "productivity", () => { }).Show();
            }
            catch { }
        });
    }

    public static bool IsTickTickInstalled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"ticktick\shell\open\command");
            if (key?.GetValue(null) is string s && s.Length > 0) return true;
        }
        catch { }
        return File.Exists(TickTickExe);
    }

    /// <summary>
    /// TickTick has no public no-auth "add task" API. Its apps register the ticktick:// protocol and
    /// TickTick documents ticktick://x-callback-url/v1/add_task?title=... (officially for iOS/macOS; the
    /// Windows desktop app registers the protocol but may only focus itself). We therefore always copy
    /// the text to the clipboard as well, and say so.
    /// </summary>
    private object AddToTickTick(string text, bool web)
    {
        text = text.Trim();
        if (text.Length == 0) return new { ok = false, message = "Nothing to add" };
        CopyText(text);
        OnUi(() => { _hideLauncher(); return true; });

        if (!web && IsTickTickInstalled())
        {
            var url = "ticktick://x-callback-url/v1/add_task?title=" + Uri.EscapeDataString(text);
            if (ShellOpen(url))
            {
                Toast("Sent to TickTick", $"\"{Shorten(text)}\" is on your clipboard. If TickTick doesn't add it automatically, press Ctrl+N (or click Add Task) and Ctrl+V — TickTick turns words like \"tomorrow\" into a due date.");
                return new { ok = true, message = "Opened TickTick, title copied (Ctrl+V if no task appears)", method = "protocol" };
            }
        }
        ShellOpen("https://ticktick.com/webapp/");
        Toast("Opened TickTick Web", $"\"{Shorten(text)}\" is on your clipboard. Click \"+ Add task\" and press Ctrl+V.");
        return new { ok = true, message = "Opened TickTick web, title copied — paste with Ctrl+V", method = "web" };
    }

    /// <summary>Google Tasks has no prefill URL; open the web app with the title on the clipboard.</summary>
    private object AddToGoogleTasks(string title, string? dueLabel)
    {
        title = title.Trim();
        if (title.Length == 0) return new { ok = false, message = "Nothing to add" };
        CopyText(title);
        OnUi(() => { _hideLauncher(); return true; });
        ShellOpen("https://tasks.google.com/");
        var due = string.IsNullOrWhiteSpace(dueLabel) ? "" : $" Set the date to {dueLabel}.";
        Toast("Opened Google Tasks", $"\"{Shorten(title)}\" is on your clipboard. Click \"Add a task\" and press Ctrl+V.{due}");
        return new { ok = true, message = "Opened Google Tasks, title copied — paste with Ctrl+V" };
    }

    private static string Shorten(string s) => s.Length > 60 ? s[..57] + "..." : s;

    // ---------------- Calendar ----------------

    private object AddToOutlook(JsonElement? p, bool forceIcs)
    {
        var title = (GetString(p, "title") ?? "").Trim();
        if (title.Length == 0) title = "New event";
        var details = GetString(p, "details") ?? "";
        var location = GetString(p, "location") ?? "";
        bool allDay = GetBool(p, "allDay");
        if (!DateTime.TryParse(GetString(p, "start"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var start))
            return new { ok = false, message = "Could not read the event start time" };
        if (!DateTime.TryParse(GetString(p, "end"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var end) || end <= start)
            end = allDay ? start.Date.AddDays(1) : start.AddHours(1);

        OnUi(() => { _hideLauncher(); return true; });

        if (!forceIcs && Type.GetTypeFromProgID("Outlook.Application") != null)
        {
            string? err = null;
            var t = new Thread(() =>
            {
                try
                {
                    var type = Type.GetTypeFromProgID("Outlook.Application")!;
                    dynamic app = Activator.CreateInstance(type)!;
                    dynamic item = app.CreateItem(1); // olAppointmentItem
                    item.Subject = title;
                    item.AllDayEvent = allDay;
                    item.Start = start;
                    item.End = end;
                    if (details.Length > 0) item.Body = details;
                    if (location.Length > 0) item.Location = location;
                    item.Display(false);
                }
                catch (Exception ex) { err = ex.Message; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(25));
            if (t.IsAlive)
                return new { ok = true, message = "Outlook is starting — the prefilled appointment will open shortly", method = "com" };
            if (err == null)
                return new { ok = true, message = "Opened a prefilled Outlook appointment — click Save & Close", method = "com" };
        }

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "nstart77-events");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"event-{DateTime.Now:yyyyMMdd-HHmmss}.ics");
            File.WriteAllText(path, BuildIcs(title, details, location, start, end, allDay), new UTF8Encoding(false));
            if (!ShellOpen(path)) return new { ok = false, message = "No app is registered to open .ics files" };
            Toast("Calendar event file opened", "Your calendar app (Outlook / Calendar) opened the event — click Save to add it.");
            return new { ok = true, message = "Opened .ics in your calendar app — click Save to add it", method = "ics", path };
        }
        catch (Exception ex)
        {
            return new { ok = false, message = "Could not create .ics: " + ex.Message };
        }
    }

    public static string BuildIcs(string title, string details, string location, DateTime start, DateTime end, bool allDay)
    {
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
        static string Utc(DateTime d) => d.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//nstart77//Launcher//EN\r\nMETHOD:PUBLISH\r\nBEGIN:VEVENT\r\n");
        sb.Append($"UID:{Guid.NewGuid():N}@nstart77\r\n");
        sb.Append($"DTSTAMP:{Utc(DateTime.Now)}\r\n");
        if (allDay)
        {
            sb.Append($"DTSTART;VALUE=DATE:{start:yyyyMMdd}\r\n");
            sb.Append($"DTEND;VALUE=DATE:{(end.Date > start.Date ? end.Date : start.Date.AddDays(1)):yyyyMMdd}\r\n");
        }
        else
        {
            sb.Append($"DTSTART:{Utc(start)}\r\n");
            sb.Append($"DTEND:{Utc(end)}\r\n");
        }
        sb.Append($"SUMMARY:{Esc(title)}\r\n");
        if (details.Length > 0) sb.Append($"DESCRIPTION:{Esc(details)}\r\n");
        if (location.Length > 0) sb.Append($"LOCATION:{Esc(location)}\r\n");
        sb.Append("END:VEVENT\r\nEND:VCALENDAR\r\n");
        return sb.ToString();
    }

    // ---------------- param helpers ----------------

    private static bool Has(JsonElement? p, string name) =>
        p.HasValue && p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty(name, out _);

    private static string? GetString(JsonElement? p, string name)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return null;
        return p.Value.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
    }

    private static bool GetBool(JsonElement? p, string name, bool def = false)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        if (!p.Value.TryGetProperty(name, out var el)) return def;
        return el.ValueKind == JsonValueKind.True || (el.ValueKind == JsonValueKind.String && el.GetString() == "true");
    }

    private static long GetLong(JsonElement? p, string name, long def = 0)
    {
        if (!p.HasValue || p.Value.ValueKind != JsonValueKind.Object) return def;
        if (!p.Value.TryGetProperty(name, out var el)) return def;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt64(out var v)) return v;
            if (el.TryGetDouble(out var d)) return (long)d;
        }
        return def;
    }
}
