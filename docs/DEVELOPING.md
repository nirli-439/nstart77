# Developing nLaunch

Technical notes for building from source, writing plugins, and how the app is put together. For features, see the [README](../README.md).

## Build & install from source

Requires the **.NET 8 SDK**, **Node.js 18+** and the **WebView2 Runtime** (included with Windows 11).

```powershell
.\build.ps1      # build the frontend and the .NET host
.\run.ps1        # run from the build output
.\install.ps1    # install to %LOCALAPPDATA%\Programs\nLaunch or upgrade the existing install
```

Run search checks on Windows with Node 22.6+ and the .NET 8 SDK. The Herdr test uses a fake executable and never contacts an AI service.

```powershell
node --experimental-strip-types --test tests/launcher-search.mjs
dotnet run --project tests/AppSearchRegression -c Release
dotnet run --project tests/FileSearchRegression -c Release
dotnet run --project tests/HerdrPromptRegression -c Release
```

Build and smoke-test the installer, ZIP files and checksums locally with `-BuildOnly`. Omit that switch to publish to GitHub.

```powershell
.\publish-release.ps1 -Version X.Y.Z -BuildOnly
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

## Nova app-activity sources

Nova celebrates when an app it recognizes finishes something. It jumps holding a green check (an amber "!" when the app needs the user, a red "x" on failure) and shows the task in a thought cloud. Clicking the cloud runs the event's `OnOpen`. The code lives in `host/Services/Activity/`:

- `IActivitySource`: one class per app. It has `Start`/`Stop`, a cheap `IsAvailable()` (the app is installed and its own integration is enabled), and the `ActivityCompleted` event carrying an `ActivityEvent(Source, AppName, TaskTitle, Detail, Kind, OnOpen) { Key }`. `Kind` is `Done`, `NeedsInput` or `Failed`; `Key` identifies the thing that changed and is used for dedupe.
- `ActivityHub`: starts and stops sources to match the settings (re-checked every 10 s and right after a `novaActivity*` setting changes). It dedupes the same source + key + kind within 20 s, allows at most 8 events a minute, and hands events to `TipsAssistantService.Celebrate`. Nova queues them and collapses a pile-up into "3 tasks done". While tips are snoozed, the user is busy (fullscreen, presentation, quiet hours) or Nova is hidden, events become missed notes behind the badge instead.
- `HerdrActivitySource`: the reference implementation. It streams `herdr-core events --json` and falls back to polling `herdr-app ls`. It ignores the first snapshot and "working" blips shorter than `novaActivity.herdr.minWorkSeconds` (default 5). Its child process is tied to nstart77's lifetime through `ChildProcessJob`, a kill-on-close job object.

To add an app:

1. Create `host/Services/Activity/<App>ActivitySource.cs` implementing `IActivitySource`, with a short `Id` (e.g. `"docker"`) and a `DisplayName` (e.g. `"Docker builds"`). Treat the state you find on start as a baseline and never raise events for it. Kill every process you spawn in `Stop()`, and pass long-running ones to `ChildProcessJob.Add`. You may raise `ActivityCompleted` from any thread.
2. Register it in `ActivityHub.CreateDefault`: `hub.Register(new <App>ActivitySource(db));`.
3. No UI work is needed: its toggle (`novaActivity.<id>`, default on) appears under Settings → General → Nova automatically, because the list comes from `tips.activityStatus`.

Settings: `novaActivity` (master switch), `novaActivity.<id>` (per source), `novaActivityNeedsInput` and `novaActivitySound`, all on by default. To try it without any app, right-click Nova → **Preview done animation**, use the **Preview** buttons in Settings, or call the bridge method `tips.previewActivity` with `{ kind: "done" | "needsInput" | "failed" | "multi" }`.

## Nova notification chat

`Services/NotificationChatService.cs` reads Windows toasts with `UserNotificationListener` (this is why the host
targets `net8.0-windows10.0.19041.0`). `NotificationChanged` is not available to unpackaged apps, so it polls
`GetNotificationsAsync` once a second and diffs by id. New toasts become bubbles in `Windows/NovaChatWindow.cs`,
anchored to Nova's mascot (`TipsAssistantWindow.ScreenRect()`).

"Replace Windows Pop-ups" sets `ShowBanner=0` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\<AUMID>`
for every app except system / Phone Link / alarm toasts. The originals are saved in the `notifChatBannerBackup`
setting and restored when the option is turned off, the feature is disabled, or the app quits. Bridge: `notifChat.*`.
