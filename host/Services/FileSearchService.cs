using RaycastPersonal.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RaycastPersonal.Services;

public sealed class FileSearchService
{
    private readonly DatabaseService _db;

    private static readonly HashSet<string> ExcludedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".hg", ".svn", "bin", "obj", ".vs", ".idea", "__pycache__",
        "$RECYCLE.BIN", "System Volume Information", ".venv", "venv", "dist", "target", ".tools"
    };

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
                    return parsed.Where(Directory.Exists).ToList();
            }
            catch { }
        }
        return new List<string>();
    }

    public List<FileSearchResultDto> Search(string query, int limit = 60)
    {
        var scopes = GetScopes();
        var results = new List<FileSearchResultDto>();
        var q = (query ?? "").Trim();
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden
        };

        var queue = new Queue<(string Dir, int Depth)>();
        foreach (var s in scopes)
            if (Directory.Exists(s)) queue.Enqueue((s, 0));

        int visited = 0;
        const int maxVisited = 25000;
        const int maxDepth = 5;

        while (queue.Count > 0 && results.Count < limit * 2 && visited < maxVisited)
        {
            var (dir, depth) = queue.Dequeue();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts);
            }
            catch { continue; }

            foreach (var entry in entries)
            {
                visited++;
                bool isDir = entry is DirectoryInfo;
                if (isDir && ExcludedDirs.Contains(entry.Name)) continue;

                bool matched = terms.Length == 0 || terms.All(t =>
                    entry.Name.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                    entry.FullName.Contains(t, StringComparison.OrdinalIgnoreCase));

                if (matched)
                {
                    long size = 0;
                    if (entry is FileInfo fi) size = fi.Length;

                    results.Add(new FileSearchResultDto
                    {
                        Name = entry.Name,
                        Path = entry.FullName,
                        Directory = Path.GetDirectoryName(entry.FullName) ?? dir,
                        Extension = isDir ? "folder" : entry.Extension.ToLowerInvariant(),
                        IsDirectory = isDir,
                        SizeBytes = size,
                        ModifiedAt = new DateTimeOffset(entry.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                    });
                }

                if (isDir && depth < maxDepth)
                    queue.Enqueue((entry.FullName, depth + 1));

                if (visited >= maxVisited || results.Count >= limit * 2) break;
            }
        }

        // Rank exact prefix matches first, then most recently modified
        return results
            .OrderByDescending(r => terms.Length > 0 && r.Name.StartsWith(terms[0], StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(r => r.ModifiedAt)
            .Take(limit)
            .ToList();
    }

    public FilePreviewDto GetPreview(string path)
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
            if (!File.Exists(path))
                return new FilePreviewDto { Kind = "none" };

            var fi = new FileInfo(path);
            var ext = fi.Extension.ToLowerInvariant();
            if (ImageExtensions.Contains(ext) && fi.Length <= 15 * 1024 * 1024)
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
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public bool RevealInExplorer(string path)
    {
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
