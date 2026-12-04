# Changelog

All notable changes to **nstart77** are documented here.
This project follows [Semantic Versioning](https://semver.org/).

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

[1.16.0]: https://github.com/nirli-439/nstart77/compare/v1.15.0...v1.16.0
