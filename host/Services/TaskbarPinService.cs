using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using RaycastPersonal.Models;

namespace RaycastPersonal.Services;

/// <summary>
/// Taskbar pin state + pin/unpin for launcher apps.
///
/// Windows 10 1809+ / 11 deliberately keep taskbar pinning away from third-party apps. Tested on build 26200:
/// the "taskbarpin" verb is not offered to our process, IPinnedList3::Modify returns S_OK but is ignored,
/// TaskbarManager reports IsPinningAllowed = false (needs package identity / a Limited Access Feature), and even
/// the old community workarounds (image name spoofed to explorer.exe, or invoking the verb through explorer's own
/// desktop automation object) are refused with E_ACCESSDENIED / E_INVALIDARG. So:
///  - Pin: we still try the supported verb (it works if a future build or policy exposes it); otherwise the app is
///    launched and Nova tells the user to right-click its taskbar icon, which is the one path Windows allows.
///  - Unpin: verb if offered, then IPinnedList3::Modify, then the documented IStartMenuPinnedList::RemoveFromList;
///    each attempt is verified against the real pinned list, with the same manual hint as the last resort.
///  - Pinned state: User Pinned\TaskBar\*.lnk (target + arguments + AppUserModelID), the Taskband "Favorites"
///    blob (where Store/UWP pins live) and IPinnedList3::IsPinned.
/// </summary>
public static class TaskbarPinService
{
    private static string PinnedDir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    private const string AppsFolderPrefix = "shell:AppsFolder\\";

    private sealed record PinnedLink(string Lnk, string Target, string Args, string? Aumid);

    private sealed class Snapshot
    {
        public List<PinnedLink> Links { get; } = new();
        public string FavoritesText { get; set; } = "";
    }

    public enum PinOutcome { Pinned, AlreadyPinned, Unpinned, NotPinned, Manual }

    // ---------------------------------------------------------------- detection

    /// <summary>Ids of the given apps that are currently pinned to the taskbar.</summary>
    public static List<string> GetPinnedAppIds(IEnumerable<AppInfo> apps)
    {
        var snap = TakeSnapshot();
        var ids = new List<string>();
        foreach (var a in apps)
            if (MatchLink(snap, a.Path, a.Arguments) != null || MatchUwpBlob(snap, a.Path)) ids.Add(a.Id);
        return ids;
    }

    /// <summary>Full check for one app (adds the shell's own IsPinned answer). Call on an STA thread.</summary>
    private static bool IsPinned(string path, string? args)
    {
        var snap = TakeSnapshot();
        if (MatchLink(snap, path, args) != null || MatchUwpBlob(snap, path)) return true;
        return ShellIsPinned(ParsingName(path));
    }

    /// <summary>Public pinned check for one exe / AppsFolder path (runs the shell query on an STA thread).</summary>
    public static bool IsPathPinned(string path, string? args) => RunSta(() => IsPinned(path, args));

    private static Snapshot TakeSnapshot()
    {
        var snap = new Snapshot();
        try
        {
            if (Directory.Exists(PinnedDir))
            {
                foreach (var lnk in Directory.EnumerateFiles(PinnedDir, "*.lnk"))
                {
                    try
                    {
                        var r = Win32Native.ResolveShortcut(lnk);
                        var target = string.IsNullOrWhiteSpace(r.TargetPath) ? "" : Environment.ExpandEnvironmentVariables(r.TargetPath.Trim());
                        snap.Links.Add(new PinnedLink(lnk, target, r.Arguments ?? "", string.IsNullOrWhiteSpace(r.AppUserModelId) ? null : r.AppUserModelId.Trim()));
                    }
                    catch { }
                }
            }
        }
        catch { }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband");
            if (key?.GetValue("Favorites") is byte[] fav && fav.Length > 2)
            {
                // UTF-16 strings in the blob may start on odd offsets: decode both alignments.
                snap.FavoritesText = Encoding.Unicode.GetString(fav) + "\n" + Encoding.Unicode.GetString(fav, 1, fav.Length - 1);
            }
        }
        catch { }
        return snap;
    }

    private static PinnedLink? MatchLink(Snapshot snap, string path, string? args)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (path.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var aumid = path[AppsFolderPrefix.Length..];
            return snap.Links.FirstOrDefault(l => l.Aumid != null && string.Equals(l.Aumid, aumid, StringComparison.OrdinalIgnoreCase));
        }

        var full = NormalizePath(ResolveExe(path));
        if (full.Length == 0) return null;
        var wantArgs = NormalizeArgs(args);
        return snap.Links.FirstOrDefault(l =>
            (string.Equals(NormalizePath(l.Target), full, StringComparison.OrdinalIgnoreCase) && string.Equals(NormalizeArgs(l.Args), wantArgs, StringComparison.OrdinalIgnoreCase))
            || string.Equals(NormalizePath(l.Lnk), full, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchUwpBlob(Snapshot snap, string path)
    {
        if (!path.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var aumid = path[AppsFolderPrefix.Length..];
        // Only packaged ids (Family_publisherId!App) are distinctive enough for a substring search.
        if (!aumid.Contains('!') || !aumid.Contains('_')) return false;
        return snap.FavoritesText.Contains(aumid, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveExe(string path)
    {
        try
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (System.IO.Path.IsPathRooted(path)) return path;
            if (path.Contains(':')) return ""; // URI such as ms-settings:
            foreach (var dir in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            {
                var candidate = System.IO.Path.Combine(dir, path);
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch { }
        return "";
    }

    /// <summary>Chromium-based browsers append --source-shortcut-location=taskbar to the shortcut they pin.</summary>
    private static string NormalizeArgs(string? args) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(args ?? "", @"--source-shortcut-location=\S+", ""), @"\s+", " ").Trim();

    private static string NormalizePath(string p)
    {
        if (string.IsNullOrWhiteSpace(p)) return "";
        try { return System.IO.Path.GetFullPath(p).TrimEnd('\\'); } catch { return p.Trim(); }
    }

    private static string ParsingName(string path) =>
        path.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase) ? path : ResolveExe(path);

    // ---------------------------------------------------------------- pin / unpin

    public static PinOutcome Pin(string path, string? args) => RunSta(() =>
    {
        if (IsPinned(path, args)) return PinOutcome.AlreadyPinned;
        var name = ParsingName(path);
        if (name.Length > 0 && TryInvokeVerb(name, "taskbarpin") && WaitFor(() => IsPinned(path, args), true))
            return PinOutcome.Pinned;
        return PinOutcome.Manual;
    });

    public static PinOutcome Unpin(string path, string? args) => RunSta(() =>
    {
        if (!IsPinned(path, args)) return PinOutcome.NotPinned;

        // The pinned item itself: the .lnk in User Pinned for desktop apps, the AppsFolder item for Store apps.
        var link = MatchLink(TakeSnapshot(), path, args);
        var candidates = new List<string>();
        if (link != null) candidates.Add(link.Lnk);
        var own = ParsingName(path);
        if (own.Length > 0) candidates.Add(own);

        foreach (var item in candidates)
        {
            if (TryInvokeVerb(item, "taskbarunpin") && WaitFor(() => IsPinned(path, args), false)) return PinOutcome.Unpinned;
            if (TryPinnedListUnpin(item) && WaitFor(() => IsPinned(path, args), false)) return PinOutcome.Unpinned;
        }
        foreach (var item in candidates)
        {
            if (TryStartMenuRemove(item) && WaitFor(() => IsPinned(path, args), false)) return PinOutcome.Unpinned;
        }
        return PinOutcome.Manual;
    });

    private static bool WaitFor(Func<bool> pinnedState, bool want)
    {
        for (var i = 0; i < 8; i++)
        {
            if (pinnedState() == want) return true;
            Thread.Sleep(250);
        }
        return pinnedState() == want;
    }

    private static T RunSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join();
        if (error != null) throw error;
        return result;
    }

    // ---------------------------------------------------------------- shell interop

    private static bool ShellIsPinned(string parsingName)
    {
        if (string.IsNullOrEmpty(parsingName)) return false;
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return false;
            var list = CreatePinnedList();
            return list != null && list.IsPinned(pidl) == 0;
        }
        catch { return false; }
        finally { if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl); }
    }

    private static IPinnedList3? CreatePinnedList()
    {
        var t = Type.GetTypeFromCLSID(CLSID_TaskbandPin);
        return t == null ? null : Activator.CreateInstance(t) as IPinnedList3;
    }

    private static bool TryPinnedListUnpin(string parsingName)
    {
        IntPtr pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return false;
            var list = CreatePinnedList();
            return list != null && list.Modify(pidl, IntPtr.Zero, 4 /* PLMC_EXPLORER */) >= 0;
        }
        catch { return false; }
        finally { if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl); }
    }

    private static bool TryStartMenuRemove(string parsingName)
    {
        try
        {
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
            var t = Type.GetTypeFromCLSID(CLSID_StartMenuPin);
            if (t == null || Activator.CreateInstance(t) is not IStartMenuPinnedList list) return false;
            return list.RemoveFromList((IShellItem)item) >= 0;
        }
        catch { return false; }
    }

    /// <summary>Invokes a canonical context-menu verb, but only if the shell actually offers it to this process.</summary>
    private static bool TryInvokeVerb(string parsingName, string verb)
    {
        IntPtr menu = IntPtr.Zero, pcm = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItem).GUID, out var o);
            ((IShellItem)o).BindToHandler(IntPtr.Zero, BHID_SFUIObject, typeof(IContextMenu).GUID, out pcm);
            var cm = (IContextMenu)Marshal.GetObjectForIUnknown(pcm);
            menu = CreatePopupMenu();
            const uint first = 1;
            if (cm.QueryContextMenu(menu, 0, first, 0x7FFF, 0x100 /* CMF_EXTENDEDVERBS */) < 0) return false;

            uint found = 0;
            var buf = Marshal.AllocHGlobal(1024);
            try
            {
                var count = GetMenuItemCount(menu);
                for (var i = 0; i < count && found == 0; i++)
                {
                    var id = GetMenuItemID(menu, i);
                    if (id == uint.MaxValue || id < first) continue;
                    if (cm.GetCommandString((UIntPtr)(id - first), 4 /* GCS_VERBW */, IntPtr.Zero, buf, 256) == 0 &&
                        string.Equals(Marshal.PtrToStringUni(buf), verb, StringComparison.OrdinalIgnoreCase))
                        found = id;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            if (found == 0) return false;

            var offset = (IntPtr)(found - first);
            var ici = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = 0x4000 /* CMIC_MASK_UNICODE */ | 0x400 /* CMIC_MASK_FLAG_NO_UI */,
                lpVerb = offset,
                lpVerbW = offset,
                nShow = 1,
            };
            return cm.InvokeCommand(ref ici) >= 0;
        }
        catch { return false; }
        finally
        {
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            if (pcm != IntPtr.Zero) Marshal.Release(pcm);
        }
    }

    private static readonly Guid BHID_SFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    private static readonly Guid CLSID_TaskbandPin = new("90AA3A4E-1CBA-4233-B8BB-535773D48449");
    private static readonly Guid CLSID_StartMenuPin = new("A2A9545D-A0C2-42B4-9708-A0B2BADD77C8");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(IntPtr hMenu, int pos);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpParameters;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpTitle;
        public IntPtr lpVerbW;
        public string? lpParametersW;
        public string? lpDirectoryW;
        public string? lpTitleW;
        public int ptX, ptY;
    }

    /// <summary>Undocumented taskband pinned list (Windows 10 1809+ layout).</summary>
    [ComImport, Guid("0DD79AE2-D156-45D4-9EEB-3B549769E940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPinnedList3
    {
        [PreserveSig] int EnumObjects(out IntPtr ppenum);
        [PreserveSig] int GetPinnableInfo(IntPtr pdo, int flags, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
        [PreserveSig] int IsPinnable(IntPtr pdo, int flags, IntPtr a);
        [PreserveSig] int Resolve(IntPtr hwnd, uint flags, IntPtr pidl, out IntPtr resolved);
        [PreserveSig] int LegacyModify(IntPtr unpin, IntPtr pin);
        [PreserveSig] int GetChangeCount(out uint count);
        [PreserveSig] int IsPinned(IntPtr pidl);
        [PreserveSig] int GetPinnedItem(IntPtr pidl, out IntPtr item);
        [PreserveSig] int GetAppIDForPinnedItem(IntPtr pidl, out IntPtr appId);
        [PreserveSig] int ItemChangeNotify(IntPtr a, IntPtr b);
        [PreserveSig] int UpdateForRemovedItemsAsNecessary();
        [PreserveSig] int PinShellLink(ushort a, IntPtr link);
        [PreserveSig] int GetPinnedItemForAppID([MarshalAs(UnmanagedType.LPWStr)] string appId, out IntPtr pidl);
        [PreserveSig] int Modify(IntPtr unpin, IntPtr pin, int caller);
    }

    /// <summary>Documented: removes an item from the pinned lists (used by uninstallers).</summary>
    [ComImport, Guid("4CD19ADA-25A5-4A32-B3B7-347BEE5BE36B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStartMenuPinnedList
    {
        [PreserveSig] int RemoveFromList(IShellItem pitem);
    }
}
