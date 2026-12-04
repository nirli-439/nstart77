# Developing nstart77

Technical notes for building from source, writing plugins, and how the app is put together. For features, see the [README](../README.md).

## Build & install from source

Requires the **.NET 8 SDK**, **Node.js 18+** and the **WebView2 Runtime** (included with Windows 11).

```powershell
.\build.ps1      # build the frontend and the .NET host
.\run.ps1        # run from the build output
.\install.ps1    # install to %LOCALAPPDATA%\Programs\nstart77 with shortcuts and autorun
```

Publishing a GitHub release (Setup.exe, standalone and framework-dependent zips, SHA256SUMS.txt):

```powershell
.\publish-release.ps1 -Version X.Y.Z
```

## Architecture

- **Host:** .NET 8 WPF + WebView2 + SQLite, with Win32 interop for hotkeys, the keyboard hook, clipboard listening, window placement, TCP tables and UI Automation.
- **UI:** React 18 + TypeScript + Vite, talking to the host via `callBridge('namespace.method')`.
- **Data:** stored locally in `%LOCALAPPDATA%\nstart77\data.db`. Password-manager search indexes hold metadata only and are encrypted with DPAPI.

## Plugins

Custom plugins live in `%LOCALAPPDATA%\nstart77\extensions\<your-plugin>\extension.json` and are hot-reloaded. You can also create them visually from **Store** inside the app, or install from GitHub (`owner/repo`), a URL or a `.zip`.

- **Command kinds:** `script` (`.ps1`, `.py`, `.js`, `.bat`), `shell` (inline PowerShell), `http`, `url`
- **Output modes:** `toast`, `copy`, `output` (formatted viewer) and `list` (a JSON array rendered as a searchable list)
- **Placeholders:** `{query}` and `{clipboard}`

```json
{
  "id": "my-custom-plugin",
  "name": "My Custom Plugin",
  "version": "1.0.0",
  "category": "Developer",
  "icon": "terminal",
  "commands": [
    { "id": "public-ip", "title": "Copy Public IP", "kind": "http", "mode": "copy", "command": "https://api.ipify.org" },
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
