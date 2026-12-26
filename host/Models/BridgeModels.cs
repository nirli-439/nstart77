using System.Text.Json;

namespace RaycastPersonal.Models;

public sealed class BridgeRequest
{
    public string Id { get; set; } = "";
    public string Method { get; set; } = "";
    public JsonElement? Params { get; set; }
}

public sealed class BridgeResponse
{
    public string Id { get; set; } = "";
    public object? Result { get; set; }
    public BridgeError? Error { get; set; }
}

public sealed class BridgeError
{
    public string Code { get; set; } = "ERR_INTERNAL";
    public string Message { get; set; } = "";
}

public sealed class BridgeEvent
{
    public string Event { get; set; } = "";
    public object? Payload { get; set; }
}

public sealed class AppInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? IconUrl { get; set; }
    public string Source { get; set; } = "desktop"; // desktop | uwp | system
}

public sealed class ClipboardItemDto
{
    public long Id { get; set; }
    public string Kind { get; set; } = "text"; // text | link | color | image | files
    public string Content { get; set; } = "";
    public string Preview { get; set; } = "";
    public string? ImageUrl { get; set; }
    public string? SourceApp { get; set; }
    public int CharCount { get; set; }
    public int WordCount { get; set; }
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
    public string? OcrText { get; set; }
    public bool Pinned { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class SnippetDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Keyword { get; set; } = "";
    public string Content { get; set; } = "";
    public string Category { get; set; } = "General";
    public bool Enabled { get; set; } = true;
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class QuicklinkDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Link { get; set; } = "";
    public string? OpenWith { get; set; }
    public string Icon { get; set; } = "link";
    public long CreatedAt { get; set; }
}

public sealed class NoteDto
{
    public long Id { get; set; }
    public string Title { get; set; } = "Untitled Note";
    public string Content { get; set; } = "";
    public bool Pinned { get; set; }
    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class CommandOverrideDto
{
    public string CommandId { get; set; } = "";
    public string? Alias { get; set; }
    public string? Hotkey { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Pinned { get; set; }
}

public sealed class FrecencyEntryDto
{
    public string ItemId { get; set; } = "";
    public int Count { get; set; }
    public long LastUsedAt { get; set; }
    /// <summary>Unix-ms timestamps of the most recent uses (oldest first, capped). Null for legacy rows.</summary>
    public List<long>? History { get; set; }
}

public sealed class FileSearchResultDto
{
    // The index holds 100k+ of these: only the name is unique per entry, Directory is one shared string per
    // folder, and the full path / extension are derived when a result is actually returned.
    public string Name { get; set; } = "";
    public string Directory { get; set; } = "";
    public string Path => Directory.Length == 0 ? Name : Directory[^1] == '\\' ? Directory + Name : Directory + "\\" + Name;
    public string Extension => IsDirectory ? "folder" : System.IO.Path.GetExtension(Name).ToLowerInvariant();
    public string? MatchKind { get; init; }
    public bool IsDirectory { get; set; }
    public long SizeBytes { get; set; }
    public long ModifiedAt { get; set; }
}

public sealed class FilePreviewDto
{
    public string Kind { get; set; } = "none"; // text | image | binary | directory
    public string? TextContent { get; set; }
    public string? ImageUrl { get; set; }
    public long SizeBytes { get; set; }
    public long ModifiedAt { get; set; }
    public int? LineCount { get; set; }
}

public sealed class ProcessInfoDto
{
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public string? WindowTitle { get; set; }
    public double MemoryMb { get; set; }
    public string? Path { get; set; }
}

public sealed class ScriptCommandDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Path { get; set; } = "";
    public string Extension { get; set; } = "";
    public string Mode { get; set; } = "fullOutput"; // fullOutput | compact | silent
    public string PackageName { get; set; } = "Scripts";
    public string? Description { get; set; }
    public string? Icon { get; set; }
    public List<ScriptArgumentDto> Arguments { get; set; } = new();
}

public sealed class ScriptArgumentDto
{
    public int Index { get; set; }
    public string Placeholder { get; set; } = "";
    public bool Optional { get; set; }
}

public sealed class ScriptRunResultDto
{
    public int ExitCode { get; set; }
    public string Stdout { get; set; } = "";
    public string Stderr { get; set; } = "";
    public long DurationMs { get; set; }
}

public sealed class ColorHistoryDto
{
    public long Id { get; set; }
    public string Hex { get; set; } = "#FFFFFF";
    public string Rgb { get; set; } = "rgb(255, 255, 255)";
    public string Hsl { get; set; } = "hsl(0, 0%, 100%)";
    public long CreatedAt { get; set; }
}

public sealed class CalcHistoryDto
{
    public long Id { get; set; }
    public string Expression { get; set; } = "";
    public string Result { get; set; } = "";
    public string Kind { get; set; } = "math";
    public long CreatedAt { get; set; }
}

public sealed class FocusSessionDto
{
    public long Id { get; set; }
    public string Label { get; set; } = "Focus";
    public int DurationMinutes { get; set; }
    public bool Completed { get; set; }
    public long StartedAt { get; set; }
}

public sealed class CustomThemeDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Appearance { get; set; } = "dark";
    public string Background { get; set; } = "#19191C";
    public string BackgroundSecondary { get; set; } = "#111113";
    public string Foreground { get; set; } = "#FFFFFF";
    public string Accent { get; set; } = "#FF6363";
    public double Opacity { get; set; } = 0.92;
    public int Radius { get; set; } = 12;
    public double FontScale { get; set; } = 1.0;
}

public sealed class HotkeyStatusDto
{
    public string RequestedLauncherHotkey { get; set; } = "Alt+Space";
    public string ActiveLauncherHotkey { get; set; } = "Alt+Space";
    public bool FallbackUsed { get; set; }
    public string? ConflictMessage { get; set; }
    public string NotesHotkey { get; set; } = "Alt+Shift+N";
    public string ClipboardHotkey { get; set; } = "Alt+Shift+V";
    public string DictationHotkey { get; set; } = "Alt+H";
    /// <summary>Set when the dictation hotkey couldn't be registered (held by another app or invalid).</summary>
    public string? DictationConflict { get; set; }
}

public sealed class ChromeEntryDto
{
    public string Kind { get; set; } = "bookmark"; // tab | topsite | history | download | bookmark | extension
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Folder { get; set; }
    public string Profile { get; set; } = "Default";
    public int VisitCount { get; set; }
    public long LastVisitAt { get; set; }
    public long WindowHandle { get; set; }
    public int TabIndex { get; set; }
    public bool IsActive { get; set; }
    public string? FaviconUrl { get; set; }
    public string? FilePath { get; set; }
    public long FileSizeBytes { get; set; }
    public string? Description { get; set; }
}

public sealed class ChromePageLinkDto
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class ChromePageContentDto
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public long WindowHandle { get; set; }
    public List<string> Headings { get; set; } = new();
    public string Text { get; set; } = "";
    public List<ChromePageLinkDto> Links { get; set; } = new();
    public int WordCount { get; set; }
    public int CharCount { get; set; }
    public string Source { get; set; } = "uia-live"; // uia-live | http-fetch | empty
}

public sealed class CaptureResultDto
{
    public string FileName { get; set; } = "";
    public string Path { get; set; } = "";
    public string PreviewUrl { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public long CreatedAt { get; set; }
}

public sealed class CustomExtensionDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "Personal";
    public string Category { get; set; } = "Utilities";
    public string Icon { get; set; } = "terminal";
    public string? Version { get; set; }
    public string? Homepage { get; set; }
    public string FolderPath { get; set; } = "";
    public List<CustomExtensionCommandDto> Commands { get; set; } = new();
}

public sealed class OpenWindowDto
{
    public long Hwnd { get; set; }
    public int Pid { get; set; }
    public string Title { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string? ExecutablePath { get; set; }
    public string? IconUrl { get; set; }
    public bool IsMinimized { get; set; }
    public bool IsTopmost { get; set; }
    public double MemoryMb { get; set; }
}

public sealed class AppControlConnDto
{
    public string RemoteAddress { get; set; } = "";
    public int RemotePort { get; set; }
    public string State { get; set; } = "";
}

public sealed class AppControlAppDto
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string? Company { get; set; }
    public string? Version { get; set; }
    public string? ExecutablePath { get; set; }
    public string? IconUrl { get; set; }
    public List<int> Pids { get; set; } = new();
    public int ProcessCount { get; set; }
    public long MainHwnd { get; set; }
    public string? WindowTitle { get; set; }
    public double CpuPercent { get; set; }
    public double MemoryMb { get; set; }
    public int Threads { get; set; }
    public string Priority { get; set; } = "Normal";
    public bool IsSuspended { get; set; }
    public bool IsEcoMode { get; set; }
    public bool IsFirewallBlocked { get; set; }
    public List<AppControlConnDto> Connections { get; set; } = new();
}

public sealed class AppControlSnapshotDto
{
    public double CpuPercent { get; set; }
    public double MemoryUsedGb { get; set; }
    public double MemoryTotalGb { get; set; }
    public int MemoryLoadPercent { get; set; }
    public int TotalProcesses { get; set; }
    public int TotalConnections { get; set; }
    public List<AppControlAppDto> Apps { get; set; } = new();
}

public sealed class AppControlEventDto
{
    public long Timestamp { get; set; }
    public string Kind { get; set; } = "started"; // started | exited
    public string Name { get; set; } = "";
    public string? Company { get; set; }
    public int Pid { get; set; }
    public string? Path { get; set; }
    public string Source { get; set; } = "live"; // live | appcontrol-db
}

public sealed class AppControlRuleDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string Action { get; set; } = "block-net"; // block-net | eco | priority
    public string Value { get; set; } = "Blocked";
    public bool Enabled { get; set; } = true;
    public string Source { get; set; } = "raycast"; // raycast | appcontrol-db
}

public sealed class StartupAppDto
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public string Location { get; set; } = "HKCU";
    public bool Enabled { get; set; } = true;
}

public sealed class CustomExtensionCommandDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Kind { get; set; } = "script"; // script | shell | url | http
    public string Mode { get; set; } = "toast"; // toast | copy | output | list
    public string Command { get; set; } = "";
    public string? Placeholder { get; set; }
    public List<string>? Keywords { get; set; }
}

public sealed class NetworkPortDto
{
    public string Protocol { get; set; } = "TCP";
    public string LocalAddress { get; set; } = "";
    public int LocalPort { get; set; }
    public string State { get; set; } = "";
    public int Pid { get; set; }
    public string ProcessName { get; set; } = "";
}

public sealed class NetworkInterfaceDto
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "";
    public string Status { get; set; } = "";
    public string Ipv4 { get; set; } = "";
    public string Mac { get; set; } = "";
}

public sealed class WindowsServiceDto
{
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Status { get; set; } = "";
    public string StartType { get; set; } = "";
}

public sealed class UpdateCheckDto
{
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = "";
    public bool UpdateAvailable { get; set; }
    public string ReleaseName { get; set; } = "";
    public string ReleaseNotes { get; set; } = "";
    public string ReleaseUrl { get; set; } = "https://github.com/nirli-439/nstart77/releases";
    public string PublishedAt { get; set; } = "";
    public string? AssetName { get; set; }
    public string? DownloadUrl { get; set; }
    public long AssetSizeBytes { get; set; }
    public string? ChecksumsUrl { get; set; }
    public bool IsSelfContained { get; set; }
    public string? Error { get; set; }
}

public sealed class FileIndexStatusDto
{
    public bool IsIndexing { get; set; }
    public int IndexedCount { get; set; }
    public int DirectoriesScanned { get; set; }
    public int TotalTopDirs { get; set; }
    public int CompletedTopDirs { get; set; }
    public int Percent { get; set; }
    public string CurrentFolder { get; set; } = "";
    public long LastIndexedAt { get; set; }
    public List<string> Scopes { get; set; } = new();
}

public sealed class PackageItemDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Source { get; set; } = "winget"; // winget | msstore | chocolatey
    public string Manager { get; set; } = "winget"; // winget | choco
    public string Summary { get; set; } = "";
    public string Author { get; set; } = "";
    public string PackageUrl { get; set; } = "";
    public string InstallCommand { get; set; } = "";
}

public sealed class PackageManagerStatusDto
{
    public bool WingetAvailable { get; set; }
    public bool ChocoAvailable { get; set; }
}

public sealed class KeyRemapDto
{
    public string Id { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string Description { get; set; } = "";
}

public sealed class GoogleDriveRootDto
{
    public string AccountLabel { get; set; } = "";
    public string RootPath { get; set; } = "";
    public string Kind { get; set; } = "drive"; // drive | mirror | custom
    public bool Ignored { get; set; }
}

public sealed class GoogleDriveItemDto
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Directory { get; set; } = "";
    public string DriveLabel { get; set; } = "";
    public string Section { get; set; } = ""; // My Drive | Shared drives | Synced
    public string Extension { get; set; } = "";
    public string Kind { get; set; } = "file"; // folder | doc | sheet | slide | pdf | image | video | file
    public bool IsDirectory { get; set; }
    public long SizeBytes { get; set; }
    public long ModifiedAt { get; set; }
}

public sealed class GoogleDriveIndexStatusDto
{
    public bool IsIndexing { get; set; }
    public int IndexedCount { get; set; }
    public int DirectoriesScanned { get; set; }
    public int Percent { get; set; }
    public string CurrentFolder { get; set; } = "";
    public long LastIndexedAt { get; set; }
    public List<GoogleDriveRootDto> DetectedDrives { get; set; } = new();
}

public sealed class GeminiDesktopStatusDto
{
    public bool Installed { get; set; }
    public bool Running { get; set; }
    public string? ExecutablePath { get; set; }
    public string? DetectedShortcut { get; set; }
    public string? DetectedStcShortcut { get; set; }
    public bool ShortcutConflictsWithLauncher { get; set; }
    public string TriggerMode { get; set; } = "auto";
    public bool NewChat { get; set; } = true;
    public bool AutoSubmit { get; set; } = true;
}
