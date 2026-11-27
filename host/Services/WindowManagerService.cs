using RaycastPersonal.Models;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace RaycastPersonal.Services;

public sealed class WindowManagerService
{
    private readonly DatabaseService _db;
    private readonly Dictionary<nint, Win32Native.RECT> _restoreRects = new();
    private readonly ConcurrentDictionary<string, string?> _windowIconCache = new(StringComparer.OrdinalIgnoreCase);

    public nint LastTargetWindow { get; private set; }

    public WindowManagerService(DatabaseService db)
    {
        _db = db;
    }

    public void CaptureForegroundWindow(params nint[] ownHandles)
    {
        var fg = Win32Native.GetForegroundWindow();
        if (fg == 0 || ownHandles.Contains(fg)) return;
        if (Win32Native.IsWindow(fg))
        {
            LastTargetWindow = fg;
        }
    }

    public string? GetLastTargetProcessName()
    {
        if (LastTargetWindow == 0 || !Win32Native.IsWindow(LastTargetWindow)) return null;
        try
        {
            Win32Native.GetWindowThreadProcessId(LastTargetWindow, out uint pid);
            if (pid == 0) return null;
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    public bool ExecuteLayout(string layoutId, nint? overrideTarget = null)
    {
        var hwnd = overrideTarget ?? LastTargetWindow;
        if (hwnd == 0 || !Win32Native.IsWindow(hwnd))
        {
            hwnd = Win32Native.GetForegroundWindow();
        }
        if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return false;

        int gap = int.TryParse(_db.GetSetting("windowGap"), out var g) ? Math.Clamp(g, 0, 32) : 8;
        double almostRatio = double.TryParse(_db.GetSetting("almostMaximizeRatio"), System.Globalization.CultureInfo.InvariantCulture, out var r)
            ? Math.Clamp(r, 0.5, 0.98)
            : 0.9;

        var monitors = GetMonitors();
        if (monitors.Count == 0) return false;

        var curMonitor = Win32Native.MonitorFromWindow(hwnd, Win32Native.MONITOR_DEFAULTTONEAREST);
        var monIndex = monitors.FindIndex(m => m.Handle == curMonitor);
        if (monIndex < 0) monIndex = 0;

        if (layoutId == "restore")
        {
            if (_restoreRects.TryGetValue(hwnd, out var prev))
            {
                if (Win32Native.IsIconic(hwnd)) Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);
                Win32Native.SetWindowPos(hwnd, 0, prev.Left, prev.Top, prev.Width, prev.Height, Win32Native.SWP_NOZORDER);
                Win32Native.ForceForeground(hwnd);
                return true;
            }
            Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);
            return true;
        }

        if (layoutId == "maximize")
        {
            SaveRestoreRect(hwnd);
            Win32Native.ShowWindow(hwnd, Win32Native.SW_SHOWMAXIMIZED);
            Win32Native.ForceForeground(hwnd);
            return true;
        }

        if (layoutId == "toggle-fullscreen")
        {
            var wp = new Win32Native.WINDOWPLACEMENT { length = Marshal.SizeOf<Win32Native.WINDOWPLACEMENT>() };
            if (Win32Native.GetWindowPlacement(hwnd, ref wp) && wp.showCmd == Win32Native.SW_SHOWMAXIMIZED)
            {
                Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);
            }
            else
            {
                SaveRestoreRect(hwnd);
                Win32Native.ShowWindow(hwnd, Win32Native.SW_SHOWMAXIMIZED);
            }
            Win32Native.ForceForeground(hwnd);
            return true;
        }

        if (layoutId == "layout-development")
        {
            var workDev = monitors[monIndex].Work;
            var usableDev = new Win32Native.RECT
            {
                Left = workDev.Left + gap,
                Top = workDev.Top + gap,
                Right = workDev.Right - gap,
                Bottom = workDev.Bottom - gap
            };
            var secondary = ListOpenWindows().FirstOrDefault(w => w.Hwnd != hwnd);
            if (secondary.Hwnd != 0)
            {
                SaveRestoreRect(secondary.Hwnd);
                ApplyVisibleRect(secondary.Hwnd, Third(usableDev, 2, 1, gap));
            }
            SaveRestoreRect(hwnd);
            ApplyVisibleRect(hwnd, Third(usableDev, 0, 2, gap));
            return true;
        }

        if (layoutId is "next-display" or "previous-display")
        {
            if (monitors.Count <= 1) return false;
            int nextIdx = layoutId == "next-display"
                ? (monIndex + 1) % monitors.Count
                : (monIndex - 1 + monitors.Count) % monitors.Count;

            var srcWork = monitors[monIndex].Work;
            var dstWork = monitors[nextIdx].Work;
            var cur = GetVisibleWindowRect(hwnd);

            double relX = srcWork.Width > 0 ? (double)(cur.Left - srcWork.Left) / srcWork.Width : 0;
            double relY = srcWork.Height > 0 ? (double)(cur.Top - srcWork.Top) / srcWork.Height : 0;
            double relW = srcWork.Width > 0 ? (double)cur.Width / srcWork.Width : 0.7;
            double relH = srcWork.Height > 0 ? (double)cur.Height / srcWork.Height : 0.7;

            int nx = dstWork.Left + (int)Math.Round(relX * dstWork.Width);
            int ny = dstWork.Top + (int)Math.Round(relY * dstWork.Height);
            int nw = Math.Clamp((int)Math.Round(relW * dstWork.Width), 320, dstWork.Width);
            int nh = Math.Clamp((int)Math.Round(relH * dstWork.Height), 240, dstWork.Height);

            ApplyVisibleRect(hwnd, new Win32Native.RECT { Left = nx, Top = ny, Right = nx + nw, Bottom = ny + nh });
            return true;
        }

        var work = monitors[monIndex].Work;
        var usable = new Win32Native.RECT
        {
            Left = work.Left + gap,
            Top = work.Top + gap,
            Right = work.Right - gap,
            Bottom = work.Bottom - gap
        };

        if (layoutId is "make-larger" or "make-smaller")
        {
            SaveRestoreRect(hwnd);
            var cur = GetVisibleWindowRect(hwnd);
            int stepX = Math.Max(40, usable.Width / 16);
            int stepY = Math.Max(30, usable.Height / 16);
            int dir = layoutId == "make-larger" ? 1 : -1;

            int newW = Math.Clamp(cur.Width + dir * stepX * 2, 320, usable.Width);
            int newH = Math.Clamp(cur.Height + dir * stepY * 2, 220, usable.Height);
            int cx = cur.Left + cur.Width / 2;
            int cy = cur.Top + cur.Height / 2;
            int newL = Math.Clamp(cx - newW / 2, usable.Left, usable.Right - newW);
            int newT = Math.Clamp(cy - newH / 2, usable.Top, usable.Bottom - newH);

            ApplyVisibleRect(hwnd, new Win32Native.RECT { Left = newL, Top = newT, Right = newL + newW, Bottom = newT + newH });
            return true;
        }

        Win32Native.RECT target = layoutId switch
        {
            "left-half" => Half(usable, 0, gap),
            "right-half" => Half(usable, 1, gap),
            "top-half" => VHalf(usable, 0, gap),
            "bottom-half" => VHalf(usable, 1, gap),
            "center-half" => Centered(usable, 0.5, 1.0),
            "almost-maximize" => Centered(usable, almostRatio, almostRatio),
            "center" => Centered(usable, 0.65, 0.72),
            "center-two-thirds" => Centered(usable, 2.0 / 3.0, 1.0),
            "first-third" => Third(usable, 0, 1, gap),
            "center-third" => Third(usable, 1, 1, gap),
            "last-third" => Third(usable, 2, 1, gap),
            "first-two-thirds" => Third(usable, 0, 2, gap),
            "last-two-thirds" => Third(usable, 1, 2, gap),
            "top-left-quarter" => Quarter(usable, 0, 0, gap),
            "top-right-quarter" => Quarter(usable, 1, 0, gap),
            "bottom-left-quarter" => Quarter(usable, 0, 1, gap),
            "bottom-right-quarter" => Quarter(usable, 1, 1, gap),
            "maximize-height" => MaximizeAxis(hwnd, usable, vertical: true),
            "maximize-width" => MaximizeAxis(hwnd, usable, vertical: false),
            _ => usable
        };

        SaveRestoreRect(hwnd);
        ApplyVisibleRect(hwnd, target);
        return true;
    }

    private sealed record RawWindowEntry(nint Hwnd, uint Pid, string Title, long ExStyle, bool IsMinimized);

    private static readonly HashSet<string> ShellNoiseTitles = new(StringComparer.Ordinal)
    {
        "Program Manager",
        "Windows Input Experience",
        "Microsoft Text Input Application",
        "PopupHost"
    };

    public List<OpenWindowDto> ListOpenWindowsDetailed(AppScannerService apps, params nint[] ownHandles)
    {
        var rawWindows = new List<RawWindowEntry>();
        uint selfPid = (uint)Environment.ProcessId;

        Win32Native.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (hwnd == 0 || ownHandles.Contains(hwnd)) return true;
                if (!Win32Native.IsWindowVisible(hwnd)) return true;

                // Skip cloaked UWP background windows (Settings/SearchHost/suspended Store frames)
                if (Win32Native.DwmGetWindowAttributeInt(hwnd, Win32Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                var exStyle = Win32Native.GetWindowExStyle(hwnd).ToInt64();
                if ((exStyle & (long)Win32Native.WS_EX_TOOLWINDOW) != 0)
                    return true;

                if ((exStyle & (long)Win32Native.WS_EX_APPWINDOW) == 0)
                {
                    if (Win32Native.GetWindow(hwnd, Win32Native.GW_OWNER) != 0)
                        return true;
                    if ((exStyle & (long)Win32Native.WS_EX_NOACTIVATE) != 0)
                        return true;
                }

                int len = Win32Native.GetWindowTextLength(hwnd);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                Win32Native.GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString().Trim();
                if (string.IsNullOrEmpty(title) || ShellNoiseTitles.Contains(title)) return true;

                Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == 0 || pid == selfPid) return true;

                rawWindows.Add(new RawWindowEntry(hwnd, pid, title, exStyle, Win32Native.IsIconic(hwnd)));
            }
            catch { }
            return true;
        }, 0);

        var result = new List<OpenWindowDto>(rawWindows.Count);
        var knownApps = apps.GetApps(false);

        foreach (var raw in rawWindows)
        {
            string procName = "";
            string? exePath = null;
            double memMb = 0;
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)raw.Pid);
                procName = p.ProcessName;
                memMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1);
                try { exePath = p.MainModule?.FileName; } catch { }
            }
            catch { }

            if (procName.Equals("nstart77", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("RaycastPersonal", StringComparison.OrdinalIgnoreCase)) continue;

            string? iconUrl = null;
            bool isAppFrameHost = procName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);
            string cacheKey = !string.IsNullOrWhiteSpace(exePath) && !isAppFrameHost
                ? exePath
                : (isAppFrameHost ? $"uwp:{raw.Title}" : $"proc:{procName}");

            if (!_windowIconCache.TryGetValue(cacheKey, out iconUrl))
            {
                var matched = knownApps.FirstOrDefault(a =>
                    (!string.IsNullOrEmpty(procName) && !isAppFrameHost && (
                        a.Name.Equals(procName, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(a.Path) && System.IO.Path.GetFileNameWithoutExtension(a.Path).Equals(procName, StringComparison.OrdinalIgnoreCase)))) ||
                    a.Name.Equals(raw.Title, StringComparison.OrdinalIgnoreCase));
                iconUrl = matched?.IconUrl;

                if (iconUrl == null && !string.IsNullOrWhiteSpace(exePath) && !isAppFrameHost)
                {
                    try
                    {
                        iconUrl = apps.GetOrExtractIconForExecutable(exePath, procName);
                    }
                    catch { }
                }

                _windowIconCache[cacheKey] = iconUrl;
            }

            result.Add(new OpenWindowDto
            {
                Hwnd = raw.Hwnd.ToInt64(),
                Pid = (int)raw.Pid,
                Title = raw.Title,
                ProcessName = procName,
                ExecutablePath = exePath,
                IconUrl = iconUrl,
                IsMinimized = raw.IsMinimized,
                IsTopmost = (raw.ExStyle & (long)Win32Native.WS_EX_TOPMOST) != 0,
                MemoryMb = memMb
            });
        }

        return result;
    }

    public bool CloseWindow(nint hwnd)
    {
        try
        {
            if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return false;
            return Win32Native.PostMessage(hwnd, Win32Native.WM_CLOSE, 0, 0);
        }
        catch
        {
            return false;
        }
    }

    public bool MinimizeWindow(nint hwnd)
    {
        try
        {
            if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return false;
            return Win32Native.ShowWindow(hwnd, Win32Native.SW_MINIMIZE);
        }
        catch
        {
            return false;
        }
    }

    public bool ToggleAlwaysOnTop(nint hwnd)
    {
        try
        {
            if (hwnd == 0 || !Win32Native.IsWindow(hwnd)) return false;
            var exStyle = Win32Native.GetWindowExStyle(hwnd).ToInt64();
            bool currentlyTop = (exStyle & (long)Win32Native.WS_EX_TOPMOST) != 0;
            var insertAfter = currentlyTop ? Win32Native.HWND_NOTOPMOST : Win32Native.HWND_TOPMOST;
            Win32Native.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE);
            return !currentlyTop;
        }
        catch
        {
            return false;
        }
    }

    public List<(nint Hwnd, string Title, string ProcessName)> ListOpenWindows()
    {
        var result = new List<(nint, string, string)>();
        Win32Native.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!Win32Native.IsWindowVisible(hwnd)) return true;
                int len = Win32Native.GetWindowTextLength(hwnd);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                Win32Native.GetWindowText(hwnd, sb, sb.Capacity);
                var title = sb.ToString();
                if (string.IsNullOrWhiteSpace(title) || title == "Program Manager") return true;

                Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
                string procName = "";
                try
                {
                    using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                    procName = p.ProcessName;
                }
                catch { }

                if (procName.Equals("nstart77", StringComparison.OrdinalIgnoreCase) ||
                    procName.Equals("RaycastPersonal", StringComparison.OrdinalIgnoreCase)) return true;
                result.Add((hwnd, title, procName));
            }
            catch { }
            return true;
        }, 0);
        return result;
    }

    private void SaveRestoreRect(nint hwnd)
    {
        if (!_restoreRects.ContainsKey(hwnd) && Win32Native.GetWindowRect(hwnd, out var r))
            _restoreRects[hwnd] = r;
    }

    private static Win32Native.RECT GetVisibleWindowRect(nint hwnd)
    {
        if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var frame, Marshal.SizeOf<Win32Native.RECT>()) == 0)
            return frame;
        Win32Native.GetWindowRect(hwnd, out var r);
        return r;
    }

    private static void ApplyVisibleRect(nint hwnd, Win32Native.RECT desiredVisible)
    {
        Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);

        // Compensate for invisible Windows 10/11 DWM resize borders so windows snap flush
        int padLeft = 0, padTop = 0, padRight = 0, padBottom = 0;
        if (Win32Native.GetWindowRect(hwnd, out var winRect) &&
            Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var extRect, Marshal.SizeOf<Win32Native.RECT>()) == 0)
        {
            padLeft = extRect.Left - winRect.Left;
            padTop = extRect.Top - winRect.Top;
            padRight = winRect.Right - extRect.Right;
            padBottom = winRect.Bottom - extRect.Bottom;
        }

        int x = desiredVisible.Left - padLeft;
        int y = desiredVisible.Top - padTop;
        int w = desiredVisible.Width + padLeft + padRight;
        int h = desiredVisible.Height + padTop + padBottom;

        Win32Native.SetWindowPos(hwnd, 0, x, y, w, h, Win32Native.SWP_NOZORDER);
        Win32Native.ForceForeground(hwnd);
    }

    private static Win32Native.RECT Half(Win32Native.RECT u, int col, int gap)
    {
        int w = (u.Width - gap) / 2;
        int x = col == 0 ? u.Left : u.Left + w + gap;
        return new Win32Native.RECT { Left = x, Top = u.Top, Right = x + w, Bottom = u.Bottom };
    }

    private static Win32Native.RECT VHalf(Win32Native.RECT u, int row, int gap)
    {
        int h = (u.Height - gap) / 2;
        int y = row == 0 ? u.Top : u.Top + h + gap;
        return new Win32Native.RECT { Left = u.Left, Top = y, Right = u.Right, Bottom = y + h };
    }

    private static Win32Native.RECT Third(Win32Native.RECT u, int startCol, int span, int gap)
    {
        double unitW = (u.Width - gap * 2) / 3.0;
        int x = u.Left + (int)Math.Round(startCol * (unitW + gap));
        int w = (int)Math.Round(span * unitW + (span - 1) * gap);
        return new Win32Native.RECT { Left = x, Top = u.Top, Right = x + w, Bottom = u.Bottom };
    }

    private static Win32Native.RECT Quarter(Win32Native.RECT u, int col, int row, int gap)
    {
        int w = (u.Width - gap) / 2;
        int h = (u.Height - gap) / 2;
        int x = col == 0 ? u.Left : u.Left + w + gap;
        int y = row == 0 ? u.Top : u.Top + h + gap;
        return new Win32Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    private static Win32Native.RECT Centered(Win32Native.RECT u, double wFrac, double hFrac)
    {
        int w = (int)Math.Round(u.Width * wFrac);
        int h = (int)Math.Round(u.Height * hFrac);
        int x = u.Left + (u.Width - w) / 2;
        int y = u.Top + (u.Height - h) / 2;
        return new Win32Native.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    private static Win32Native.RECT MaximizeAxis(nint hwnd, Win32Native.RECT u, bool vertical)
    {
        var cur = GetVisibleWindowRect(hwnd);
        return vertical
            ? new Win32Native.RECT { Left = cur.Left, Top = u.Top, Right = cur.Right, Bottom = u.Bottom }
            : new Win32Native.RECT { Left = u.Left, Top = cur.Top, Right = u.Right, Bottom = cur.Bottom };
    }

    private static List<(nint Handle, Win32Native.RECT Bounds, Win32Native.RECT Work)> GetMonitors()
    {
        var list = new List<(nint, Win32Native.RECT, Win32Native.RECT)>();
        Win32Native.EnumDisplayMonitors(0, 0, (nint hMon, nint _, ref Win32Native.RECT _, nint _) =>
        {
            var mi = new Win32Native.MONITORINFO { cbSize = Marshal.SizeOf<Win32Native.MONITORINFO>() };
            if (Win32Native.GetMonitorInfo(hMon, ref mi))
                list.Add((hMon, mi.rcMonitor, mi.rcWork));
            return true;
        }, 0);
        return list;
    }
}
