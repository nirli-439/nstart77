# nstart77

A 100% local personal Windows launcher, `Alt+Tab` task switcher, window manager, clipboard history, and AppControl suite built with **.NET 8 WPF + WebView2 + SQLite** and **React + TypeScript + Vite**. Zero AI clutter, zero Teams/sharing/cloud accounts — strictly fast personal productivity.

## Stack
- **Native Windows Host:** `.NET 8 WPF` + `Microsoft.Web.WebView2` + `Microsoft.Data.Sqlite` + Win32 P/Invoke (`RegisterHotKey`, `WH_KEYBOARD_LL`, `AddClipboardFormatListener`, `DwmGetWindowAttribute`/`SetWindowPos`, `GetExtendedTcpTable`, UI Automation, `SendInput`)
- **UI Frontend:** `React 18` + `TypeScript` + `Vite` + `Lucide Icons`

## Features
- **Root Launcher & `Ctrl+1..9` Quick Launch:** Fuzzy search with highlighted matches, pinned items, frecency ranking, installed Windows apps (Start Menu + UWP/MSIX via `IApplicationActivationManager` with alpha icons, Run as Admin, Uninstall), Steam/Epic game discovery, and fallback searches.
- **Task Switcher (`Alt+Tab` / `Alt+Shift+Tab`):** Replaces Windows `Alt+Tab` with visual window cycling, **`Alt+1..9`** direct jump to any open window, Pin Always on Top, Minimize, Close, Snap, Kill Process, or inspect in AppControl.
- **AppControl:** Live process monitor (CPU, RAM, TCP connections via `GetExtendedTcpTable`), Suspend/Resume (`NtSuspendProcess`/`NtResumeProcess`), Windows 11 Efficiency Mode (EcoQoS), priority control, Windows Firewall outbound block rules, live process events + optional read-only `app_data.db` integration, and Startup Manager.
- **Chrome Browser + In-Page Reader:** Search open Chrome tabs (focus or close), Top Sites, History, Bookmarks, Downloads, Extensions, and read live page headings/text/links via UI Automation.
- **Screen Capture HUD:** Region / Fullscreen / Window capture with floating preview and clipboard copy.
- **Clipboard History & Snippets:** Real-time monitor for text, links, colors, images, and file lists (with source app tracking, pin/delete, paste sequential), plus keyword auto-expansion snippets (`{date}`, `{time}`, `{datetime}`, `{clipboard}`, `{uuid}`, `{cursor}`).
- **Window Management (27 Layouts):** DWM-border-compensated tiling (`Left Half`, `Right Half`, `Almost Maximize`, `Thirds`, `Quarters`, `Next Display`, `Restore`, etc.).
- **Inline Calculator, Floating Notes, Emoji Picker, Color Eyedropper, Script Commands, Theme Studio & Backups:** All stored locally under `%LOCALAPPDATA%\nstart77\data.db`.
- **Built-in GitHub Self-Updater:** Automatic & on-demand update checks against GitHub Releases (`Check for Updates` command, tray menu, or **Settings → About**), SHA-256 verification, and one-click update & restart.
- **Full Home Folder File Indexer:** Background crawler indexes `%USERPROFILE%` (Home folder) + custom scopes to a local cache (`file_index.tsv`) with live indexing progress in File Search, Settings, and the launcher bar.
- **Winget & Chocolatey Package Installer:** Search software on Winget, Microsoft Store, and Chocolatey (automatic root-search fallback when an app isn't installed locally) with one-click install, upgrade, uninstall, and elevated install.
- **Custom Shortcuts & Key Remapper:** Remap any single key or shortcut globally in **Settings → Keyboard** (`CapsLock → Switch Input Language` enabled by default; `Shift+CapsLock` toggles real CapsLock).
- **Live Update & New-App Notifications:** Automatic periodic GitHub update notifications and real-time `FileSystemWatcher` detection when new runnable software shortcuts arrive on the device.
- **Google Drive Synced Search:** Auto-detects mounted Google Drive for Desktop drives and mirrored/custom sync folders, indexes metadata in the background without hydrating cloud-only files, filters by account/type, and opens `.gdoc`/`.gsheet`/`.gslides` web links.

## Install, Build & Release

### Windows Installer (End Users)
Download **`nstart77-v1.7.0-Setup.exe`** from [GitHub Releases](https://github.com/nirli-439/nstart77/releases) to install cleanly with Start Menu & Desktop shortcuts, Windows boot autorun (minimized in tray), and Windows Installed Apps uninstaller registration.

### From Source
```powershell
.\build.ps1
.\run.ps1
# Or install locally to %LOCALAPPDATA%\Programs\nstart77 with Start Menu, Desktop & autorun:
.\install.ps1
```

To publish a new GitHub Release (creates `Setup.exe` installer, standalone + `.NET 8` `win-x64` zips, and `SHA256SUMS.txt`):
```powershell
.\publish-release.ps1 -Version 1.7.0
```

> **Note:** Default launcher hotkey is `Alt+Space` (and solo `Win` key or `Alt+Tab` when enabled). If another app holds `Alt+Space`, **nstart77** automatically falls back to `Ctrl+Alt+Space`. All hotkeys and toggles are configurable in **Settings → General / Keyboard**.
