<p align="center">
  <img src="docs/images/icon.png" alt="nstart77 app icon" width="96" height="96" />
</p>

<h1 align="center">nstart77</h1>

<p align="center">
  <strong>A fast, 100% local command launcher, Alt+Tab task switcher, window manager, clipboard history &amp; AppControl suite for Windows.</strong>
</p>

<p align="center">
  <a href="https://github.com/nirli-439/nstart77/releases/latest">
    <img src="https://img.shields.io/github/v/release/nirli-439/nstart77?style=for-the-badge&color=FF6363" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/.NET%208%20WPF-WebView2-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8 WPF + WebView2" />
  <img src="https://img.shields.io/badge/React%2018-TypeScript-61DAFB?style=for-the-badge&logo=react&logoColor=black" alt="React 18 + TypeScript" />
  <img src="https://img.shields.io/badge/100%25%20Local-SQLite-34D399?style=for-the-badge&logo=sqlite&logoColor=white" alt="100% Local SQLite" />
</p>

<p align="center">
  <img src="docs/images/hero-launcher.jpg" alt="nstart77 Main Launcher and Inline Currency Converter" width="100%" />
</p>

<p align="center">
  <img src="docs/images/christmas-update.jpg" alt="nstart77 Christmas Theme, Snowfall Overlay, Capture HUD & Floating Toast Notification" width="100%" />
</p>

---

## Why nstart77?

**nstart77** brings a Raycast-inspired, keyboard-first productivity workflow natively to Windows — built with **.NET 8 WPF + WebView2 + SQLite** and **React + TypeScript**. Everything runs locally on your machine with zero cloud accounts, zero telemetry, and instant startup from the system tray.

---

## Examples of What You Can Do

| Try typing / pressing… | What happens |
| :--- | :--- |
| `Alt+Space` (or `Win`) | Opens the launcher instantly anywhere in Windows |
| `vscode` → `Enter` (or `Ctrl+1..9`) | Fuzzy-launches installed apps, MSI shortcuts, UWP/Store apps, and Steam/Epic games |
| `$100` or `100 usd to ils` | Converts live currencies inline and copies the result with `Enter` |
| `(1920 * 0.75) + 48` or `time in tokyo` | Evaluates math, percentages, unit conversions, and world timezones right in the search bar |
| `g explain windows handles` | Sends a quick prompt straight to the Gemini Desktop popup |
| `> ipconfig` or `> git status` | **Instant Shell Runner** — runs PowerShell inline and shows formatted output (`Ctrl+Enter` copies output) |
| `timer 5m tea` | Starts a live background countdown timer with chime alert & footer countdown pill |
| `Alt+Tab` → `Alt+1..9` | Visual task switcher with instant jump, Pin Always on Top, Snap, Close, or Kill Process |
| `Alt+Shift+V` | Opens **Clipboard History** (text, images, links, colors, files) with instant preview & sequential paste |
| `Alt+Shift+N` | Opens **Floating Notes** scratchpad stored locally in SQLite |
| `Search Files` / `Search Google Drive` | Searches indexed Home folder files and mounted Google Drives (`Ctrl+I` ignores a folder) |
| `vlc` (when not installed) | Automatically offers **Winget & Chocolatey** results for one-click install or upgrade |
| `CapsLock` | Switches input language globally (`Shift+CapsLock` toggles real CapsLock) |
| Hover any result → `Enter` | Mouse hover updates selection so `Enter` runs the item under your cursor |

---

## Core Modules

<p align="center">
  <img src="docs/images/features-showcase.jpg" alt="nstart77 Core Modules: Task Switcher, Clipboard History, Window Management, AppControl" width="100%" />
</p>

### 1. Root Launcher & Quick Launch
- **Fuzzy Search & Frecency Ranking:** Finds Start Menu apps (including MSI advertised shortcuts), UWP/MSIX Store apps with crisp alpha icons, Steam/Epic games, commands, snippets, quicklinks, scripts, and notes.
- **`Ctrl+1..9` Instant Launch:** Jump straight to any of the top 9 results without pressing arrows.
- **Action Panel (`Ctrl+K`):** Run as Administrator, Reveal in Explorer, Pin to Top, Configure Alias/Hotkey, or Uninstall directly from the launcher.

### 2. Visual Task Switcher (`Alt+Tab`)
- Replaces Windows `Alt+Tab` with a searchable, visual window switcher.
- Press **`Alt+1..9`** to focus any open window directly, or pin Always on Top, minimize, snap, close, kill process, or inspect the app in **AppControl**.

### 3. Clipboard History & Snippets
- Real-time clipboard monitor for **text, images, links, hex colors, and file lists** with source-app tracking, pinning, OCR/preview, and sequential paste.
- **Keyword Auto-Expansion Snippets** supporting dynamic placeholders like `{date}`, `{time}`, `{datetime}`, `{clipboard}`, `{uuid}`, and `{cursor}`.

### 4. Window Management (27 Layouts)
- DWM-border-compensated window tiling: *Left Half, Right Half, Center Half, Almost Maximize, Thirds, Quarters, Next Display, Restore*, and more — each bindable to a global hotkey.

### 5. AppControl Suite
- Live per-app process monitor with CPU, RAM, and active TCP connections (`GetExtendedTcpTable`).
- **Suspend / Resume** (`NtSuspendProcess` / `NtResumeProcess`), **Windows 11 Efficiency Mode (EcoQoS)**, process priority, **Windows Firewall outbound block rules**, live process events, and Startup Manager.

---

## File Search, Google Drive & Package Manager

<p align="center">
  <img src="docs/images/search-packages.jpg" alt="nstart77 File Search, Google Drive Search, and Winget / Chocolatey Package Manager" width="100%" />
</p>

- **Full Home Folder File Indexer:** Background crawler indexes `%USERPROFILE%` + custom scopes to a local cache (`file_index.tsv`) with live progress and instant preview. Press `Ctrl+I` on any result to ignore its folder.
- **Google Drive Synced Search:** Auto-detects mounted Google Drive for Desktop drives and custom sync folders, indexes metadata without hydrating cloud-only files, filters by account/file type, and opens `.gdoc` / `.gsheet` / `.gslides` web links.
- **Winget & Chocolatey Installer:** Search Winget, Microsoft Store, and Chocolatey packages (with automatic root-search fallback when an app isn't installed locally) for one-click install, upgrade, uninstall, or elevated install.
- **Chrome Browser + In-Page Reader:** Search open Chrome tabs (focus or close), Top Sites, History, Bookmarks, Downloads, Extensions, and read live page headings/text/links via Windows UI Automation.
- **Built-in Utilities:** Screen Capture HUD (Region / Fullscreen / Window), Color Eyedropper, Emoji & Symbols Picker, Dictionary, Google Translate, Script Commands (`.ps1`, `.bat`, `.py`, `.js`), Pomodoro Focus Timer, Typing Practice, Theme Studio, and GitHub Self-Updater.
- **New Built-in Extensions (`v1.13.0`):**
  - **Network & Ports Inspector:** Scan live listening TCP/UDP ports, open `http://localhost:<port>`, kill the process owning any port (`Ctrl+X`), and copy Local/Public IP in one press.
  - **Developer Tools:** Split-pane JSON Pretty/Minify, JWT Decoder (header, payload & expiration status), SHA-256 / SHA-1 / SHA-512 hashes, Unix Timestamp ↔ Date, Base64/URL encode/decode, Case converters (`camelCase`, `snake_case`, `kebab-case`, `PascalCase`), and UUID/Password generators — automatically reading your clipboard or search query.
  - **GitHub Search:** Search GitHub repositories live with stars & language badges, open Issues/PRs, or copy `git clone` with `Ctrl+C`.
  - **World Clock:** Live multi-city world clock with day/night indicators and one-press time / ISO-8601 copy.
  - **Windows Services:** Search, Start, Stop, and Restart Windows Services with UAC elevation support.
  - **VS Code & Git Projects Switcher:** Auto-discovers recent VS Code, Cursor & Windsurf workspaces plus local Git repositories with active branch badges (`Enter` opens in VS Code, `Ctrl+T` in Windows Terminal, `Ctrl+E` in Explorer).
  - **System Dashboard & Media Controls:** Live RAM, Disk, Battery, and Uptime telemetry plus global `Play/Pause`, `Next Track`, and `Previous Track` commands.
  - **Quick Timers:** Run multiple simultaneous countdown timers (`timer 5m tea`) with a live footer pill and audio chime alert.
  - **Visual Plugin Builder:** Create custom `shell`, `url`, `http`, or `script` plugins directly inside the **Store** UI — zero JSON editing required, with live `FileSystemWatcher` hot-reload on `%LOCALAPPDATA%\nstart77\extensions`.
  - **Docker & WSL Manager:** Start, stop, restart, or open an interactive shell (`Ctrl+T`) in Docker containers, and launch or terminate WSL Linux distros.
  - **SSH Quick Connect:** Parses `~/.ssh/config` and launches instant SSH sessions in Windows Terminal (`Enter`) or copies `ssh <host>` (`Ctrl+C`).
  - **Environment Variables & PATH Explorer:** Search User & System environment variables and detect broken/missing `PATH` directories.
  - **Smart Text Transform:** Sort, deduplicate, trim, extract URLs/emails/IPs, strip HTML, convert lines to JSON, slugify, and copy or paste directly (`Ctrl+Enter`).

---

## Plugin & Extension Ecosystem

Open **Store** inside `nstart77` to enable/disable built-in extensions, install **one-click Starter Packs** (*Dev Utilities*, *Web Search Pack*, *Windows Power Tools*), or **Install from GitHub / URL** (`owner/repo`, `extension.json` URL, or `.zip` archive).

Custom plugins live in `%LOCALAPPDATA%\nstart77\extensions\<your-plugin>\extension.json` and support:
- **Command Kinds:** `script` (`.ps1`, `.py`, `.js`, `.bat`), `shell` (inline PowerShell), `http`, and `url`
- **Output Modes:** `toast`, `copy` (copies stdout to clipboard), `output` (full formatted output viewer with JSON pretty-print & re-run), and `list` (dynamic JSON array rendered as a native searchable launcher list!)
- **Dynamic Placeholders:** `{query}` (inline prompt) and `{clipboard}` (current clipboard text)

```json
{
  "id": "my-custom-plugin",
  "name": "My Custom Plugin",
  "version": "1.0.0",
  "category": "Developer",
  "icon": "terminal",
  "commands": [
    {
      "id": "public-ip",
      "title": "Copy Public IP",
      "kind": "http",
      "mode": "copy",
      "command": "https://api.ipify.org"
    },
    {
      "id": "env-browser",
      "title": "Browse Environment Variables",
      "kind": "shell",
      "mode": "list",
      "command": "Get-ChildItem Env: | ForEach-Object { [PSCustomObject]@{ title=$_.Name; subtitle=$_.Value; tag='ENV'; copy=$_.Value } } | ConvertTo-Json -Compress"
    }
  ]
}
```

---

## Default Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Alt+Space` *(fallback: `Ctrl+Alt+Space`)* | Toggle nstart77 Launcher |
| `Ctrl+1` .. `Ctrl+9` | Quick-launch result #1–#9 |
| `Ctrl+K` | Open Action Panel for selected item |
| `Ctrl+,` | Open Settings |
| `Alt+Tab` / `Alt+Shift+Tab` | Open Task Switcher (`Alt+1..9` to jump) |
| `Alt+Shift+V` | Open Clipboard History |
| `Alt+Shift+N` | Open Floating Notes |
| `CapsLock` / `Shift+CapsLock` | Switch input language / Real CapsLock |

> All hotkeys, key remaps, compact mode, themes, currencies, and ignored folders are configurable in **Settings (`Ctrl+,`)**.

---

## Installation

### Windows Installer (Recommended)
1. Download **`nstart77-v1.15.0-Setup.exe`** from [GitHub Releases](https://github.com/nirli-439/nstart77/releases/latest).
2. Run the installer — it sets up Start Menu & Desktop shortcuts, optional Windows startup (minimized to tray), and standard Windows Apps & Features uninstaller registration.
3. Future updates can be installed in one click via **Check for Updates** or **Settings → About** (with SHA-256 verification).

### Build & Install from Source
Requires **.NET 8 SDK**, **Node.js 18+**, and **WebView2 Runtime** (pre-installed on Windows 11).

```powershell
# Build frontend + .NET 8 WPF host
.\build.ps1

# Run directly from build output
.\run.ps1

# Or install cleanly to %LOCALAPPDATA%\Programs\nstart77 with shortcuts & autorun
.\install.ps1
```

To package and publish a GitHub Release (`Setup.exe`, standalone + framework-dependent zips, and `SHA256SUMS.txt`):
```powershell
.\publish-release.ps1 -Version 1.15.0
```

---

## Architecture

- **Native Windows Host:** `.NET 8 WPF` + `Microsoft.Web.WebView2` + `Microsoft.Data.Sqlite` + Win32 P/Invoke (`RegisterHotKey`, `WH_KEYBOARD_LL`, `AddClipboardFormatListener`, `DwmGetWindowAttribute` / `SetWindowPos`, `GetExtendedTcpTable`, `MsiGetShortcutTargetW`, UI Automation, `SendInput`).
- **Frontend UI:** `React 18` + `TypeScript` + `Vite` + `Lucide Icons`.
- **Local Data:** Stored locally in `%LOCALAPPDATA%\nstart77\data.db`.
