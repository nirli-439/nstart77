using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class FileSearchService
{
    private readonly DatabaseService _db;
    private readonly string _cachePath;
    private readonly object _indexLock = new();
    private CancellationTokenSource? _indexCts;
    private volatile FileSearchResultDto[] _index = Array.Empty<FileSearchResultDto>();
    private bool _hasStarted;
    private readonly Task _cacheLoad;

    private bool _isIndexing;
    private int _indexedCount;
    private int _directoriesScanned;
    private int _totalTopDirs;
    private int _completedTopDirs;
    private int _percent;
    private string _currentFolder = "";
    private long _lastIndexedAt;
    private List<string> _lastScopes = new();

    public event Action<FileIndexStatusDto>? IndexProgressChanged;

    private static readonly HashSet<string> ExcludedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".hg", ".svn", "bin", "obj", ".vs", ".idea", "__pycache__",
        "$RECYCLE.BIN", "System Volume Information", ".venv", "venv", "dist", "target", ".tools",
        ".cache", ".nuget", ".gradle", ".cargo", ".rustup", ".npm", ".pnpm-store",
        "OneDriveTemp", "Application Data", "Local Settings", "Cookies", "NetHood", "PrintHood", "Recent", "SendTo", "Templates",
        "site-packages", "__pypackages__", "allure-results", "worktrees", "_deps"
    };

    /// <summary>
    /// Developer clutter stays out of the index: tool and config folders whose names start with a dot
    /// (.codex, .vscode, .claude...), plus the build/cache folders above.
    /// </summary>
    private static bool IsBuiltInExcluded(string name) => name.StartsWith('.') || ExcludedDirs.Contains(name);

    /// <summary>Files that mark a folder as a code project.</summary>
    private static readonly HashSet<string> ProjectMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".gitignore", ".github", "package.json", "pyproject.toml", "setup.py", "requirements.txt", "Pipfile", "Cargo.toml", "go.mod",
        "pom.xml", "build.gradle", "build.gradle.kts", "settings.gradle", "CMakeLists.txt", "composer.json", "Gemfile",
        "pubspec.yaml", "deno.json", "global.json", "Directory.Build.props",
    };

    /// <summary>
    /// A code project is indexed as one entry (its folder stays findable by name), not file by file.
    /// .git is often hidden, so it is checked directly.
    /// </summary>
    private static bool IsCodeProject(string dir, FileSystemInfo[] entries)
    {
        foreach (var e in entries)
        {
            if (ProjectMarkers.Contains(e.Name)) return true;
            if (e is FileInfo && (e.Name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))) return true;
        }
        var git = Path.Combine(dir, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    /// <summary>Bump when the rules above change, so the saved index is rebuilt with them.</summary>
    private const string IndexRulesVersion = "2";

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".ts", ".tsx", ".js", ".jsx", ".cs", ".py", ".rs", ".go",
        ".html", ".css", ".scss", ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".log",
        ".ps1", ".bat", ".cmd", ".sh", ".sql", ".csv", ".env", ".gitignore"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".ico"
    };

    public FileSearchService(DatabaseService db)
    {
        _db = db;
        _cachePath = Path.Combine(_db.DataDirectory, "file_index.tsv");
        // ~17 MB of text: parse it off the UI thread so it never delays startup.
        _cacheLoad = Task.Run(LoadCacheFromDisk);
    }

    public List<string> GetScopes()
    {
        var raw = _db.GetSetting("fileSearchScopes");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(raw);
                if (parsed != null && parsed.Count > 0)
                {
                    var valid = parsed.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (valid.Count > 0) return valid;
                }
            }
            catch { }
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(home) ? new List<string> { home } : new List<string>();
    }

    public List<string> GetExcludedFolders()
    {
        var raw = _db.GetSetting("fileSearchExcludedFolders");
        if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(raw);
            if (parsed != null)
            {
                return parsed
                    .Select(NormalizeExclusionEntry)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
        catch { }
        return new List<string>();
    }

    private static string NormalizeExclusionEntry(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Contains('\\') || s.Contains('/') || s.Contains(':'))
        {
            s = s.Replace('/', '\\');
            if (s == "~")
                s = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            else if (s.StartsWith("~\\", StringComparison.Ordinal))
                s = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), s[2..]);

            if (s.Length > 3) s = s.TrimEnd('\\');
            else if (s.Length == 2 && s[1] == ':') s += "\\";
        }
        return s;
    }

    private static (HashSet<string> Names, List<string> Paths) BuildExclusionRules(IEnumerable<string> rawEntries)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var entry in rawEntries)
        {
            var norm = NormalizeExclusionEntry(entry);
            if (string.IsNullOrEmpty(norm)) continue;
            if (norm.Contains('\\') || norm.Contains(':'))
                paths.Add(norm);
            else
                names.Add(norm);
        }
        return (names, paths);
    }

    private static bool IsExcludedPath(string dirName, string fullPath, HashSet<string> userNames, List<string> userPaths)
    {
        if (!string.IsNullOrEmpty(dirName) && userNames.Contains(dirName)) return true;
        foreach (var p in userPaths)
        {
            if (fullPath.Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
            var prefix = p.EndsWith('\\') ? p : p + "\\";
            if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool IsItemMatchingExclusion(FileSearchResultDto item, HashSet<string> userNames, List<string> userPaths)
    {
        foreach (var p in userPaths)
        {
            if (item.Path.Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
            var prefix = p.EndsWith('\\') ? p : p + "\\";
            if (item.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (userNames.Count > 0)
        {
            if (item.IsDirectory && userNames.Contains(item.Name)) return true;
            var segments = item.Path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                if (i == segments.Length - 1 && !item.IsDirectory) continue;
                if (userNames.Contains(segments[i])) return true;
            }
        }
        return false;
    }

    public (bool Ok, string Message, List<string> Excluded) IgnoreFolder(string folderPath)
    {
        var norm = NormalizeExclusionEntry(folderPath);
        if (string.IsNullOrWhiteSpace(norm))
            return (false, "No folder path provided", GetExcludedFolders());

        var list = GetExcludedFolders();
        if (!list.Any(x => x.Equals(norm, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(norm);
            _db.SetSetting("fileSearchExcludedFolders", JsonSerializer.Serialize(list));
        }

        var (userNames, userPaths) = BuildExclusionRules(list);
        _cacheLoad.Wait();
        var pruned = _index.Where(it => !IsItemMatchingExclusion(it, userNames, userPaths)).ToArray();
        _index = pruned;
        SaveCacheToDisk(pruned);
        lock (_indexLock)
        {
            _indexedCount = pruned.Length;
        }
        EmitStatus();
        StartIndexing(force: true);

        var trimmed = norm.TrimEnd('\\');
        var displayName = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(displayName)) displayName = norm;
        return (true, $"Ignored \"{displayName}\" from file indexing", list);
    }

    public FileIndexStatusDto GetIndexStatus()
    {
        lock (_indexLock)
        {
            return new FileIndexStatusDto
            {
                IsIndexing = _isIndexing,
                IndexedCount = _isIndexing ? _indexedCount : _index.Length,
                DirectoriesScanned = _directoriesScanned,
                TotalTopDirs = _totalTopDirs,
                CompletedTopDirs = _completedTopDirs,
                Percent = _percent,
                CurrentFolder = _currentFolder,
                LastIndexedAt = _lastIndexedAt,
                Scopes = _lastScopes.Count > 0 ? new List<string>(_lastScopes) : GetScopes()
            };
        }
    }

    public void StartIndexing(bool force = false)
    {
        CancellationToken token;
        lock (_indexLock)
        {
            if (_isIndexing && !force) return;
            _indexCts?.Cancel();
            _indexCts?.Dispose();
            _indexCts = new CancellationTokenSource();
            token = _indexCts.Token;
            _hasStarted = true;

            _lastScopes = GetScopes();
            _isIndexing = true;
            _indexedCount = 0;
            _directoriesScanned = 0;
            _totalTopDirs = 0;
            _completedTopDirs = 0;
            _percent = 0;
            _currentFolder = _lastScopes.FirstOrDefault() ?? "";
        }

        EmitStatus();

        var scopes = _lastScopes;
        var worker = new Thread(() => RunIndexingPassInBackground(scopes, token))
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
            Name = "nstart77 file indexer"
        };
        worker.Start();
    }

    /// <summary>Default hours between automatic re-indexes (setting: fileIndexIntervalHours, 0 = manual only).</summary>
    private const double DefaultIndexIntervalHours = 6;
    private bool _schedulerStarted;

    private TimeSpan? GetIndexInterval()
    {
        var raw = _db.GetSetting("fileIndexIntervalHours");
        var hours = double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : DefaultIndexIntervalHours;
        return hours <= 0 ? null : TimeSpan.FromHours(hours);
    }

    private bool IsIndexStale()
    {
        if (_index.Length == 0 || _lastIndexedAt == 0) return true;
        if (_db.GetSetting("fileIndexRules") != IndexRulesVersion) return true;
        var interval = GetIndexInterval();
        if (interval is null) return false;
        var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(_lastIndexedAt);
        return age >= interval.Value;
    }

    /// <summary>
    /// Re-indexes only when the cached index is older than the configured interval,
    /// instead of rescanning the whole disk on every startup.
    /// </summary>
    public void StartScheduler()
    {
        if (_schedulerStarted) return;
        _schedulerStarted = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20)); // let startup finish first
            await _cacheLoad;
            while (true)
            {
                try
                {
                    if (!_isIndexing && IsIndexStale()) StartIndexing();
                }
                catch { }
                await Task.Delay(TimeSpan.FromMinutes(15));
            }
        });
    }

    private void RunIndexingPassInBackground(List<string> scopes, CancellationToken ct)
    {
        // Background mode lowers both CPU and disk I/O priority for this thread.
        var bg = Win32Native.SetThreadPriority(Win32Native.GetCurrentThread(), Win32Native.THREAD_MODE_BACKGROUND_BEGIN);
        try
        {
            _cacheLoad.Wait();
            RunIndexingPass(scopes, ct);
            MemoryTrim.AfterLargeRelease(); // the previous index is garbage now
        }
        finally
        {
            if (bg) Win32Native.SetThreadPriority(Win32Native.GetCurrentThread(), Win32Native.THREAD_MODE_BACKGROUND_END);
        }
    }

    private void RunIndexingPass(List<string> scopes, CancellationToken ct)
    {
        const int maxDepth = 10;
        const int maxEntries = 300_000;

        var collected = new List<FileSearchResultDto>(16384);
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden
        };

        try
        {
            var (userNames, userPaths) = BuildExclusionRules(GetExcludedFolders());

            // Build top-level unit list across scopes so progress % advances smoothly
            var workUnits = new List<string>();
            foreach (var scope in scopes)
            {
                if (ct.IsCancellationRequested || !Directory.Exists(scope)) continue;
                var scopeName = Path.GetFileName(scope.TrimEnd('\\'));
                if (IsExcludedPath(scopeName, scope, userNames, userPaths)) continue;
                bool skipAppData = !IsExplicitAppDataScope(scope);
                IEnumerable<FileSystemInfo> rootItems;
                try
                {
                    rootItems = new DirectoryInfo(scope).EnumerateFileSystemInfos("*", opts);
                }
                catch { continue; }

                foreach (var entry in rootItems)
                {
                    if (ct.IsCancellationRequested) break;
                    if (entry is DirectoryInfo dirInfo)
                    {
                        if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (IsBuiltInExcluded(dirInfo.Name)) continue;
                        if (IsExcludedPath(dirInfo.Name, dirInfo.FullName, userNames, userPaths)) continue;
                        if (skipAppData && dirInfo.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                        workUnits.Add(dirInfo.FullName);
                    }
                    collected.Add(ToDto(entry, scope));
                }
            }

            lock (_indexLock)
            {
                _totalTopDirs = Math.Max(1, workUnits.Count);
                _completedTopDirs = 0;
                _indexedCount = collected.Count;
            }
            EmitStatus();

            var lastEmit = DateTime.UtcNow;
            int lastSnapshotCount = 0;
            // Partial results only help the very first index. Later passes keep serving the complete old one.
            bool publishPartial = _index.Length == 0;

            foreach (var topDir in workUnits)
            {
                if (ct.IsCancellationRequested || collected.Count >= maxEntries) break;

                var stack = new Stack<(string Dir, int Depth)>();
                stack.Push((topDir, 1));

                while (stack.Count > 0 && !ct.IsCancellationRequested && collected.Count < maxEntries)
                {
                    var (dir, depth) = stack.Pop();
                    FileSystemInfo[] entries;
                    try
                    {
                        entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts).ToArray();
                    }
                    catch { continue; }
                    // The project folder itself was already added by its parent; its contents stay out.
                    if (IsCodeProject(dir, entries)) continue;

                    int dirsNow;
                    lock (_indexLock)
                    {
                        _directoriesScanned++;
                        _currentFolder = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(_currentFolder)) _currentFolder = dir;
                        dirsNow = _directoriesScanned;
                    }
                    if (dirsNow % 25 == 0) Thread.Sleep(2); // give the disk and CPU a breather

                    foreach (var entry in entries)
                    {
                        if (ct.IsCancellationRequested || collected.Count >= maxEntries) break;
                        bool isDir = entry is DirectoryInfo;
                        if (isDir)
                        {
                            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (IsBuiltInExcluded(entry.Name)) continue;
                            if (IsExcludedPath(entry.Name, entry.FullName, userNames, userPaths)) continue;
                            if (depth < maxDepth)
                                stack.Push((entry.FullName, depth + 1));
                        }

                        collected.Add(ToDto(entry, dir));
                    }

                    if (publishPartial && collected.Count - lastSnapshotCount >= 10_000)
                    {
                        lastSnapshotCount = collected.Count;
                        _index = collected.ToArray();
                    }

                    if ((DateTime.UtcNow - lastEmit).TotalMilliseconds >= 180)
                    {
                        lastEmit = DateTime.UtcNow;
                        lock (_indexLock)
                        {
                            _indexedCount = collected.Count;
                            _percent = Math.Clamp((int)Math.Floor(_completedTopDirs * 99.0 / Math.Max(1, _totalTopDirs)), 1, 99);
                        }
                        EmitStatus();
                    }
                }

                lock (_indexLock)
                {
                    _completedTopDirs++;
                    _indexedCount = collected.Count;
                    _percent = Math.Clamp((int)Math.Floor(_completedTopDirs * 99.0 / Math.Max(1, _totalTopDirs)), 1, 99);
                }

                if ((DateTime.UtcNow - lastEmit).TotalMilliseconds >= 120)
                {
                    lastEmit = DateTime.UtcNow;
                    EmitStatus();
                }
            }

            if (ct.IsCancellationRequested) return;

            var finalArray = collected.ToArray();
            _index = finalArray;
            SaveCacheToDisk(finalArray);
            if (!ct.IsCancellationRequested) _db.SetSetting("fileIndexRules", IndexRulesVersion);

            lock (_indexLock)
            {
                _isIndexing = false;
                _indexedCount = finalArray.Length;
                _percent = 100;
                _currentFolder = "";
                _lastIndexedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            EmitStatus();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer reindex call
        }
        catch
        {
            lock (_indexLock)
            {
                _isIndexing = false;
                _percent = 100;
                _currentFolder = "";
            }
            EmitStatus();
        }
    }

    // Higher values win. Recency breaks ties within a match kind.
    private enum MatchKind { Recent, Path, Mixed, Contains, Prefix, Stem, Exact }

    public List<FileSearchResultDto> Search(string query, int limit = 60)
    {
        if (limit <= 0) return new();
        _cacheLoad.Wait();
        if (_index.Length == 0 && !_hasStarted && !File.Exists(_cachePath))
            StartIndexing();

        var snapshot = _index;
        var q = ExpandUserPath(query).Replace('/', '\\').TrimEnd('\\');
        var terms = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var isPath = q.Contains('\\');

        // Retain only the best distinct paths, even for common terms matching the entire index.
        var best = new PriorityQueue<FileSearchResultDto, (MatchKind Kind, long Modified, int Order)>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < snapshot.Length; i++)
        {
            var item = snapshot[i];
            if (Match(item, q, terms, isPath) is not { } kind) continue;
            var priority = (kind, item.ModifiedAt, -i);
            if (best.Count == limit && best.TryPeek(out _, out var worst) && priority.CompareTo(worst) <= 0)
                continue;
            if (!paths.Add(item.Path)) continue;
            if (best.Count == limit) paths.Remove(best.Dequeue().Path);
            best.Enqueue(item, priority);
        }

        // Match quality belongs to this query, never to the shared index.
        var results = new List<FileSearchResultDto>(best.Count);
        while (best.TryDequeue(out var item, out var priority))
        {
            results.Add(new FileSearchResultDto
            {
                Name = item.Name,
                Directory = item.Directory,
                IsDirectory = item.IsDirectory,
                SizeBytes = item.SizeBytes,
                ModifiedAt = item.ModifiedAt,
                MatchKind = priority.Kind == MatchKind.Recent ? null : priority.Kind.ToString().ToLowerInvariant()
            });
        }
        results.Reverse();
        return results;
    }

    private static MatchKind? Match(FileSearchResultDto item, string query, string[] terms, bool isPath)
    {
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        if (terms.Length == 0) return MatchKind.Recent;
        if (isPath && query.EndsWith(item.Name, cmp) && item.Path.Equals(query, cmp)) return MatchKind.Exact;

        bool name = false, directory = false;
        foreach (var term in terms)
        {
            // Both .pdf and *.pdf mean a real suffix, including in queries like "invoices *.pdf".
            if (term.Length > 1 && (term[0] == '.' || term.StartsWith("*.", StringComparison.Ordinal)) && !term.Contains('\\'))
            {
                var suffix = term.AsSpan(term[0] == '*' ? 1 : 0);
                if (item.IsDirectory || !item.Name.AsSpan().EndsWith(suffix, cmp)) return null;
                name = true;
            }
            else if (item.Name.Contains(term, cmp)) name = true;
            else if (item.Directory.Contains(term, cmp)) directory = true;
            else
            {
                // A term spanning the final separator must match the end of the parent and start of the name.
                int slash = term.LastIndexOf('\\');
                if (slash < 0 || !item.Directory.AsSpan().TrimEnd('\\').EndsWith(term.AsSpan(0, slash), cmp) ||
                    !item.Name.AsSpan().StartsWith(term.AsSpan(slash + 1), cmp)) return null;
                directory = name = true;
            }
        }
        if (directory) return name ? MatchKind.Mixed : MatchKind.Path;
        if (item.Name.Equals(query, cmp)) return MatchKind.Exact;
        if (!item.IsDirectory && Path.GetFileNameWithoutExtension(item.Name.AsSpan()).Equals(query.AsSpan(), cmp))
            return MatchKind.Stem;
        return item.Name.StartsWith(terms[0], cmp) ? MatchKind.Prefix : MatchKind.Contains;
    }

    private static bool IsExplicitAppDataScope(string scope)
    {
        return scope.Contains("AppData", StringComparison.OrdinalIgnoreCase);
    }

    private static FileSearchResultDto ToDto(FileSystemInfo entry, string parentDir)
    {
        bool isDir = entry is DirectoryInfo;
        long size = 0;
        if (entry is FileInfo fi)
        {
            try { size = fi.Length; } catch { }
        }
        long mod = 0;
        try { mod = new DateTimeOffset(entry.LastWriteTimeUtc).ToUnixTimeMilliseconds(); } catch { }

        return new FileSearchResultDto
        {
            Name = entry.Name,
            Directory = parentDir, // shared by every entry in the folder
            IsDirectory = isDir,
            SizeBytes = size,
            ModifiedAt = mod
        };
    }

    private void EmitStatus()
    {
        try { IndexProgressChanged?.Invoke(GetIndexStatus()); } catch { }
    }

    private void LoadCacheFromDisk()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            var list = new List<FileSearchResultDto>(16384);
            var folders = new Dictionary<string, string>(StringComparer.Ordinal);
            var folder = "";
            using (var reader = new StreamReader(_cachePath, Encoding.UTF8))
            {
                while (reader.ReadLine() is { } line)
                {
                    // isDir \t size \t modified \t full path
                    var rest = line.AsSpan();
                    int tab = rest.IndexOf('\t');
                    if (tab < 0) continue;
                    bool isDir = rest[..tab].SequenceEqual("1");
                    rest = rest[(tab + 1)..];
                    if ((tab = rest.IndexOf('\t')) < 0) continue;
                    long.TryParse(rest[..tab], out long size);
                    rest = rest[(tab + 1)..];
                    if ((tab = rest.IndexOf('\t')) < 0) continue;
                    long.TryParse(rest[..tab], out long mod);
                    var fullPath = rest[(tab + 1)..];
                    if (fullPath.IsEmpty) continue;

                    var name = Path.GetFileName(fullPath);
                    var dir = name.IsEmpty ? ReadOnlySpan<char>.Empty : Path.GetDirectoryName(fullPath);
                    if (name.IsEmpty) name = fullPath;
                    if (!dir.SequenceEqual(folder))
                    {
                        // Entries are grouped by folder, so this runs once per folder, not once per file.
                        folder = dir.ToString();
                        if (folders.TryGetValue(folder, out var known)) folder = known;
                        else folders[folder] = folder;
                    }

                    list.Add(new FileSearchResultDto
                    {
                        Name = name.ToString(),
                        Directory = folder,
                        IsDirectory = isDir,
                        SizeBytes = size,
                        ModifiedAt = mod
                    });
                }
            }

            _index = list.ToArray();
            _indexedCount = _index.Length;
            _lastIndexedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(_cachePath)).ToUnixTimeMilliseconds();
            _percent = _index.Length > 0 ? 100 : 0;
        }
        catch { }
    }

    private void SaveCacheToDisk(FileSearchResultDto[] items)
    {
        try
        {
            var tmp = _cachePath + ".tmp";
            using (var sw = new StreamWriter(tmp, append: false, new UTF8Encoding(false)))
            {
                foreach (var it in items)
                {
                    sw.Write(it.IsDirectory ? '1' : '0');
                    sw.Write('\t');
                    sw.Write(it.SizeBytes);
                    sw.Write('\t');
                    sw.Write(it.ModifiedAt);
                    sw.Write('\t');
                    sw.WriteLine(it.Path);
                }
            }
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch { }
    }

    /// <summary>Expands %VARS% and a leading ~ so paths typed into root search ("~\Downloads", "%APPDATA%") resolve.</summary>
    public static string ExpandUserPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path ?? "";
        var p = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (p == "~" || p.StartsWith("~\\") || p.StartsWith("~/"))
            p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + p.Substring(1);
        return p;
    }

    public FilePreviewDto GetPreview(string path)
    {
        path = ExpandUserPath(path);
        try
        {
            if (Directory.Exists(path))
            {
                var di = new DirectoryInfo(path);
                return new FilePreviewDto
                {
                    Kind = "directory",
                    ModifiedAt = new DateTimeOffset(di.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                };
            }
            if (!File.Exists(path))
                return new FilePreviewDto { Kind = "none" };

            var fi = new FileInfo(path);
            var ext = fi.Extension.ToLowerInvariant();
            if (ImageExtensions.Contains(ext) && fi.Length <= 4 * 1024 * 1024)
            {
                var bytes = File.ReadAllBytes(path);
                var mime = ext switch
                {
                    ".png" => "image/png",
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".gif" => "image/gif",
                    ".webp" => "image/webp",
                    ".svg" => "image/svg+xml",
                    _ => "image/bmp"
                };
                return new FilePreviewDto
                {
                    Kind = "image",
                    ImageUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}",
                    SizeBytes = fi.Length,
                    ModifiedAt = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                };
            }

            if (TextExtensions.Contains(ext) || fi.Length <= 64 * 1024)
            {
                using var sr = new StreamReader(path);
                var buf = new char[4096];
                int read = sr.Read(buf, 0, buf.Length);
                var text = new string(buf, 0, read);
                if (!text.Contains('\0'))
                {
                    return new FilePreviewDto
                    {
                        Kind = "text",
                        TextContent = text,
                        SizeBytes = fi.Length,
                        ModifiedAt = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                        LineCount = text.Split('\n').Length
                    };
                }
            }

            return new FilePreviewDto
            {
                Kind = "binary",
                SizeBytes = fi.Length,
                ModifiedAt = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds()
            };
        }
        catch
        {
            return new FilePreviewDto { Kind = "none" };
        }
    }

    public bool OpenPath(string path)
    {
        path = ExpandUserPath(path);
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public bool RevealInExplorer(string path)
    {
        path = ExpandUserPath(path);
        try
        {
            if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{path}\"", UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public bool OpenInTerminal(string path)
    {
        path = ExpandUserPath(path);
        try
        {
            var dir = Directory.Exists(path) ? path : (Path.GetDirectoryName(path) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{dir}\"",
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            try
            {
                var dir = Directory.Exists(path) ? path : (Path.GetDirectoryName(path) ?? "");
                Process.Start(new ProcessStartInfo { FileName = "cmd.exe", WorkingDirectory = dir, UseShellExecute = true });
                return true;
            }
            catch { return false; }
        }
    }
}
