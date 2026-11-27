using RaycastPersonal.Models;
using System.IO;
using System.Text;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class GoogleDriveService
{
    private readonly DatabaseService _db;
    private readonly string _cachePath;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private volatile GoogleDriveItemDto[] _index = Array.Empty<GoogleDriveItemDto>();
    private bool _hasStarted;

    private bool _isIndexing;
    private int _indexedCount;
    private int _dirsScanned;
    private int _percent;
    private string _currentFolder = "";
    private long _lastIndexedAt;
    private List<GoogleDriveRootDto> _detectedDrives = new();

    public event Action<GoogleDriveIndexStatusDto>? IndexProgressChanged;

    private static readonly HashSet<string> ExcludedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp.drivedownload", ".tmp.driveupload", "node_modules", ".git", ".hg", ".svn",
        "bin", "obj", ".vs", ".idea", "__pycache__", "$RECYCLE.BIN", "System Volume Information",
        ".venv", "venv", "dist", "target"
    };

    private static readonly HashSet<string> GoogleStubExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gdoc", ".gsheet", ".gslides", ".gdraw", ".gform", ".gsite", ".gjam", ".gmap"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".ts", ".tsx", ".js", ".py", ".cs", ".html", ".css",
        ".xml", ".yaml", ".yml", ".csv", ".ps1", ".sql", ".log"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".ico"
    };

    public GoogleDriveService(DatabaseService db)
    {
        _db = db;
        _cachePath = Path.Combine(_db.DataDirectory, "gdrive_index.tsv");
        LoadCacheFromDisk();
    }

    public List<string> GetIgnoredDrives()
    {
        var raw = _db.GetSetting("googleDriveIgnoredDrives");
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

    private static bool IsDriveIgnored(string rootPath, HashSet<string> ignoredDrives)
    {
        var norm = NormalizeExclusionEntry(rootPath);
        return !string.IsNullOrEmpty(norm) && ignoredDrives.Contains(norm);
    }

    public List<GoogleDriveRootDto> DetectDrives()
    {
        var roots = new List<GoogleDriveRootDto>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ignoredSet = new HashSet<string>(GetIgnoredDrives(), StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    string label = "";
                    try { label = d.VolumeLabel ?? ""; } catch { }

                    bool hasGoogleLabel = label.Contains("Google Drive", StringComparison.OrdinalIgnoreCase);
                    bool hasMyDrive = Directory.Exists(Path.Combine(d.Name, "My Drive"));
                    if (!hasGoogleLabel && !hasMyDrive) continue;

                    var rootPath = d.Name.TrimEnd('\\') + "\\";
                    if (!seenPaths.Add(rootPath)) continue;

                    var account = label;
                    int idx = account.IndexOf(" - Google Drive", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0) account = account[..idx].Trim();
                    if (string.IsNullOrWhiteSpace(account)) account = $"Drive ({d.Name.TrimEnd('\\')})";

                    roots.Add(new GoogleDriveRootDto
                    {
                        AccountLabel = account,
                        RootPath = rootPath,
                        Kind = "drive",
                        Ignored = IsDriveIgnored(rootPath, ignoredSet)
                    });
                }
                catch { }
            }
        }
        catch { }

        // Also check common mirrored Google Drive folders in user profile
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var candidateName in new[] { "Google Drive", "My Drive" })
        {
            var candidate = Path.Combine(userProfile, candidateName);
            if (Directory.Exists(candidate) && seenPaths.Add(candidate))
            {
                roots.Add(new GoogleDriveRootDto
                {
                    AccountLabel = candidateName,
                    RootPath = candidate,
                    Kind = "mirror",
                    Ignored = IsDriveIgnored(candidate, ignoredSet)
                });
            }
        }

        // Plus any user-configured custom Google Drive sync folders
        var raw = _db.GetSetting("googleDrivePaths");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var custom = JsonSerializer.Deserialize<List<string>>(raw);
                if (custom != null)
                {
                    foreach (var p in custom)
                    {
                        if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p) && seenPaths.Add(p))
                        {
                            roots.Add(new GoogleDriveRootDto
                            {
                                AccountLabel = Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p,
                                RootPath = p,
                                Kind = "custom",
                                Ignored = IsDriveIgnored(p, ignoredSet)
                            });
                        }
                    }
                }
            }
            catch { }
        }

        return roots;
    }

    public List<string> GetExcludedFolders()
    {
        var raw = _db.GetSetting("googleDriveExcludedFolders");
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

    private static bool IsItemMatchingExclusion(GoogleDriveItemDto item, HashSet<string> userNames, List<string> userPaths)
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
            _db.SetSetting("googleDriveExcludedFolders", JsonSerializer.Serialize(list));
        }

        var (userNames, userPaths) = BuildExclusionRules(list);
        var pruned = _index.Where(it => !IsItemMatchingExclusion(it, userNames, userPaths)).ToArray();
        _index = pruned;
        SaveCacheToDisk(pruned);
        lock (_lock)
        {
            _indexedCount = pruned.Length;
        }
        EmitStatus();
        StartIndexing(force: true);

        var trimmed = norm.TrimEnd('\\');
        var displayName = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(displayName)) displayName = norm;
        return (true, $"Ignored \"{displayName}\" from Google Drive indexing", list);
    }

    public (bool Ok, string Message, List<string> Ignored) SetDriveIgnored(string rootPath, bool ignored)
    {
        var norm = NormalizeExclusionEntry(rootPath);
        if (string.IsNullOrWhiteSpace(norm))
            return (false, "No drive path provided", GetIgnoredDrives());

        var list = GetIgnoredDrives();
        if (ignored)
        {
            if (!list.Any(x => x.Equals(norm, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(norm);
                _db.SetSetting("googleDriveIgnoredDrives", JsonSerializer.Serialize(list));
            }
        }
        else
        {
            int removed = list.RemoveAll(x => x.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
                _db.SetSetting("googleDriveIgnoredDrives", JsonSerializer.Serialize(list));
        }

        if (ignored)
        {
            var prefix = norm.EndsWith('\\') ? norm : norm + "\\";
            var pruned = _index.Where(it =>
                !it.Path.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                !it.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            _index = pruned;
            SaveCacheToDisk(pruned);
            lock (_lock)
            {
                _indexedCount = pruned.Length;
                _detectedDrives = DetectDrives();
            }
            EmitStatus();
        }
        else
        {
            lock (_lock)
            {
                _detectedDrives = DetectDrives();
            }
            EmitStatus();
        }

        StartIndexing(force: true);
        return (true, ignored ? $"Ignored synced drive {norm}" : $"Enabled synced drive {norm}", list);
    }

    public GoogleDriveIndexStatusDto GetIndexStatus()
    {
        var ignoredSet = new HashSet<string>(GetIgnoredDrives(), StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            if (_detectedDrives.Count == 0 && !_isIndexing)
                _detectedDrives = DetectDrives();

            foreach (var d in _detectedDrives)
                d.Ignored = IsDriveIgnored(d.RootPath, ignoredSet);

            return new GoogleDriveIndexStatusDto
            {
                IsIndexing = _isIndexing,
                IndexedCount = _isIndexing ? _indexedCount : _index.Length,
                DirectoriesScanned = _dirsScanned,
                Percent = _percent,
                CurrentFolder = _currentFolder,
                LastIndexedAt = _lastIndexedAt,
                DetectedDrives = _detectedDrives.Select(d => new GoogleDriveRootDto
                {
                    AccountLabel = d.AccountLabel,
                    RootPath = d.RootPath,
                    Kind = d.Kind,
                    Ignored = d.Ignored
                }).ToList()
            };
        }
    }

    public void StartIndexing(bool force = false)
    {
        CancellationToken ct;
        List<GoogleDriveRootDto> drives;
        List<GoogleDriveRootDto> activeDrives;

        lock (_lock)
        {
            if (_isIndexing && !force) return;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            ct = _cts.Token;
            _hasStarted = true;

            drives = DetectDrives();
            _detectedDrives = drives;
            activeDrives = drives.Where(d => !d.Ignored).ToList();

            if (activeDrives.Count == 0)
            {
                _index = Array.Empty<GoogleDriveItemDto>();
                SaveCacheToDisk(_index);
                _isIndexing = false;
                _indexedCount = 0;
                _dirsScanned = 0;
                _percent = 100;
                _currentFolder = "";
                EmitStatus();
                return;
            }

            _isIndexing = true;
            _indexedCount = 0;
            _dirsScanned = 0;
            _percent = 0;
            _currentFolder = activeDrives[0].AccountLabel;
        }

        EmitStatus();
        _ = Task.Run(() => RunIndexingPass(activeDrives, ct), ct);
    }

    private void RunIndexingPass(List<GoogleDriveRootDto> drives, CancellationToken ct)
    {
        const int maxDepth = 10;
        const int maxEntries = 250_000;

        var collected = new List<GoogleDriveItemDto>(8192);
        var collectLock = new object();
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden
        };

        try
        {
            var (userNames, userPaths) = BuildExclusionRules(GetExcludedFolders());

            // Expand roots (My Drive / Shared drives for DriveFS drives) into top-level work units for % progress
            var workUnits = new List<(string Dir, string DriveLabel, string Section)>();
            foreach (var drv in drives)
            {
                if (ct.IsCancellationRequested || !Directory.Exists(drv.RootPath)) continue;

                var subRoots = new List<(string Dir, string Section)>();
                var myDrive = Path.Combine(drv.RootPath, "My Drive");
                var sharedDrives = Path.Combine(drv.RootPath, "Shared drives");
                if (Directory.Exists(myDrive)) subRoots.Add((myDrive, "My Drive"));
                if (Directory.Exists(sharedDrives)) subRoots.Add((sharedDrives, "Shared drives"));
                if (subRoots.Count == 0) subRoots.Add((drv.RootPath, "Synced"));

                foreach (var (subDir, section) in subRoots)
                {
                    var subRootName = Path.GetFileName(subDir.TrimEnd('\\'));
                    if (IsExcludedPath(subRootName, subDir, userNames, userPaths)) continue;

                    IEnumerable<FileSystemInfo> rootEntries;
                    try { rootEntries = new DirectoryInfo(subDir).EnumerateFileSystemInfos("*", opts); }
                    catch { continue; }

                    foreach (var entry in rootEntries)
                    {
                        if (ct.IsCancellationRequested) break;
                        if (entry is DirectoryInfo dInfo)
                        {
                            if ((dInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (ExcludedDirs.Contains(dInfo.Name)) continue;
                            if (IsExcludedPath(dInfo.Name, dInfo.FullName, userNames, userPaths)) continue;
                            workUnits.Add((dInfo.FullName, drv.AccountLabel, section));
                        }
                        collected.Add(ToDto(entry, subDir, drv.AccountLabel, section));
                    }
                }
            }

            if (collected.Count > 0)
            {
                var initialArr = collected.ToArray();
                _index = initialArr;
                SaveCacheToDisk(initialArr);
            }

            int totalUnits = Math.Max(1, workUnits.Count);
            int doneUnits = 0;
            int lastSnapshot = collected.Count;
            var lastEmit = DateTime.UtcNow;
            var lastSave = DateTime.UtcNow;

            lock (_lock)
            {
                _indexedCount = collected.Count;
            }
            EmitStatus();

            // Scan top-level DriveFS folders concurrently (up to 4 workers) using BFS so virtual FS RPC latency overlaps
            Parallel.ForEach(
                workUnits,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                unit =>
                {
                    var (topDir, driveLabel, section) = unit;
                    var queue = new Queue<(string Dir, int Depth)>();
                    queue.Enqueue((topDir, 1));

                    while (queue.Count > 0 && !ct.IsCancellationRequested)
                    {
                        lock (collectLock)
                        {
                            if (collected.Count >= maxEntries) break;
                        }

                        var (dir, depth) = queue.Dequeue();
                        IEnumerable<FileSystemInfo> entries;
                        try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts); }
                        catch { continue; }

                        var folderName = Path.GetFileName(dir);
                        var batch = new List<GoogleDriveItemDto>(64);
                        try
                        {
                            foreach (var entry in entries)
                            {
                                if (ct.IsCancellationRequested) break;
                                if (entry is DirectoryInfo sub)
                                {
                                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                                    if (ExcludedDirs.Contains(sub.Name)) continue;
                                    if (IsExcludedPath(sub.Name, sub.FullName, userNames, userPaths)) continue;
                                    if (depth < maxDepth) queue.Enqueue((sub.FullName, depth + 1));
                                }
                                batch.Add(ToDto(entry, dir, driveLabel, section));
                            }
                        }
                        catch { }

                        int totalNow;
                        bool doEmit = false;
                        GoogleDriveItemDto[]? snapshotToPublish = null;
                        GoogleDriveItemDto[]? cacheToSave = null;

                        lock (collectLock)
                        {
                            if (collected.Count < maxEntries && batch.Count > 0)
                                collected.AddRange(batch);
                            totalNow = collected.Count;
                            if (totalNow - lastSnapshot >= 500)
                            {
                                lastSnapshot = totalNow;
                                snapshotToPublish = collected.ToArray();
                            }
                            if ((DateTime.UtcNow - lastSave).TotalSeconds >= 3)
                            {
                                lastSave = DateTime.UtcNow;
                                cacheToSave = snapshotToPublish ?? collected.ToArray();
                            }
                        }

                        if (snapshotToPublish != null) _index = snapshotToPublish;
                        if (cacheToSave != null) SaveCacheToDisk(cacheToSave);

                        lock (_lock)
                        {
                            _dirsScanned++;
                            _currentFolder = string.IsNullOrEmpty(folderName) ? driveLabel : $"{driveLabel} / {folderName}";
                            _indexedCount = totalNow;
                            _percent = Math.Clamp((int)Math.Floor(doneUnits * 99.0 / totalUnits), 1, 99);
                            if ((DateTime.UtcNow - lastEmit).TotalMilliseconds >= 180)
                            {
                                lastEmit = DateTime.UtcNow;
                                doEmit = true;
                            }
                        }
                        if (doEmit) EmitStatus();
                    }

                    int done = Interlocked.Increment(ref doneUnits);
                    lock (_lock)
                    {
                        _percent = Math.Clamp((int)Math.Floor(done * 99.0 / totalUnits), 1, 99);
                    }
                    EmitStatus();
                });

            if (ct.IsCancellationRequested) return;

            GoogleDriveItemDto[] finalArr;
            lock (collectLock) finalArr = collected.ToArray();
            _index = finalArr;
            SaveCacheToDisk(finalArr);

            lock (_lock)
            {
                _isIndexing = false;
                _indexedCount = finalArr.Length;
                _percent = 100;
                _currentFolder = "";
                _lastIndexedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            EmitStatus();
        }
        catch (OperationCanceledException) { }
        catch
        {
            lock (_lock)
            {
                _isIndexing = false;
                _percent = 100;
                _currentFolder = "";
            }
            EmitStatus();
        }
    }

    public List<GoogleDriveItemDto> Search(string query, string kind = "all", string drive = "all", int limit = 80)
    {
        if (_index.Length == 0 && !_hasStarted)
            StartIndexing();

        var snapshot = _index;
        var q = (query ?? "").Trim();
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var kindFilter = (kind ?? "all").Trim().ToLowerInvariant();
        var driveFilter = (drive ?? "all").Trim();

        IEnumerable<GoogleDriveItemDto> filtered = snapshot;
        if (kindFilter != "all")
            filtered = filtered.Where(i => i.Kind.Equals(kindFilter, StringComparison.OrdinalIgnoreCase));
        if (!driveFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
            filtered = filtered.Where(i => i.DriveLabel.Equals(driveFilter, StringComparison.OrdinalIgnoreCase));

        if (terms.Length == 0)
        {
            return filtered
                .OrderByDescending(i => i.ModifiedAt)
                .Take(limit)
                .ToList();
        }

        var prefixMatches = new List<GoogleDriveItemDto>();
        var nameMatches = new List<GoogleDriveItemDto>();
        var pathMatches = new List<GoogleDriveItemDto>();

        foreach (var item in filtered)
        {
            if (terms.All(t => item.Name.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                if (item.Name.StartsWith(terms[0], StringComparison.OrdinalIgnoreCase))
                    prefixMatches.Add(item);
                else
                    nameMatches.Add(item);
                continue;
            }

            if (terms.All(t => item.Path.Contains(t, StringComparison.OrdinalIgnoreCase)))
                pathMatches.Add(item);
        }

        return prefixMatches
            .OrderByDescending(i => i.ModifiedAt)
            .Concat(nameMatches.OrderByDescending(i => i.ModifiedAt))
            .Concat(pathMatches.OrderByDescending(i => i.ModifiedAt))
            .Take(limit)
            .ToList();
    }

    public string? ResolveWebUrl(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var ext = Path.GetExtension(path);
            if (!GoogleStubExtensions.Contains(ext)) return null;

            var fi = new FileInfo(path);
            if (fi.Length > 32768) return null;

            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("url", out var urlEl))
            {
                var u = urlEl.GetString();
                if (!string.IsNullOrWhiteSpace(u)) return u;
            }
            if (doc.RootElement.TryGetProperty("doc_id", out var idEl))
            {
                var id = idEl.GetString();
                if (!string.IsNullOrWhiteSpace(id)) return $"https://drive.google.com/open?id={Uri.EscapeDataString(id)}";
            }
        }
        catch { }
        return null;
    }

    public FilePreviewDto GetSafePreview(string path)
    {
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
            if (!File.Exists(path)) return new FilePreviewDto { Kind = "none" };

            var fi = new FileInfo(path);
            long mod = 0;
            try { mod = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(); } catch { }

            // Never trigger cloud hydration on DriveFS virtual/offline files during hover preview
            const int RecallOnOpen = 0x00040000;
            const int RecallOnDataAccess = 0x00400000;
            int attrs = (int)fi.Attributes;
            if ((attrs & (int)FileAttributes.Offline) != 0 || (attrs & RecallOnOpen) != 0 || (attrs & RecallOnDataAccess) != 0)
            {
                return new FilePreviewDto
                {
                    Kind = "binary",
                    SizeBytes = fi.Length,
                    ModifiedAt = mod
                };
            }

            var ext = fi.Extension.ToLowerInvariant();
            if (GoogleStubExtensions.Contains(ext) && fi.Length <= 32768)
            {
                var webUrl = ResolveWebUrl(path);
                return new FilePreviewDto
                {
                    Kind = "text",
                    TextContent = webUrl != null ? $"Google Workspace Link\n{webUrl}" : "Google Workspace File",
                    SizeBytes = fi.Length,
                    ModifiedAt = mod,
                    LineCount = 2
                };
            }

            if (ImageExtensions.Contains(ext) && fi.Length <= 8 * 1024 * 1024)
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
                    ModifiedAt = mod
                };
            }

            if (TextExtensions.Contains(ext) && fi.Length <= 128 * 1024)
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
                        ModifiedAt = mod,
                        LineCount = text.Split('\n').Length
                    };
                }
            }

            return new FilePreviewDto
            {
                Kind = "binary",
                SizeBytes = fi.Length,
                ModifiedAt = mod
            };
        }
        catch
        {
            return new FilePreviewDto { Kind = "none" };
        }
    }

    private static GoogleDriveItemDto ToDto(FileSystemInfo entry, string parentDir, string driveLabel, string section)
    {
        bool isDir = entry is DirectoryInfo;
        long size = 0;
        if (entry is FileInfo fi)
        {
            try { size = fi.Length; } catch { }
        }
        long mod = 0;
        try { mod = new DateTimeOffset(entry.LastWriteTimeUtc).ToUnixTimeMilliseconds(); } catch { }
        var ext = isDir ? "" : entry.Extension.ToLowerInvariant();

        return new GoogleDriveItemDto
        {
            Name = entry.Name,
            Path = entry.FullName,
            Directory = Path.GetDirectoryName(entry.FullName) ?? parentDir,
            DriveLabel = driveLabel,
            Section = section,
            Extension = ext,
            Kind = ClassifyKind(isDir, ext),
            IsDirectory = isDir,
            SizeBytes = size,
            ModifiedAt = mod
        };
    }

    private static string ClassifyKind(bool isDir, string ext)
    {
        if (isDir) return "folder";
        return ext switch
        {
            ".gdoc" or ".doc" or ".docx" or ".odt" or ".rtf" or ".txt" or ".md" => "doc",
            ".gsheet" or ".xls" or ".xlsx" or ".ods" or ".csv" => "sheet",
            ".gslides" or ".ppt" or ".pptx" or ".odp" => "slide",
            ".pdf" => "pdf",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".heic" => "image",
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" => "video",
            _ => "file"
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
            var lines = File.ReadAllLines(_cachePath, Encoding.UTF8);
            var list = new List<GoogleDriveItemDto>(lines.Length);
            foreach (var line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                var parts = line.Split('\t');
                if (parts.Length < 6) continue;
                bool isDir = parts[0] == "1";
                long.TryParse(parts[1], out long size);
                long.TryParse(parts[2], out long mod);
                var driveLabel = parts[3];
                var section = parts[4];
                var fullPath = parts[5];
                var name = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(name)) name = fullPath;
                var ext = isDir ? "" : Path.GetExtension(fullPath).ToLowerInvariant();

                list.Add(new GoogleDriveItemDto
                {
                    Name = name,
                    Path = fullPath,
                    Directory = Path.GetDirectoryName(fullPath) ?? "",
                    DriveLabel = driveLabel,
                    Section = section,
                    Extension = ext,
                    Kind = ClassifyKind(isDir, ext),
                    IsDirectory = isDir,
                    SizeBytes = size,
                    ModifiedAt = mod
                });
            }

            _index = list.ToArray();
            _indexedCount = _index.Length;
            _detectedDrives = DetectDrives();
            _lastIndexedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(_cachePath)).ToUnixTimeMilliseconds();
            _percent = _index.Length > 0 ? 100 : 0;
        }
        catch { }
    }

    private void SaveCacheToDisk(GoogleDriveItemDto[] items)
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
                    sw.Write(it.DriveLabel.Replace('\t', ' '));
                    sw.Write('\t');
                    sw.Write(it.Section.Replace('\t', ' '));
                    sw.Write('\t');
                    sw.WriteLine(it.Path);
                }
            }
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch { }
    }
}
