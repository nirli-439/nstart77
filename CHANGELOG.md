# Changelog

All notable changes to **nstart77** are documented here.
This project follows [Semantic Versioning](https://semver.org/).

## [1.17.0] - 2026-12-04

### Added
- **Ask ChatGPT** and **Ask Claude** search fallbacks. Type `gpt <prompt>` or `claude <prompt>` (or `cl <prompt>`) to send straight to them.
- **Launching spinner:** a row shows a spinner while its app starts, so you know the click registered.

### Changed
- **Screenshot preview redesigned:** smaller, sits next to the taskbar clock, and closes itself after 30 seconds with a circular countdown. The countdown pauses while you hover; pin it to keep it open.
  - Click the thumbnail to open the editor (draw, arrow, highlight, text, redact).
  - Shortcuts: `Esc` close · `Ctrl+C` copy · `Ctrl+S` save · `E`/`Enter` edit · `T` OCR · `O` open · `P` pin · `Del` delete.
  - Taking a new screenshot replaces the previous preview instead of stacking another one.
- **Single click launches** a result. Double-click is no longer needed.
- **Denser results list:** 34px rows with tighter section spacing, so more results fit.
- **Search fallback order:** Google first, then Gemini, ChatGPT and Claude.
- **File indexing runs on a schedule:** no full disk rescan on every startup. The index refreshes in the background only when it's older than the chosen interval (default 6 hours; set it in *Settings → File Search*, or choose Manual only). Scans run at Windows background CPU and disk priority with short pauses, so they don't slow the system.

### Fixed
- Apps sometimes opened behind other windows and looked like they hadn't launched. Launched apps now come to the front.
- Pressing `Enter` sometimes did nothing after the results list shrank, because the selection pointed past the end of the list.
- Quick repeated clicks or `Enter` presses could launch an app twice.
- The tray icon stayed hidden in the Windows 11 overflow menu. "Always show" is now retried until Windows registers the icon.

## [1.16.0] - 2026-12-04

### Added
- **Capture HUD + OCR** replaces the Windows Snipping Tool on `Win+Shift+S` and `PrtSc`.
- **Capture Markup & Annotator:** Pen, Highlighter, Arrow, Box, Text and Redact tools.
- **Capture preview window** redesigned, with a delete button.
- **CapsLock language switcher:** suggestion banner, its own Settings toggle and a root command.
- **CapsLock Behavior presets:** Win+Space, Alt+Shift, Ctrl+Shift, Escape, custom and more.
- **Right-click** opens the Actions menu in applications and in every view.
- **Christmas edition:** lightweight snowfall overlay on the launcher and a redesigned holiday app icon.
- **New toast notifications** replace the old tray balloon pop-ups.
- **React error boundary**, so a UI error no longer leaves a blank window.

### Changed
- The secondary launcher hotkey is now optional, and you can turn it off when using the Win key.
- The Alt+Space conflict banner is hidden when the Win key Start Menu replacement is on.
- Starting the app manually now shows the launcher; `install.ps1` launches it detached.
- The animated loading overlay stays visible while WebView2 starts, retries and recovers from crashes, and only hides once the page has drawn.

### Fixed
- WebView2 out-of-memory crashes: automatic recovery and a new Low memory mode.
- A CPU and RAM leak in `AppControlService`.
- Blank or gray WebView2 windows (Settings, Main, Capture preview).
- Win key Start Menu suppression, and Low memory mode not applying to every window.
- Toggling the launcher while it was still pre-warming.
- The launcher closing during WebView2 startup (longer deactivate grace window).
- Overlapping buttons in the Capture preview window.
- More robust WebView2 recovery, bridge error handling and hook diagnostics in all windows.

## Earlier releases

Release notes for 1.0.0 – 1.15.0 are on the [GitHub Releases page](https://github.com/nirli-439/nstart77/releases):
[1.15.0](https://github.com/nirli-439/nstart77/releases/tag/v1.15.0) (2026-11-28) ·
[1.12.0](https://github.com/nirli-439/nstart77/releases/tag/v1.12.0) ·
[1.11.0](https://github.com/nirli-439/nstart77/releases/tag/v1.11.0) ·
[1.10.1](https://github.com/nirli-439/nstart77/releases/tag/v1.10.1) ·
[1.10.0](https://github.com/nirli-439/nstart77/releases/tag/v1.10.0) ·
[1.9.0](https://github.com/nirli-439/nstart77/releases/tag/v1.9.0) ·
[1.8.2](https://github.com/nirli-439/nstart77/releases/tag/v1.8.2) ·
[1.8.1](https://github.com/nirli-439/nstart77/releases/tag/v1.8.1) ·
[1.8.0](https://github.com/nirli-439/nstart77/releases/tag/v1.8.0) ·
[1.7.0](https://github.com/nirli-439/nstart77/releases/tag/v1.7.0) ·
[1.6.0](https://github.com/nirli-439/nstart77/releases/tag/v1.6.0) ·
[1.5.0](https://github.com/nirli-439/nstart77/releases/tag/v1.5.0) ·
[1.4.0](https://github.com/nirli-439/nstart77/releases/tag/v1.4.0) ·
[1.3.0](https://github.com/nirli-439/nstart77/releases/tag/v1.3.0) ·
[1.2.0](https://github.com/nirli-439/nstart77/releases/tag/v1.2.0) ·
[1.1.0](https://github.com/nirli-439/nstart77/releases/tag/v1.1.0) ·
[1.0.0](https://github.com/nirli-439/nstart77/releases/tag/v1.0.0) (2026-11-27)

[1.17.0]: https://github.com/nirli-439/nstart77/compare/v1.16.0...v1.17.0
[1.16.0]: https://github.com/nirli-439/nstart77/compare/v1.15.0...v1.16.0
