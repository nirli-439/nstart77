using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using RaycastPersonal.Windows;
using Application = System.Windows.Application;
using WinMgmt = global::Windows.UI.Notifications.Management;
using WinNotif = global::Windows.UI.Notifications;

namespace RaycastPersonal.Services;

/// <summary>One Windows notification as Nova's chat shows it.</summary>
public sealed class ChatNotification
{
    public uint Id { get; init; }
    /// <summary>The sending app's AppUserModelID (used to open the app and for per-app mute / banner settings).</summary>
    public string AppId { get; init; } = "";
    public string AppName { get; init; } = "";
    /// <summary>First text line of the toast: usually the sender or subject.</summary>
    public string Title { get; init; } = "";
    /// <summary>The remaining text lines, joined with newlines.</summary>
    public string Body { get; init; } = "";
    public DateTime At { get; init; }
    public BitmapSource? Icon { get; set; }
    /// <summary>Seen in a bubble, or in the open chat panel.</summary>
    public bool Read { get; set; }
}

/// <summary>
/// Nova's notification chat: reads every Windows toast (UserNotificationListener) and shows it as a chat bubble
/// next to Nova instead of the Windows pop-up. Optionally hides the Windows banners themselves (per app, via the
/// documented ShowBanner value under HKCU\...\Notifications\Settings; the originals are saved and restored when the
/// option is turned off or nstart77 quits). Notifications stay in Windows' Notification Center as usual.
/// <para>NotificationChanged isn't available to unpackaged apps, so the listener is polled (cheap: ~1 call/s).</para>
/// </summary>
public sealed class NotificationChatService : IDisposable
{
    public const string EnabledKey = "notifChat";                 // default on
    public const string HideBannersKey = "notifChatHideBanners";  // default on
    public const string MutedKey = "notifChatMuted";              // JSON array of app ids: history only, no bubble
    public const string BannerBackupKey = "notifChatBannerBackup"; // JSON {appId: original ShowBanner or null}

    private const string NotifSettingsPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    private const int MaxHistory = 300;

    /// <summary>
    /// Apps whose Windows pop-up stays: system prompts and calls can have buttons a chat bubble can't press
    /// (Bluetooth pairing, incoming calls, alarms), so they keep their banner and also show in the chat.
    /// </summary>
    private static readonly string[] KeepBannerPrefixes =
    {
        "Windows.SystemToast.", "Microsoft.YourPhone", "Microsoft.WindowsAlarms", "Microsoft.Windows.Shell",
        "Microsoft.Windows.SecHealthUI", "Microsoft.SecHealthUI", "Microsoft.Windows.ParentalControls",
    };

    public static NotificationChatService? Current { get; set; }

    /// <summary>A new notification arrived (UI thread). The chat window decides whether to pop a bubble.</summary>
    public event Action? Changed;

    private readonly DatabaseService _db;
    private readonly Func<bool> _isQuiet;
    private readonly Func<System.Drawing.Rectangle?> _novaRect;
    private readonly Action<int> _setUnread;
    private readonly Action _nudgeNova;
    private readonly DispatcherTimer _poll;
    private readonly List<ChatNotification> _history = new();
    private readonly HashSet<uint> _known = new();
    private readonly Dictionary<string, BitmapSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _bannerChecked = new(StringComparer.OrdinalIgnoreCase);
    private WinMgmt.UserNotificationListener? _listener;
    private NovaChatWindow? _window;
    private bool _polling, _seeded, _started;
    private string _access = "unknown";
    private string _lastError = "";

    public NotificationChatService(DatabaseService db, Func<bool> isQuiet, Func<System.Drawing.Rectangle?> novaRect,
        Action<int> setUnread, Action nudgeNova)
    {
        _db = db;
        _isQuiet = isQuiet;
        _novaRect = novaRect;
        _setUnread = setUnread;
        _nudgeNova = nudgeNova;
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1000) };
        _poll.Tick += async (_, _) => await PollAsync();
    }

    public bool IsEnabled => (_db.GetSetting(EnabledKey) ?? "true") != "false";
    public bool HideBanners => (_db.GetSetting(HideBannersKey) ?? "true") != "false";
    public IReadOnlyList<ChatNotification> History => _history;
    public int UnreadCount => _history.Count(n => !n.Read);

    /// <summary>Starts (or stops) watching to match the settings. Call on the UI thread; safe to call again after a settings change.</summary>
    public void Apply() => OnUi(async () =>
    {
        if (!IsEnabled)
        {
            _poll.Stop();
            RestoreBanners();
            _window?.HideAll();
            _setUnread(0);
            _started = false;
            return;
        }
        if (!await EnsureAccessAsync()) return;
        if (HideBanners) HideAllBanners(); else RestoreBanners();
        if (!_started)
        {
            _started = true;
            _poll.Start();
            await PollAsync();
        }
        PushUnread();
    });

    private async Task<bool> EnsureAccessAsync()
    {
        try
        {
            _listener ??= WinMgmt.UserNotificationListener.Current;
            var status = _listener.GetAccessStatus();
            if (status == WinMgmt.UserNotificationListenerAccessStatus.Unspecified)
                status = await _listener.RequestAccessAsync();
            _access = status.ToString();
            return status == WinMgmt.UserNotificationListenerAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            _access = "unavailable";
            _lastError = ex.Message;
            return false;
        }
    }

    // ---------- Polling ----------

    private async Task PollAsync()
    {
        if (_polling || _listener == null || !IsEnabled) return;
        _polling = true;
        try
        {
            var list = await _listener.GetNotificationsAsync(WinNotif.NotificationKinds.Toast);
            var fresh = new List<ChatNotification>();
            foreach (var un in list)
            {
                if (!_known.Add(un.Id)) continue;
                var item = await ConvertAsync(un);
                if (item == null) continue;
                // Notifications already in Notification Center when we start are history, not news.
                item.Read = !_seeded;
                fresh.Add(item);
            }
            if (fresh.Count > 0)
            {
                foreach (var n in fresh.OrderBy(n => n.At)) _history.Add(n);
                _history.Sort((a, b) => a.At.CompareTo(b.At));
                while (_history.Count > MaxHistory) _history.RemoveAt(0);
                if (_seeded) Deliver(fresh.OrderBy(n => n.At).ToList());
                Changed?.Invoke();
                PushUnread();
            }
            _seeded = true;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        finally
        {
            _polling = false;
        }
    }

    private async Task<ChatNotification?> ConvertAsync(WinNotif.UserNotification un)
    {
        try
        {
            string appId = "", appName = "";
            try
            {
                appId = un.AppInfo?.AppUserModelId ?? "";
                appName = un.AppInfo?.DisplayInfo?.DisplayName ?? "";
            }
            catch { }
            if (appId.Contains("nstart77", StringComparison.OrdinalIgnoreCase)) return null;

            var binding = un.Notification?.Visual?.GetBinding(WinNotif.KnownNotificationBindings.ToastGeneric);
            var lines = binding?.GetTextElements().Select(t => (t.Text ?? "").Trim()).Where(t => t.Length > 0).ToList() ?? new();
            if (lines.Count == 0) return null;
            if (string.IsNullOrWhiteSpace(appName)) appName = FallbackAppName(appId);

            var item = new ChatNotification
            {
                Id = un.Id,
                AppId = appId,
                AppName = appName,
                Title = lines[0],
                Body = string.Join("\n", lines.Skip(1)),
                At = un.CreationTime.LocalDateTime,
                Icon = await GetIconAsync(un, appId),
            };
            if (HideBanners) HideBannerFor(appId);
            return item;
        }
        catch
        {
            return null;
        }
    }

    private static string FallbackAppName(string appId)
    {
        if (string.IsNullOrEmpty(appId)) return "Notification";
        var s = appId;
        var bang = s.LastIndexOf('!');
        if (bang > 0) s = s[..bang];
        s = s.Split('\\', '/').Last();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        var underscore = s.IndexOf('_');
        if (underscore > 0) s = s[..underscore];
        var dot = s.LastIndexOf('.');
        if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : "Notification";
    }

    private async Task<BitmapSource?> GetIconAsync(WinNotif.UserNotification un, string appId)
    {
        if (_icons.TryGetValue(appId, out var cached)) return cached;
        BitmapSource? bmp = null;
        try
        {
            var logo = un.AppInfo?.DisplayInfo?.GetLogo(new global::Windows.Foundation.Size(64, 64));
            if (logo != null)
            {
                using var ras = await logo.OpenReadAsync();
                using var s = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                ms.Position = 0;
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 64;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                bmp = img;
            }
        }
        catch { }
        _icons[appId] = bmp;
        return bmp;
    }

    // ---------- Showing ----------

    private void Deliver(List<ChatNotification> items)
    {
        var muted = LoadMuted();
        var show = items.Where(n => !muted.Contains(n.AppId)).ToList();
        foreach (var n in items.Where(n => muted.Contains(n.AppId))) n.Read = true;
        if (show.Count == 0) return;
        if (_isQuiet()) return; // fullscreen / presentation / busy: they wait behind Nova's badge
        _window ??= CreateWindow();
        foreach (var n in show)
        {
            n.Read = true;
            _window.AddBubble(n);
        }
        _nudgeNova();
    }

    private NovaChatWindow CreateWindow()
    {
        var w = new NovaChatWindow(_novaRect);
        w.OpenRequested += Open;
        w.DismissRequested += Dismiss;
        w.MuteRequested += Mute;
        w.ClearAllRequested += ClearAll;
        w.HistoryOpened += () => { foreach (var n in _history) n.Read = true; PushUnread(); };
        return w;
    }

    /// <summary>Opens the chat panel with the recent notifications (Nova's badge, menu, root search).</summary>
    public void ShowHistory() => OnUi(() =>
    {
        if (!IsEnabled) return;
        _window ??= CreateWindow();
        _window.ShowHistory(_history);
    });

    public void ToggleHistory() => OnUi(() =>
    {
        _window ??= CreateWindow();
        if (_window.IsHistoryOpen) _window.HideHistory();
        else ShowHistory();
    });

    /// <summary>A sample bubble (Settings → Preview).</summary>
    public void Preview() => OnUi(() =>
    {
        _window ??= CreateWindow();
        var name = TipsAssistantService.Current?.Personality.UserName;
        _window.AddBubble(new ChatNotification
        {
            Id = 0,
            AppId = "",
            AppName = "Nova",
            Title = "Dana",
            Body = string.IsNullOrWhiteSpace(name) ? "Are we still on for lunch at 13:00?" : $"Hey {name}, are we still on for lunch at 13:00?",
            At = DateTime.Now,
            Read = true,
        });
        _nudgeNova();
    });

    public void Open(ChatNotification n)
    {
        n.Read = true;
        PushUnread();
        _window?.RemoveBubble(n);
        if (string.IsNullOrEmpty(n.AppId)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{n.AppId}") { UseShellExecute = true });
        }
        catch { }
    }

    public void Dismiss(ChatNotification n)
    {
        _history.Remove(n);
        _window?.RemoveBubble(n);
        try { if (n.Id != 0) _listener?.RemoveNotification(n.Id); } catch { }
        Changed?.Invoke();
        PushUnread();
    }

    public void ClearAll()
    {
        foreach (var n in _history.ToList())
            try { if (n.Id != 0) _listener?.RemoveNotification(n.Id); } catch { }
        _history.Clear();
        _window?.HideAll();
        Changed?.Invoke();
        PushUnread();
    }

    public void Mute(ChatNotification n)
    {
        if (string.IsNullOrEmpty(n.AppId)) return;
        var muted = LoadMuted();
        if (!muted.Add(n.AppId)) return;
        _db.SetSetting(MutedKey, JsonSerializer.Serialize(muted.ToList()));
        _window?.RemoveBubblesFrom(n.AppId);
    }

    public void Unmute(string appId)
    {
        var muted = LoadMuted();
        if (!muted.Remove(appId)) return;
        _db.SetSetting(MutedKey, JsonSerializer.Serialize(muted.ToList()));
    }

    private HashSet<string> LoadMuted()
    {
        try
        {
            var raw = _db.GetSetting(MutedKey);
            if (!string.IsNullOrWhiteSpace(raw))
                return new HashSet<string>(JsonSerializer.Deserialize<List<string>>(raw) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private void PushUnread() => _setUnread(IsEnabled ? UnreadCount : 0);

    public ChatNotification? Find(uint id) => _history.FirstOrDefault(n => n.Id == id);

    public object GetStatus()
    {
        var muted = LoadMuted();
        return new
        {
            enabled = IsEnabled,
            hideBanners = HideBanners,
            access = _access,
            running = _poll.IsEnabled,
            count = _history.Count,
            unread = UnreadCount,
            lastError = _lastError,
            muted = muted.Select(id => new
            {
                appId = id,
                name = _history.LastOrDefault(n => string.Equals(n.AppId, id, StringComparison.OrdinalIgnoreCase))?.AppName ?? FallbackAppName(id),
            }).ToList(),
        };
    }

    /// <summary>Recent notifications for root search (newest first).</summary>
    public object List(int limit) => _history.AsEnumerable().Reverse().Take(Math.Clamp(limit, 1, MaxHistory)).Select(n => new
    {
        id = n.Id,
        appId = n.AppId,
        app = n.AppName,
        title = n.Title,
        body = n.Body,
        at = n.At.ToString("o"),
        read = n.Read,
    }).ToList();

    // ---------- Windows banners ----------

    private static bool KeepsBanner(string appId) =>
        string.IsNullOrEmpty(appId) || KeepBannerPrefixes.Any(p => appId.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private Dictionary<string, int?> LoadBackup()
    {
        try
        {
            var raw = _db.GetSetting(BannerBackupKey);
            if (!string.IsNullOrWhiteSpace(raw))
                return JsonSerializer.Deserialize<Dictionary<string, int?>>(raw) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveBackup(Dictionary<string, int?> backup) =>
        _db.SetSetting(BannerBackupKey, backup.Count == 0 ? "" : JsonSerializer.Serialize(backup));

    /// <summary>Turns off the Windows pop-up for every app Windows knows (notifications still reach the chat and Notification Center).</summary>
    private void HideAllBanners()
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(NotifSettingsPath, writable: false);
            if (root == null) return;
            var backup = LoadBackup();
            var changed = false;
            foreach (var appId in root.GetSubKeyNames())
                changed |= HideBannerCore(appId, backup);
            if (changed) SaveBackup(backup);
        }
        catch (Exception ex) { _lastError = ex.Message; }
    }

    private void HideBannerFor(string appId)
    {
        if (!_bannerChecked.Add(appId)) return;
        var backup = LoadBackup();
        if (HideBannerCore(appId, backup)) SaveBackup(backup);
    }

    private static bool HideBannerCore(string appId, Dictionary<string, int?> backup)
    {
        if (KeepsBanner(appId) || backup.ContainsKey(appId)) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"{NotifSettingsPath}\{appId}", writable: true);
            if (key == null) return false;
            var current = key.GetValue("ShowBanner") is int v ? v : (int?)null;
            if (current == 0) return false; // the user already turned it off themselves: leave it alone
            backup[appId] = current;
            key.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Puts every banner setting we changed back the way it was.</summary>
    public void RestoreBanners()
    {
        var backup = LoadBackup();
        if (backup.Count == 0) return;
        foreach (var (appId, original) in backup)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey($@"{NotifSettingsPath}\{appId}", writable: true);
                if (key == null) continue;
                if (original is int v) key.SetValue("ShowBanner", v, RegistryValueKind.DWord);
                else key.DeleteValue("ShowBanner", throwOnMissingValue: false);
            }
            catch { }
        }
        SaveBackup(new());
        _bannerChecked.Clear();
    }

    public void Dispose()
    {
        _poll.Stop();
        // Windows pop-ups come back while nstart77 isn't running; they're hidden again on the next start.
        RestoreBanners();
        try { _window?.Close(); } catch { }
    }

    private static void OnUi(Action action)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        if (d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }

    private static void OnUi(Func<Task> action) => OnUi(() => { _ = action(); });
}
