using Microsoft.Data.Sqlite;
using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace RaycastPersonal.Services;

public sealed class ChromeExtensionService
{
    private sealed class ShadowCacheEntry
    {
        public string CachedPath { get; set; } = "";
        public DateTime SourceWriteUtc { get; set; }
        public DateTime LastSyncUtc { get; set; }
    }

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, ShadowCacheEntry> _dbCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _faviconLock = new();
    private readonly Dictionary<string, string> _faviconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient PageHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    static ChromeExtensionService()
    {
        PageHttp.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    }

    private static string ErrorLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "nstart77",
        "error.log");

    private static string ChromeCacheRoot => Path.Combine(
        Path.GetTempPath(),
        "nstart77",
        "chrome_cache");

    public List<ChromeEntryDto> Search(string query, string kind = "all", int limit = 150)
    {
        var q = (query ?? "").Trim();
        var tokens = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var openTabs = kind is "all" or "tab" ? GetOpenTabs(tokens) : new List<ChromeEntryDto>();
        var topSites = new List<ChromeEntryDto>();
        var historyEntries = new List<ChromeEntryDto>();
        var downloadEntries = new List<ChromeEntryDto>();
        var bookmarkEntries = new List<ChromeEntryDto>();
        var extensionEntries = new List<ChromeEntryDto>();
        var sessionUrlMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var chromeRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "User Data");

        if (Directory.Exists(chromeRoot))
        {
            var profileNames = ReadProfileDisplayNames(chromeRoot);
            var profiles = Directory.EnumerateDirectories(chromeRoot)
                .Where(d =>
                    File.Exists(Path.Combine(d, "History")) ||
                    File.Exists(Path.Combine(d, "Bookmarks")) ||
                    Directory.Exists(Path.Combine(d, "Extensions")))
                .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var profileDir in profiles)
            {
                var dirName = Path.GetFileName(profileDir);
                var profileLabel = profileNames.TryGetValue(dirName, out var friendly) ? friendly : dirName;

                // Always warm Favicons map for icons across tabs/history/topsites/bookmarks
                var favPath = Path.Combine(profileDir, "Favicons");
                if (File.Exists(favPath))
                    WarmFaviconCache(favPath, dirName);

                if (kind is "all" or "tab")
                    ReadReadableSessionUrls(profileDir, sessionUrlMap);

                if (kind is "all" or "topsite")
                {
                    var topPath = Path.Combine(profileDir, "Top Sites");
                    if (File.Exists(topPath))
                        ReadTopSites(topPath, dirName, profileLabel, tokens, topSites);
                }

                if (kind is "all" or "bookmark")
                {
                    var bmPath = Path.Combine(profileDir, "Bookmarks");
                    if (File.Exists(bmPath))
                        ReadBookmarks(bmPath, profileLabel, tokens, bookmarkEntries);
                }

                if (kind is "all" or "history" or "tab")
                {
                    var histPath = Path.Combine(profileDir, "History");
                    if (File.Exists(histPath))
                        ReadHistory(histPath, dirName, profileLabel, tokens, historyEntries, kind == "history" ? limit : 120);
                }

                if (kind is "all" or "download")
                {
                    var histPath = Path.Combine(profileDir, "History");
                    if (File.Exists(histPath))
                        ReadDownloads(histPath, dirName, profileLabel, tokens, downloadEntries);
                }

                if (kind is "all" or "extension")
                {
                    var extDir = Path.Combine(profileDir, "Extensions");
                    if (Directory.Exists(extDir))
                        ReadExtensions(extDir, profileLabel, tokens, extensionEntries);
                }
            }
        }

        // Enrich Open Tabs with session URLs and History URLs
        foreach (var tab in openTabs)
        {
            if (string.IsNullOrWhiteSpace(tab.Url) && sessionUrlMap.TryGetValue(tab.Title, out var sUrl))
                tab.Url = sUrl;

            if (string.IsNullOrWhiteSpace(tab.Url) && historyEntries.Count > 0)
            {
                var match = historyEntries.FirstOrDefault(h =>
                    string.Equals(h.Title, tab.Title, StringComparison.OrdinalIgnoreCase) ||
                    h.Title.StartsWith(tab.Title, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    tab.Url = match.Url;
            }
        }

        var orderedHistory = historyEntries
            .OrderByDescending(r => r.LastVisitAt)
            .ThenByDescending(r => r.VisitCount)
            .ToList();

        var orderedDownloads = downloadEntries
            .OrderByDescending(d => d.LastVisitAt)
            .ToList();

        var orderedExtensions = extensionEntries
            .GroupBy(e => e.Url, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<ChromeEntryDto> finalResults;
        if (kind == "tab")
            finalResults = openTabs.Take(limit).ToList();
        else if (kind == "topsite")
            finalResults = topSites.Take(limit).ToList();
        else if (kind == "history")
            finalResults = orderedHistory.Take(limit).ToList();
        else if (kind == "download")
            finalResults = orderedDownloads.Take(limit).ToList();
        else if (kind == "bookmark")
            finalResults = bookmarkEntries.Take(limit).ToList();
        else if (kind == "extension")
            finalResults = orderedExtensions.Take(limit).ToList();
        else
        {
            var combined = new List<ChromeEntryDto>(limit);
            void AppendUpTo(IEnumerable<ChromeEntryDto> src, int cap)
            {
                int room = Math.Max(0, limit - combined.Count);
                if (room > 0) combined.AddRange(src.Take(Math.Min(cap, room)));
            }
            AppendUpTo(openTabs, 35);
            AppendUpTo(topSites, 10);
            AppendUpTo(orderedHistory, 60);
            AppendUpTo(orderedDownloads, 20);
            AppendUpTo(bookmarkEntries, 40);
            AppendUpTo(orderedExtensions, 15);
            finalResults = combined;
        }

        AttachFavicons(finalResults);
        return finalResults;
    }

    public ChromePageContentDto ReadPageContent(long windowHandle, string? fallbackUrl = null)
    {
        var result = new ChromePageContentDto();
        try
        {
            nint targetHwnd = windowHandle != 0 && Win32Native.IsWindow((nint)windowHandle)
                ? (nint)windowHandle
                : FindChromeWindows().FirstOrDefault();

            if (targetHwnd != 0)
            {
                result.WindowHandle = targetHwnd;
                var root = AutomationElement.FromHandle(targetHwnd);
                if (root != null)
                {
                    var tabs = new List<AutomationElement>();
                    string? omniboxUrl = null;
                    AutomationElement? docEl = null;
                    WalkChromeChromeUi(root, 0, tabs, ref omniboxUrl, ref docEl);

                    var activeTab = tabs.FirstOrDefault(el =>
                    {
                        try
                        {
                            return el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pat) &&
                                   pat is SelectionItemPattern sel &&
                                   sel.Current.IsSelected;
                        }
                        catch { return false; }
                    });

                    if (activeTab != null)
                    {
                        try { result.Title = CleanTabTitle(activeTab.Current.Name ?? ""); } catch { }
                    }

                    if (!string.IsNullOrWhiteSpace(omniboxUrl))
                        result.Url = omniboxUrl;

                    if (docEl != null && string.IsNullOrWhiteSpace(fallbackUrl))
                    {
                        ExtractDocumentUiaContent(docEl, result);
                    }
                    else if (docEl != null && !string.IsNullOrWhiteSpace(omniboxUrl) &&
                             UrlsLooselyMatch(omniboxUrl, fallbackUrl))
                    {
                        ExtractDocumentUiaContent(docEl, result);
                    }
                }
            }

            // Fallback to live HTTP fetch when inspecting a background tab/history URL or if UIA returned nothing
            var fetchTarget = !string.IsNullOrWhiteSpace(fallbackUrl) ? fallbackUrl : result.Url;
            if (string.IsNullOrWhiteSpace(result.Text) &&
                !string.IsNullOrWhiteSpace(fetchTarget) &&
                fetchTarget.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                FetchPageHtmlContent(fetchTarget, result);
            }

            if (string.IsNullOrWhiteSpace(result.Url) && !string.IsNullOrWhiteSpace(fallbackUrl))
                result.Url = fallbackUrl;

            result.CharCount = result.Text.Length;
            result.WordCount = string.IsNullOrWhiteSpace(result.Text)
                ? 0
                : Regex.Matches(result.Text, @"\S+").Count;

            if (string.IsNullOrWhiteSpace(result.Text) && result.Headings.Count == 0 && result.Links.Count == 0)
                result.Source = "empty";
        }
        catch (Exception ex)
        {
            LogError($"ReadPageContent: {ex.Message}");
            result.Source = "empty";
        }
        return result;
    }

    private static void ExtractDocumentUiaContent(AutomationElement docEl, ChromePageContentDto dto)
    {
        dto.Source = "uia-live";
        try
        {
            var docName = docEl.Current.Name;
            if (!string.IsNullOrWhiteSpace(docName) && string.IsNullOrWhiteSpace(dto.Title))
                dto.Title = docName.Trim();
        }
        catch { }

        var sw = Stopwatch.StartNew();
        int visited = 0;
        var textSb = new StringBuilder();
        var seenHeadings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? lastLine = null;

        var stack = new Stack<AutomationElement>();
        stack.Push(docEl);

        while (stack.Count > 0 && visited < 1800 && sw.ElapsedMilliseconds < 800 && textSb.Length < 12000)
        {
            var el = stack.Pop();
            visited++;

            ControlType? ct = null;
            string name = "";
            string localizedType = "";
            try
            {
                var cur = el.Current;
                ct = cur.ControlType;
                name = (cur.Name ?? "").Trim();
                localizedType = (cur.LocalizedControlType ?? "").Trim();
            }
            catch { continue; }

            bool isHeading = localizedType.Contains("heading", StringComparison.OrdinalIgnoreCase);
            if (isHeading && !string.IsNullOrWhiteSpace(name) && dto.Headings.Count < 30)
            {
                if (seenHeadings.Add(name))
                    dto.Headings.Add(name);
            }

            if (ct == ControlType.Hyperlink && dto.Links.Count < 80)
            {
                string linkUrl = "";
                try
                {
                    if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vPat) && vPat is ValuePattern vp)
                        linkUrl = (vp.Current.Value ?? "").Trim();
                }
                catch { }

                var linkTitle = !string.IsNullOrWhiteSpace(name) ? name : linkUrl;
                if (!string.IsNullOrWhiteSpace(linkUrl) && seenLinks.Add(linkUrl))
                {
                    dto.Links.Add(new ChromePageLinkDto
                    {
                        Title = linkTitle,
                        Url = linkUrl
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(name) &&
                (isHeading || ct == ControlType.Text || ct == ControlType.ListItem || ct == ControlType.DataItem))
            {
                if (!string.Equals(lastLine, name, StringComparison.Ordinal))
                {
                    if (textSb.Length > 0) textSb.AppendLine();
                    textSb.Append(name);
                    lastLine = name;
                }
            }

            // Push children in reverse so ControlView order is preserved on pop
            var children = new List<AutomationElement>();
            try
            {
                var child = TreeWalker.ControlViewWalker.GetFirstChild(el);
                while (child != null && children.Count < 160)
                {
                    children.Add(child);
                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                }
            }
            catch { }

            for (int i = children.Count - 1; i >= 0; i--)
                stack.Push(children[i]);
        }

        dto.Text = textSb.ToString().Trim();
    }

    private static void FetchPageHtmlContent(string url, ChromePageContentDto dto)
    {
        try
        {
            using var resp = PageHttp.GetAsync(url).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return;
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Contains("text", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(mediaType))
                return;

            var html = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(html)) return;

            dto.Source = "http-fetch";
            if (string.IsNullOrWhiteSpace(dto.Url)) dto.Url = url;

            var titleMatch = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (titleMatch.Success && string.IsNullOrWhiteSpace(dto.Title))
                dto.Title = WebUtility.HtmlDecode(Regex.Replace(titleMatch.Groups[1].Value, @"\s+", " ").Trim());

            var headingMatches = Regex.Matches(html, @"<h[1-3][^>]*>(.*?)</h[1-3]>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var seenH = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in headingMatches)
            {
                if (dto.Headings.Count >= 30) break;
                var txt = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(m.Groups[1].Value, @"<[^>]+>", " "), @"\s+", " ").Trim());
                if (!string.IsNullOrWhiteSpace(txt) && seenH.Add(txt))
                    dto.Headings.Add(txt);
            }

            Uri.TryCreate(url, UriKind.Absolute, out var baseUri);
            var linkMatches = Regex.Matches(html, @"<a\b[^>]*href\s*=\s*[""']([^""'#]+)[""'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var seenL = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in linkMatches)
            {
                if (dto.Links.Count >= 80) break;
                var rawHref = WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
                if (rawHref.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) || rawHref.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    continue;
                string resolvedUrl = rawHref;
                if (baseUri != null && Uri.TryCreate(baseUri, rawHref, out var abs))
                    resolvedUrl = abs.ToString();
                var linkText = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(m.Groups[2].Value, @"<[^>]+>", " "), @"\s+", " ").Trim());
                if (!string.IsNullOrWhiteSpace(resolvedUrl) && seenL.Add(resolvedUrl))
                {
                    dto.Links.Add(new ChromePageLinkDto
                    {
                        Title = string.IsNullOrWhiteSpace(linkText) ? resolvedUrl : linkText,
                        Url = resolvedUrl
                    });
                }
            }

            var cleaned = Regex.Replace(html, @"<(script|style|noscript|svg|head)\b[^>]*>.*?</\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            cleaned = Regex.Replace(cleaned, @"</(p|div|li|tr|h[1-6]|br|section|article)>", "\n", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"<[^>]+>", " ");
            cleaned = WebUtility.HtmlDecode(cleaned);
            var lines = cleaned.Split('\n')
                .Select(l => Regex.Replace(l, @"\s+", " ").Trim())
                .Where(l => l.Length > 1)
                .Distinct();
            var joined = string.Join("\n", lines);
            dto.Text = joined.Length > 12000 ? joined[..12000] : joined;
        }
        catch { }
    }

    public List<ChromeEntryDto> GetOpenTabs(string[]? queryTokens = null)
    {
        var tabs = new List<ChromeEntryDto>();
        try
        {
            var chromeWindows = FindChromeWindows();
            foreach (var hwnd in chromeWindows)
            {
                try
                {
                    var root = AutomationElement.FromHandle(hwnd);
                    if (root == null) continue;

                    var rawTabElements = new List<AutomationElement>();
                    string? omniboxUrl = null;
                    AutomationElement? dummyDoc = null;
                    WalkChromeChromeUi(root, 0, rawTabElements, ref omniboxUrl, ref dummyDoc);

                    for (int i = 0; i < rawTabElements.Count; i++)
                    {
                        var el = rawTabElements[i];
                        string rawName;
                        try { rawName = el.Current.Name ?? ""; }
                        catch { continue; }

                        if (string.IsNullOrWhiteSpace(rawName)) continue;

                        bool isActive = false;
                        try
                        {
                            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pat) && pat is SelectionItemPattern sel)
                                isActive = sel.Current.IsSelected;
                        }
                        catch { }

                        var cleanTitle = CleanTabTitle(rawName);
                        var url = isActive && !string.IsNullOrWhiteSpace(omniboxUrl) ? omniboxUrl : "";

                        if (queryTokens is { Length: > 0 } && !MatchesAllTokens(queryTokens, cleanTitle, rawName, url))
                            continue;

                        tabs.Add(new ChromeEntryDto
                        {
                            Kind = "tab",
                            Title = cleanTitle,
                            Url = url,
                            Profile = "Open Tab",
                            WindowHandle = hwnd,
                            TabIndex = i,
                            IsActive = isActive
                        });
                    }
                }
                catch (Exception ex)
                {
                    LogError($"GetOpenTabs(hwnd={hwnd}): {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            LogError($"GetOpenTabs: {ex.Message}");
        }

        return tabs;
    }

    public bool FocusTab(long windowHandle, int tabIndex, string title)
    {
        if (windowHandle == 0) return false;
        try
        {
            var hwnd = (nint)windowHandle;
            if (!Win32Native.IsWindow(hwnd)) return false;

            if (Win32Native.IsIconic(hwnd))
                Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);

            Win32Native.ForceForeground(hwnd);

            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return true;

            var tabElements = new List<AutomationElement>();
            string? dummyUrl = null;
            AutomationElement? dummyDoc = null;
            WalkChromeChromeUi(root, 0, tabElements, ref dummyUrl, ref dummyDoc);

            var target = FindMatchingTabElement(tabElements, tabIndex, title);
            if (target == null) return true;

            if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selPat) && selPat is SelectionItemPattern sel)
            {
                sel.Select();
                return true;
            }

            if (target.TryGetCurrentPattern(InvokePattern.Pattern, out var invPat) && invPat is InvokePattern inv)
            {
                inv.Invoke();
                return true;
            }

            return true;
        }
        catch (Exception ex)
        {
            LogError($"FocusTab(hwnd={windowHandle}, idx={tabIndex}): {ex.Message}");
            return false;
        }
    }

    public bool CloseTab(long windowHandle, int tabIndex, string title)
    {
        if (windowHandle == 0) return false;
        try
        {
            var hwnd = (nint)windowHandle;
            if (!Win32Native.IsWindow(hwnd)) return false;

            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return false;

            var tabElements = new List<AutomationElement>();
            string? dummyUrl = null;
            AutomationElement? dummyDoc = null;
            WalkChromeChromeUi(root, 0, tabElements, ref dummyUrl, ref dummyDoc);

            var target = FindMatchingTabElement(tabElements, tabIndex, title);
            if (target == null) return false;

            var closeBtn = FindChildButton(target);
            if (closeBtn != null &&
                closeBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var invPat) &&
                invPat is InvokePattern inv)
            {
                inv.Invoke();
                return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            LogError($"CloseTab(hwnd={windowHandle}, idx={tabIndex}): {ex.Message}");
            return false;
        }
    }

    public bool OpenNewTab()
    {
        try
        {
            var chromeExe = FindChromeExe();
            if (!string.IsNullOrEmpty(chromeExe))
            {
                Process.Start(new ProcessStartInfo { FileName = chromeExe, Arguments = "--new-tab", UseShellExecute = true });
                return true;
            }
            Process.Start(new ProcessStartInfo { FileName = "https://www.google.com", UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            LogError($"OpenNewTab: {ex.Message}");
            return false;
        }
    }

    public bool OpenInChrome(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            var chromeExe = FindChromeExe();
            if (!string.IsNullOrEmpty(chromeExe))
            {
                Process.Start(new ProcessStartInfo { FileName = chromeExe, Arguments = $"\"{url}\"", UseShellExecute = true });
                return true;
            }

            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            LogError($"OpenInChrome({url}): {ex.Message}");
            return false;
        }
    }

    public bool OpenInChromeIncognito(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            var chromeExe = FindChromeExe();
            if (!string.IsNullOrEmpty(chromeExe))
            {
                Process.Start(new ProcessStartInfo { FileName = chromeExe, Arguments = $"--incognito \"{url}\"", UseShellExecute = true });
                return true;
            }

            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            LogError($"OpenInChromeIncognito({url}): {ex.Message}");
            return false;
        }
    }

    private static string? FindChromeExe()
    {
        var candidates = new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static List<nint> FindChromeWindows()
    {
        var list = new List<nint>();
        var chromePids = Process.GetProcessesByName("chrome")
            .Select(p => (uint)p.Id)
            .ToHashSet();

        if (chromePids.Count == 0) return list;

        Win32Native.EnumWindows((hwnd, lParam) =>
        {
            if (!Win32Native.IsWindowVisible(hwnd)) return true;
            Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (!chromePids.Contains(pid)) return true;
            if (Win32Native.GetWindowTextLength(hwnd) > 0)
                list.Add(hwnd);
            return true;
        }, 0);

        return list;
    }

    private static void WalkChromeChromeUi(
        AutomationElement node,
        int depth,
        List<AutomationElement> tabs,
        ref string? omniboxUrl,
        ref AutomationElement? documentEl)
    {
        if (depth > 12 || tabs.Count >= 120) return;

        ControlType? controlType;
        try { controlType = node.Current.ControlType; }
        catch { return; }

        if (controlType == ControlType.Document)
        {
            documentEl ??= node;
            return;
        }

        if (controlType == ControlType.TabItem)
        {
            tabs.Add(node);
            return;
        }

        if (controlType == ControlType.Edit && omniboxUrl == null)
        {
            try
            {
                if (node.TryGetCurrentPattern(ValuePattern.Pattern, out var pat) && pat is ValuePattern valPat)
                {
                    var val = (valPat.Current.Value ?? "").Trim();
                    if (!string.IsNullOrEmpty(val) &&
                        (val.Contains('.') || val.StartsWith("http", StringComparison.OrdinalIgnoreCase) || val.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase)))
                    {
                        omniboxUrl = val.Contains("://", StringComparison.Ordinal) ? val : $"https://{val}";
                    }
                }
            }
            catch { }
        }

        AutomationElement? child;
        try { child = TreeWalker.ControlViewWalker.GetFirstChild(node); }
        catch { return; }

        while (child != null)
        {
            WalkChromeChromeUi(child, depth + 1, tabs, ref omniboxUrl, ref documentEl);
            try { child = TreeWalker.ControlViewWalker.GetNextSibling(child); }
            catch { break; }
        }
    }

    private static AutomationElement? FindMatchingTabElement(List<AutomationElement> elements, int tabIndex, string title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            foreach (var el in elements)
            {
                try
                {
                    var cleaned = CleanTabTitle(el.Current.Name ?? "");
                    if (string.Equals(cleaned, title, StringComparison.OrdinalIgnoreCase))
                        return el;
                }
                catch { }
            }
        }

        return tabIndex >= 0 && tabIndex < elements.Count ? elements[tabIndex] : null;
    }

    private static AutomationElement? FindChildButton(AutomationElement parent)
    {
        try
        {
            var child = TreeWalker.ControlViewWalker.GetFirstChild(parent);
            while (child != null)
            {
                if (child.Current.ControlType == ControlType.Button)
                    return child;
                var nested = FindChildButton(child);
                if (nested != null) return nested;
                child = TreeWalker.ControlViewWalker.GetNextSibling(child);
            }
        }
        catch { }
        return null;
    }

    private static string CleanTabTitle(string raw)
    {
        var suffixes = new[]
        {
            " - Audio playing",
            " - Audio muted",
            " - Memory Saver",
            " - New Tab",
        };
        var s = raw.Trim();
        foreach (var suf in suffixes)
        {
            if (s.Length > suf.Length && s.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
                return s[..^suf.Length].Trim();
        }
        return s;
    }

    private static bool UrlsLooselyMatch(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ReadProfileDisplayNames(string chromeRoot)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var localState = Path.Combine(chromeRoot, "Local State");
            if (!File.Exists(localState)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(localState));
            if (doc.RootElement.TryGetProperty("profile", out var profileEl) &&
                profileEl.TryGetProperty("info_cache", out var cacheEl) &&
                cacheEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in cacheEl.EnumerateObject())
                {
                    var name = prop.Value.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name))
                        map[prop.Name] = name;
                }
            }
        }
        catch { }
        return map;
    }

    private static void ReadBookmarks(string path, string profile, string[] tokens, List<ChromeEntryDto> outList)
    {
        try
        {
            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("roots", out var roots)) return;
            foreach (var rootProp in roots.EnumerateObject())
                WalkBookmarkNode(rootProp.Value, profile, rootProp.Name, tokens, outList);
        }
        catch (Exception ex)
        {
            LogError($"ReadBookmarks({profile}): {ex.Message}");
        }
    }

    private static void WalkBookmarkNode(JsonElement node, string profile, string folder, string[] tokens, List<ChromeEntryDto> outList)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        var type = node.TryGetProperty("type", out var tEl) ? tEl.GetString() : null;
        var name = node.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";

        if (type == "url")
        {
            var url = node.TryGetProperty("url", out var uEl) ? uEl.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(url) && MatchesAllTokens(tokens, name, url))
            {
                outList.Add(new ChromeEntryDto
                {
                    Kind = "bookmark",
                    Title = string.IsNullOrWhiteSpace(name) ? url : name,
                    Url = url,
                    Folder = folder,
                    Profile = profile
                });
            }
            return;
        }

        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            var nextFolder = string.IsNullOrWhiteSpace(name) ? folder : name;
            foreach (var child in children.EnumerateArray())
                WalkBookmarkNode(child, profile, nextFolder, tokens, outList);
        }
    }

    private void ReadHistory(string histPath, string dirName, string profileLabel, string[] tokens, List<ChromeEntryDto> outList, int perProfileLimit)
    {
        try
        {
            var cachedDb = EnsureShadowDbCopy(histPath, $"{dirName}_history", 8);
            if (string.IsNullOrEmpty(cachedDb) || !File.Exists(cachedDb)) return;

            using var conn = OpenShadowSqlite(cachedDb);
            using var cmd = conn.CreateCommand();
            if (tokens.Length == 0)
            {
                cmd.CommandText = "SELECT title, url, visit_count, last_visit_time FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT $lim";
                cmd.Parameters.AddWithValue("$lim", perProfileLimit);
            }
            else
            {
                var where = new StringBuilder("url LIKE 'http%'");
                for (int i = 0; i < tokens.Length; i++)
                {
                    var pName = $"$t{i}";
                    where.Append($" AND (title LIKE {pName} OR url LIKE {pName})");
                    cmd.Parameters.AddWithValue(pName, $"%{tokens[i]}%");
                }
                cmd.CommandText = $"SELECT title, url, visit_count, last_visit_time FROM urls WHERE {where} ORDER BY last_visit_time DESC LIMIT $lim";
                cmd.Parameters.AddWithValue("$lim", perProfileLimit);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var title = r.IsDBNull(0) ? "" : r.GetString(0);
                var url = r.GetString(1);
                var visits = r.GetInt32(2);
                var webkitMicros = r.GetInt64(3);
                outList.Add(new ChromeEntryDto
                {
                    Kind = "history",
                    Title = string.IsNullOrWhiteSpace(title) ? url : title,
                    Url = url,
                    Profile = profileLabel,
                    VisitCount = visits,
                    LastVisitAt = WebKitMicrosToUnixMs(webkitMicros)
                });
            }
        }
        catch (Exception ex)
        {
            LogError($"ReadHistory({dirName}): {ex.Message}");
        }
    }

    private void ReadDownloads(string histPath, string dirName, string profileLabel, string[] tokens, List<ChromeEntryDto> outList)
    {
        try
        {
            var cachedDb = EnsureShadowDbCopy(histPath, $"{dirName}_history", 8);
            if (string.IsNullOrEmpty(cachedDb) || !File.Exists(cachedDb)) return;

            using var conn = OpenShadowSqlite(cachedDb);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT target_path, tab_url, total_bytes, start_time FROM downloads ORDER BY start_time DESC LIMIT 80";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var targetPath = r.IsDBNull(0) ? "" : r.GetString(0);
                var tabUrl = r.IsDBNull(1) ? "" : r.GetString(1);
                var totalBytes = r.IsDBNull(2) ? 0L : r.GetInt64(2);
                var startMicros = r.IsDBNull(3) ? 0L : r.GetInt64(3);

                var fileName = !string.IsNullOrWhiteSpace(targetPath) ? Path.GetFileName(targetPath) : tabUrl;
                if (string.IsNullOrWhiteSpace(fileName)) continue;
                if (!MatchesAllTokens(tokens, fileName, targetPath, tabUrl)) continue;

                outList.Add(new ChromeEntryDto
                {
                    Kind = "download",
                    Title = fileName,
                    Url = tabUrl,
                    FilePath = targetPath,
                    FileSizeBytes = totalBytes,
                    Profile = profileLabel,
                    LastVisitAt = WebKitMicrosToUnixMs(startMicros)
                });
            }
        }
        catch (Exception ex)
        {
            LogError($"ReadDownloads({dirName}): {ex.Message}");
        }
    }

    private void ReadTopSites(string topSitesPath, string dirName, string profileLabel, string[] tokens, List<ChromeEntryDto> outList)
    {
        try
        {
            var cachedDb = EnsureShadowDbCopy(topSitesPath, $"{dirName}_topsites", 15);
            if (string.IsNullOrEmpty(cachedDb) || !File.Exists(cachedDb)) return;

            using var conn = OpenShadowSqlite(cachedDb);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT url, title, url_rank FROM top_sites ORDER BY url_rank ASC LIMIT 20";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var url = r.IsDBNull(0) ? "" : r.GetString(0);
                var title = r.IsDBNull(1) ? "" : r.GetString(1);
                if (string.IsNullOrWhiteSpace(url)) continue;
                var display = string.IsNullOrWhiteSpace(title) ? url : title;
                if (!MatchesAllTokens(tokens, display, url)) continue;

                outList.Add(new ChromeEntryDto
                {
                    Kind = "topsite",
                    Title = display,
                    Url = url,
                    Profile = profileLabel
                });
            }
        }
        catch (Exception ex)
        {
            LogError($"ReadTopSites({dirName}): {ex.Message}");
        }
    }

    private static void ReadExtensions(string extensionsDir, string profileLabel, string[] tokens, List<ChromeEntryDto> outList)
    {
        try
        {
            foreach (var extDir in Directory.EnumerateDirectories(extensionsDir))
            {
                var extId = Path.GetFileName(extDir);
                if (string.IsNullOrWhiteSpace(extId)) continue;

                var verDir = Directory.EnumerateDirectories(extDir)
                    .OrderByDescending(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (verDir == null) continue;

                var manifestPath = Path.Combine(verDir, "manifest.json");
                if (!File.Exists(manifestPath)) continue;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    var root = doc.RootElement;
                    var rawName = root.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    var rawDesc = root.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? "" : "";

                    Dictionary<string, string>? locales = null;
                    if (rawName.StartsWith("__MSG_", StringComparison.Ordinal) || rawDesc.StartsWith("__MSG_", StringComparison.Ordinal))
                        locales = LoadExtensionLocales(verDir);

                    var name = ResolveLocaleString(rawName, locales);
                    var desc = ResolveLocaleString(rawDesc, locales);
                    if (string.IsNullOrWhiteSpace(name)) name = extId;
                    if (!MatchesAllTokens(tokens, name, desc, extId)) continue;

                    outList.Add(new ChromeEntryDto
                    {
                        Kind = "extension",
                        Title = name,
                        Description = desc,
                        Url = $"chrome://extensions/?id={extId}",
                        Profile = profileLabel
                    });
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            LogError($"ReadExtensions({profileLabel}): {ex.Message}");
        }
    }

    private static Dictionary<string, string>? LoadExtensionLocales(string versionDir)
    {
        foreach (var lang in new[] { "en", "en_US", "en_GB" })
        {
            var path = Path.Combine(versionDir, "_locales", lang, "messages.json");
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("message", out var mEl))
                    {
                        var val = mEl.GetString();
                        if (!string.IsNullOrWhiteSpace(val)) map[prop.Name] = val;
                    }
                }
                return map;
            }
            catch { }
        }
        return null;
    }

    private static string ResolveLocaleString(string raw, Dictionary<string, string>? locales)
    {
        if (string.IsNullOrWhiteSpace(raw) || locales == null) return raw;
        if (raw.StartsWith("__MSG_", StringComparison.Ordinal) && raw.EndsWith("__", StringComparison.Ordinal) && raw.Length > 8)
        {
            var key = raw[6..^2];
            if (locales.TryGetValue(key, out var val)) return val;
        }
        return raw;
    }

    private void WarmFaviconCache(string faviconsPath, string dirName)
    {
        try
        {
            var cachedDb = EnsureShadowDbCopy(faviconsPath, $"{dirName}_favicons", 15);
            if (string.IsNullOrEmpty(cachedDb) || !File.Exists(cachedDb)) return;

            lock (_faviconLock)
            {
                if (_faviconCache.Count > 550) return;
            }

            using var conn = OpenShadowSqlite(cachedDb);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT m.page_url, b.image_data FROM icon_mapping m JOIN favicon_bitmaps b ON m.icon_id = b.icon_id WHERE b.image_data IS NOT NULL ORDER BY b.width DESC LIMIT 500";
            using var r = cmd.ExecuteReader();

            lock (_faviconLock)
            {
                while (r.Read() && _faviconCache.Count < 600)
                {
                    var pageUrl = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (string.IsNullOrWhiteSpace(pageUrl)) continue;
                    var bytes = r[1] as byte[];
                    if (bytes is not { Length: > 0 }) continue;

                    var dataUrl = $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
                    if (!_faviconCache.ContainsKey(pageUrl))
                        _faviconCache[pageUrl] = dataUrl;

                    if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri))
                    {
                        var origin = $"{uri.Scheme}://{uri.Host}/";
                        if (!_faviconCache.ContainsKey(origin))
                            _faviconCache[origin] = dataUrl;
                    }
                }
            }
        }
        catch { }
    }

    private void AttachFavicons(List<ChromeEntryDto> entries)
    {
        lock (_faviconLock)
        {
            if (_faviconCache.Count == 0) return;
            foreach (var e in entries)
            {
                if (!string.IsNullOrWhiteSpace(e.FaviconUrl) || string.IsNullOrWhiteSpace(e.Url)) continue;
                if (_faviconCache.TryGetValue(e.Url, out var exact))
                {
                    e.FaviconUrl = exact;
                    continue;
                }
                if (Uri.TryCreate(e.Url, UriKind.Absolute, out var uri))
                {
                    var origin = $"{uri.Scheme}://{uri.Host}/";
                    if (_faviconCache.TryGetValue(origin, out var orgIcon))
                        e.FaviconUrl = orgIcon;
                }
            }
        }
    }

    private static void ReadReadableSessionUrls(string profileDir, Dictionary<string, string> titleToUrl)
    {
        try
        {
            var sessDir = Path.Combine(profileDir, "Sessions");
            if (!Directory.Exists(sessDir)) return;

            var files = Directory.EnumerateFiles(sessDir)
                .Where(f =>
                {
                    var n = Path.GetFileName(f);
                    return n.StartsWith("Session_", StringComparison.OrdinalIgnoreCase) ||
                           n.StartsWith("Tabs_", StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(3)
                .ToList();

            foreach (var file in files)
            {
                byte[]? data;
                try
                {
                    using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var ms = new MemoryStream();
                    fs.CopyTo(ms);
                    data = ms.ToArray();
                }
                catch { continue; }

                if (data.Length < 12 || data[0] != 'S' || data[1] != 'N' || data[2] != 'S' || data[3] != 'S')
                    continue;

                int off = 8;
                while (off + 2 <= data.Length)
                {
                    ushort sz = BitConverter.ToUInt16(data, off);
                    off += 2;
                    if (sz == 0 || off + sz > data.Length) break;

                    if (data[off] == 6 && sz > 17)
                    {
                        try
                        {
                            int pStart = off + 5;
                            int pLen = sz - 5;
                            if (pLen > 12)
                            {
                                int urlLen = BitConverter.ToInt32(data, pStart + 8);
                                if (urlLen > 0 && urlLen < 4096 && 12 + urlLen <= pLen)
                                {
                                    var url = Encoding.UTF8.GetString(data, pStart + 12, urlLen);
                                    int pos = pStart + 12 + ((urlLen + 3) & ~3);
                                    if (pos + 4 <= off + sz)
                                    {
                                        int titleChars = BitConverter.ToInt32(data, pos);
                                        pos += 4;
                                        if (titleChars > 0 && titleChars < 1024 && pos + titleChars * 2 <= off + sz)
                                        {
                                            var title = Encoding.Unicode.GetString(data, pos, titleChars * 2).Trim();
                                            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(title))
                                            {
                                                titleToUrl[title] = url;
                                                var cleaned = CleanTabTitle(title);
                                                if (!string.IsNullOrEmpty(cleaned))
                                                    titleToUrl[cleaned] = url;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                    off += sz;
                }
            }
        }
        catch { }
    }

    private static SqliteConnection OpenShadowSqlite(string cachedDb)
    {
        try
        {
            var conn = new SqliteConnection($"Data Source={cachedDb};Mode=ReadWrite;Pooling=False");
            conn.Open();
            return conn;
        }
        catch
        {
            var conn = new SqliteConnection($"Data Source={cachedDb};Mode=ReadOnly;Pooling=False");
            conn.Open();
            return conn;
        }
    }

    private string? EnsureShadowDbCopy(string srcPath, string cacheKey, int throttleSeconds)
    {
        lock (_cacheLock)
        {
            var srcWrite = File.GetLastWriteTimeUtc(srcPath);
            var now = DateTime.UtcNow;

            if (_dbCache.TryGetValue(cacheKey, out var entry) &&
                File.Exists(entry.CachedPath) &&
                (entry.SourceWriteUtc == srcWrite || (now - entry.LastSyncUtc).TotalSeconds < throttleSeconds))
            {
                return entry.CachedPath;
            }

            var targetDir = Path.Combine(ChromeCacheRoot, cacheKey);
            Directory.CreateDirectory(targetDir);
            var dstPath = Path.Combine(targetDir, Path.GetFileName(srcPath));

            CopySharedFile(srcPath, dstPath);
            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            {
                var companion = srcPath + suffix;
                var dstCompanion = dstPath + suffix;
                if (File.Exists(companion))
                    CopySharedFile(companion, dstCompanion);
                else if (File.Exists(dstCompanion))
                    try { File.Delete(dstCompanion); } catch { }
            }

            _dbCache[cacheKey] = new ShadowCacheEntry
            {
                CachedPath = dstPath,
                SourceWriteUtc = srcWrite,
                LastSyncUtc = now
            };
            return dstPath;
        }
    }

    private static void CopySharedFile(string srcPath, string dstPath)
    {
        using var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
    }

    private static long WebKitMicrosToUnixMs(long webkitMicros)
    {
        return webkitMicros > 11644473600000000L
            ? (webkitMicros - 11644473600000000L) / 1000L
            : 0L;
    }

    private static bool MatchesAllTokens(string[] tokens, params string[] fields)
    {
        if (tokens.Length == 0) return true;
        foreach (var tok in tokens)
        {
            bool any = false;
            foreach (var f in fields)
            {
                if (!string.IsNullOrEmpty(f) && f.Contains(tok, StringComparison.OrdinalIgnoreCase))
                {
                    any = true;
                    break;
                }
            }
            if (!any) return false;
        }
        return true;
    }

    private static void LogError(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath)!);
            File.AppendAllText(ErrorLogPath, $"[{DateTime.Now:O}] Chrome: {message}\n");
        }
        catch { }
    }
}
