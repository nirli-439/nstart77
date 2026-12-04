using Microsoft.Web.WebView2.Core;
using RaycastPersonal.Models;
using RaycastPersonal.Windows;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class DesktopWidgetRecord
{
    public string Id { get; set; } = "";
    /// <summary>"note" (sticky note bound to a Floating Notes note) or "tasks".</summary>
    public string Kind { get; set; } = "note";
    public long NoteId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public string Color { get; set; } = "yellow";
    public bool Visible { get; set; } = true;
}

/// <summary>
/// Owns desktop widget windows (sticky notes + tasks). Widget layout is persisted in the
/// "desktopWidgets" setting; widgets are re-opened on startup when "desktopWidgetsRestore" != "false".
/// All public members must be called on the UI thread (except List/Get).
/// </summary>
public sealed class DesktopWidgetManager
{
    private const string SettingKey = "desktopWidgets";
    private static readonly string[] NoteColors = { "yellow", "pink", "blue", "green", "purple" };
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    private readonly DatabaseService _db;
    private readonly CoreWebView2Environment _env;
    private readonly BridgeDispatcher _dispatcher;
    private readonly object _lock = new();
    private List<DesktopWidgetRecord> _records;
    private readonly Dictionary<string, DesktopWidgetWindow> _windows = new();

    public DesktopWidgetManager(DatabaseService db, CoreWebView2Environment env, BridgeDispatcher dispatcher)
    {
        _db = db;
        _env = env;
        _dispatcher = dispatcher;
        _records = Load();
    }

    private List<DesktopWidgetRecord> Load()
    {
        try
        {
            var raw = _db.GetSetting(SettingKey);
            if (!string.IsNullOrWhiteSpace(raw))
                return JsonSerializer.Deserialize<List<DesktopWidgetRecord>>(raw, JsonOpts) ?? new();
        }
        catch { }
        return new();
    }

    private void Save()
    {
        string json;
        lock (_lock) json = JsonSerializer.Serialize(_records, JsonOpts);
        _db.SetSetting(SettingKey, json);
    }

    public List<DesktopWidgetRecord> List()
    {
        lock (_lock) return _records.Select(r => r).ToList();
    }

    public DesktopWidgetRecord? Get(string wid)
    {
        lock (_lock) return _records.FirstOrDefault(r => r.Id == wid);
    }

    /// <summary>Call once after the main windows exist.</summary>
    public void RestoreOnStartup()
    {
        if ((_db.GetSetting("desktopWidgetsRestore") ?? "true") == "false") return;
        List<DesktopWidgetRecord> visible;
        lock (_lock) visible = _records.Where(r => r.Visible).ToList();
        var notes = _db.GetNotes().Select(n => n.Id).ToHashSet();
        foreach (var r in visible)
        {
            if (r.Kind == "note" && !notes.Contains(r.NoteId)) continue;
            Open(r);
        }
    }

    private static System.Windows.Rect WorkArea() => System.Windows.SystemParameters.WorkArea;

    public string NewStickyNote(long existingNoteId = 0)
    {
        long noteId = existingNoteId;
        if (noteId <= 0 || !_db.GetNotes().Any(n => n.Id == noteId))
        {
            var created = _db.UpsertNote(new NoteDto { Title = "Sticky Note", Content = "", Pinned = false });
            noteId = created.Id;
        }
        var wa = WorkArea();
        int count;
        lock (_lock) count = _records.Count(r => r.Kind == "note");
        var rec = new DesktopWidgetRecord
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            Kind = "note",
            NoteId = noteId,
            W = 260,
            H = 240,
            X = wa.Left + 60 + (count % 8) * 32,
            Y = wa.Top + 60 + (count % 8) * 32,
            Color = NoteColors[count % NoteColors.Length],
            Visible = true,
        };
        lock (_lock) _records.Add(rec);
        Save();
        Open(rec);
        return rec.Id;
    }

    public void ShowTasks()
    {
        DesktopWidgetRecord? rec;
        lock (_lock) rec = _records.FirstOrDefault(r => r.Kind == "tasks");
        if (rec == null)
        {
            var wa = WorkArea();
            rec = new DesktopWidgetRecord
            {
                Id = "tasks",
                Kind = "tasks",
                W = 300,
                H = 380,
                X = wa.Right - 300 - 28,
                Y = wa.Top + 28,
                Color = "dark",
            };
            lock (_lock) _records.Add(rec);
        }
        rec.Visible = true;
        Save();
        Open(rec);
    }

    public int HideAll()
    {
        int n = 0;
        lock (_lock)
        {
            foreach (var r in _records)
                if (r.Visible) { r.Visible = false; n++; }
        }
        foreach (var w in _windows.Values.ToList())
            w.CloseForReal();
        _windows.Clear();
        Save();
        return n;
    }

    public int ShowAll()
    {
        List<DesktopWidgetRecord> all;
        lock (_lock)
        {
            foreach (var r in _records) r.Visible = true;
            all = _records.ToList();
        }
        Save();
        var notes = _db.GetNotes().Select(n => n.Id).ToHashSet();
        int n = 0;
        foreach (var r in all)
        {
            if (r.Kind == "note" && !notes.Contains(r.NoteId)) continue;
            Open(r);
            n++;
        }
        return n;
    }

    /// <summary>Removes a widget (the underlying note is kept in Floating Notes).</summary>
    public void Close(string wid)
    {
        DesktopWidgetRecord? rec;
        lock (_lock)
        {
            rec = _records.FirstOrDefault(r => r.Id == wid);
            if (rec == null) return;
            if (rec.Kind == "tasks") rec.Visible = false; // keep tasks widget position for next time
            else _records.Remove(rec);
        }
        Save();
        if (_windows.Remove(wid, out var w)) w.CloseForReal();
    }

    public void SetColor(string wid, string color)
    {
        DesktopWidgetRecord? rec;
        lock (_lock) rec = _records.FirstOrDefault(r => r.Id == wid);
        if (rec == null) return;
        rec.Color = color;
        Save();
        if (_windows.TryGetValue(wid, out var w)) w.ApplyColor(color);
    }

    public void StartDrag(string wid, bool resize)
    {
        if (_windows.TryGetValue(wid, out var w)) w.BeginNativeDrag(resize);
    }

    internal void UpdateBounds(string wid, double x, double y, double w, double h)
    {
        lock (_lock)
        {
            var rec = _records.FirstOrDefault(r => r.Id == wid);
            if (rec == null) return;
            rec.X = x; rec.Y = y; rec.W = w; rec.H = h;
        }
        Save();
    }

    private void Open(DesktopWidgetRecord rec)
    {
        if (_windows.TryGetValue(rec.Id, out var existing))
        {
            existing.Show();
            existing.SendToBottom();
            return;
        }
        var win = new DesktopWidgetWindow(this, rec, _db, _env, _dispatcher);
        _windows[rec.Id] = win;
        win.Show();
    }

    public void Broadcast(string name, object? payload)
    {
        foreach (var w in _windows.Values) w.SendEvent(name, payload);
    }

    public void CloseAllForShutdown()
    {
        foreach (var w in _windows.Values.ToList()) w.CloseForReal();
        _windows.Clear();
    }
}
