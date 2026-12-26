# Changelog

All notable changes to **nLaunch** (formerly **nstart77**) are documented here.
This project follows [Semantic Versioning](https://semver.org/).

## [1.32.0] - 2026-12-26

### nstart77 is now nLaunch

- Type `cmd dir /b` or `cmd` followed by your own command and press Enter. A new Command Prompt window runs the command and stays open. Use `command` to filter launcher commands.
- New Windows installations use the `nLaunch` program folder.
- The launcher, tray, Settings and installer use the new name. The executable and data folder retain their existing names to preserve updates, settings and shortcuts.
- Start a fresh local Herdr space from the search bar. Type `codex`, `agy`, `claude` or `gemini` followed by a task, then press Enter. Ctrl+O lets you choose a project folder. Works in Simple mode.
- Apps, files and folders now share a ranked results list. Search by executable name, path, alias or extension. Exact names beat loose matches, and file results refresh when indexing finishes.
- Custom application folders include portable executables. Renaming or deleting a shortcut refreshes the list.
- File Search drops stale results while typing. Enter on an empty list no longer starts a reindex.

## [1.31.4] - 2026-12-18

### Fixed
- The Win key no longer stops opening the launcher after a while. Windows silently removes a keyboard hook that answers too slowly once (a busy moment, resume from sleep); nstart77 now notices keystrokes the hook missed and installs it again.

### Changed
- Win key and the Start button open the launcher where the Start menu opens: just above the taskbar, at the start of it or centered, following where the Start button is (Windows 11 and Windows 10 style / ExplorerPatcher taskbars).
- The Start button shows the nstart77 icon while "Replace Start Menu" is on. Left-click opens the launcher, right-click keeps the Win+X menu. Hidden while a full-screen app is in front or the taskbar is hidden.

## [1.31.3] - 2026-12-18

### Changed
- **Simple mode also trims Settings and hotkeys.** Settings shows 11 pages instead of 35: General, Launcher, Shortcuts, Keyboard, Advanced, About, Applications, Games, Calculator, Clipboard History and File Search. The Floating Notes (Alt+Shift+N) and Dictation hotkeys are not registered, and Ctrl+Shift+Esc opens Windows Task Manager again. The launcher hotkey, the clipboard hotkey and Win+V stay. Hotkeys follow a change of Simple mode after a restart.

## [1.31.2] - 2026-12-18

### Changed
- **Simple mode, on by default.** The launcher is now a fast search for programs and files, plus clipboard history, the calculator, the Alt+Tab switcher and Kill Process. Every other feature is hidden from search, including extensions, window snapping layouts, AI rows, notes, snippets, quicklinks, Nova and Windows Settings shortcuts. Google is the only web fallback. In the background, Nova, the notification chat, snippet expansion, Google Drive indexing and Downloads Stack no longer start. Nothing is deleted: Settings → General → **Simple Mode** brings everything back (background features return after a restart).
- **File search skips developer clutter.** Folders whose names start with a dot (.codex, .vscode, .claude…) and Python/test/build caches are no longer indexed. A code project (a folder with .git, package.json, pyproject.toml, a .sln/.csproj and so on) is indexed as just its folder, so you can still find and open it by name. On a typical developer machine the index shrinks from about 143,000 entries to about 9,000, and a full rebuild takes about 20 seconds. The existing index rebuilds once with the new rules, by itself.

### Added
- **Matching files in the main search.** Type two or more letters and up to 5 matching files and folders from the file index appear under the other results. Enter opens one, and the Actions menu has Show in Explorer and Copy Path. To turn it off, go to Settings → File Search → Show Files in Main Search.

## [1.31.1] - 2026-12-18

### Fixed
- **The launcher could open as an empty frame.** It now shows its loading screen until the interface has painted, instead of a blank window.
- If the interface stops responding or comes up empty, it reloads by itself the next time the launcher opens. A frozen page is restarted in a fresh process.
- A problem while setting up the interface (for example a missing data folder) no longer leaves the launcher empty until nstart77 restarts: it retries.
- The faster page loading from 1.31.0 could occasionally stall the first load for up to 20 seconds. It now fails the lookup without any connection, keeping the speed-up.
- Desktop widgets (sticky notes) reload after their page crashes instead of staying blank.

### Performance
- **The first open after startup no longer stutters.** The launcher used to be hidden at startup before it had drawn once, so the first open stalled for about 0.7 s while it painted. It now finishes that first paint in the background. The first frame now shows in about 50 ms.
- **Removed the falling-snow overlay.** It ran 23 animated layers whenever the launcher was open. CPU use with the launcher open and idle dropped from about 10% of a core to almost nothing.

## [1.31.0] - 2026-12-17

### Added
- **Nova's notification chat — your Windows notifications, as chat bubbles.** Notifications from your apps (Slack, Outlook, WhatsApp, ChatGPT…) now pop up as chat bubbles next to Nova instead of the Windows pop-up.
  - Each bubble shows the app's icon, the sender and the message; Hebrew and other right-to-left text reads right-to-left.
  - Messages from the same sender join one bubble ("2 new"), like a chat thread. Up to 4 bubbles stack beside Nova and fade after a few seconds (longer for long messages; hovering keeps them).
  - Click a bubble to open the app. Hover for **Open**, **Mute** (no more bubbles from that app), **Chat** and **✕**. Nova does a little hop when one arrives.
  - **Notification chat panel:** click **Chat** (or Nova's badge, or *Notification chat* in Nova's right-click menu) to see today's notifications as a conversation, grouped by app. **Copy**, **Mute app**, **Dismiss** (also removes it from Windows' Notification Center) and **Clear all**.
  - In fullscreen apps, presentations or Do Not Disturb, nothing pops up: Nova's badge counts what came in.
  - **Root search:** type `notifications` to open the chat, or search a sender or text to find a recent notification (Enter opens the app; Copy / Dismiss in Ctrl+K).
  - **Settings → General → Nova:** Notification Chat on/off, **Preview**, **Open Chat**, **Replace Windows Pop-ups**, and your muted apps (click to unmute).
- **Replace Windows Pop-ups (on by default):** Windows' own notification banners are turned off per app, so only Nova's bubbles show. Notifications still land in Windows' Notification Center. System alerts, Phone Link and alarms keep their Windows pop-up, since they can have buttons. Your original settings are restored when you turn this off or quit nstart77.
- **Add-ons (Settings → Add-ons):** Task Manager and Clipboard Manager in their own windows, Keep Awake, Downloads Stack and Mister DM.
- **nFence commands:** search **nFence** to open it, show or hide your desktop fences, create a fence, or download nFence.

### Performance
- **Startup is more than twice as fast.** Page loads no longer wait about 2 seconds for a network lookup of the app's internal addresses (this also affected Settings, Notes and Add-ons), the browser process starts in parallel with the services, and the file index is read in the background.
- **Much less memory.** The file index takes about a quarter of the memory it did. Settings, Notes and Task Manager free their page after 5 minutes closed, and the launcher loads each view the first time it is opened.
- File search is faster, and keeps serving complete results while a re-index is running.
- Indexing progress no longer re-renders hidden windows. Snowfall is off when Windows animation effects are turned off.

### Fixed
- The launcher recovers by itself when the WebView2 browser process dies. Before, it stayed dead until nstart77 was restarted.
- A restart of WebView2's graphics process no longer reloads the page.

## [1.30.8] - 2026-12-05

### Removed
- Removed the built-in CapsLock remapping, physical-key handling, feedback, onboarding prompt and launcher command.
- Existing CapsLock overrides are removed from app settings. CapsLock passes directly to Windows; Windows keyboard settings are unchanged.

## [1.30.7] - 2026-12-05

### Fixed
- When Windows disables CapsLock using a system scan-code mapping, nstart77 executes the selected CapsLock action from physical raw input instead of waiting for a missing normal key event.
- Default mode and Shift+CapsLock restore normal CapsLock behavior through generated input while nstart77 runs.
- Keyboard diagnostics identify the Windows disable mapping explicitly. Windows registry settings are not modified.

## [1.30.6] - 2026-12-05

### Performance
- Startup search uses a persisted app catalog immediately while a single shared scan updates it in the background.
- Games, scripts, notes, snippets and other sources populate independently after search is interactive.

### Added
- Independent raw-keyboard diagnostics detect physical CapsLock even when the remapping hook misses it, show feedback and restart the hook.
- Keyboard settings display raw-input and hook event counts and include an explicit on-screen feedback test.
- Startup diagnostics record when search becomes interactive; keyboard diagnostics record event counts without retaining typed text.

## [1.30.5] - 2026-12-05

### Fixed
- Settings use the composition-based WebView2 control so the browser cannot cover the native loading screen.
- Settings show visible startup-stage progress from 0% to 100%, including when decorative splashes are disabled.
- Reopening Settings keeps the loader visible until the cached page has painted; stalled startup exposes a retry button.
- Frozen desktop capture uses native GDI flags for layered popups, avoiding the invalid flag combination rejected by Graphics.CopyFromScreen.

### Added
- `--settings=keyboard` opens Settings directly; `--debug-startup` records loading stages and elapsed time to `settings-startup.log`.

## [1.30.4] - 2026-12-05

### Added
- Physical CapsLock presses show an on-screen message with the detected key and action result. Feedback can be disabled in Keyboard settings.
- Language-switch feedback checks whether the target application's input language actually changed, and reports ineffective shortcuts.
- Keyboard diagnostics update immediately on key presses; `--debug-keyboard` records CapsLock-only diagnostics to `keyboard-debug.log`.
- Clicking the CapsLock selector explains automatic saving, and applying a mapping shows a confirmation toast.

### Performance
- Each window loads its own JavaScript instead of importing every app at startup.
- Settings load application lists, games, indexing status and other page data when their page is opened.
- Settings reveal their content after saved preferences have painted, without a fixed startup delay.
- Background index updates and unrelated preference changes no longer repeatedly refresh inactive settings content or Nova activity status.

## [1.30.3] - 2026-12-05

### Fixed
- Settings show saving, saved and failure feedback after the desktop host responds; pending edits no longer disappear during settings broadcasts.
- CapsLock settings restart the keyboard listener when applied, clearing stuck recording or pause state.
- CapsLock events generated by keyboard utilities are accepted while the app's own generated keystrokes remain excluded.

### Added
- Keyboard settings include a CapsLock test box, detected press count, action/error feedback, restart button, and restore-normal-CapsLock button.

## [1.30.2] - 2026-12-05

### Fixed
- Area capture now freezes the desktop before opening the selection overlay, preserving popup windows and menus in the saved image and OCR input.
- Screenshot selection uses physical screen coordinates for scaled displays and monitors with negative origins.
- Keyboard interception runs on a dedicated message loop so busy UI work cannot stall CapsLock remaps.

## [1.30.0] - 2026-12-04

### Added
- **Nova celebrates when your apps finish.** When a Herdr agent finishes a task, Nova crouches, jumps holding a green ✔, lands with a happy bounce and shows a thought cloud with the task name ("Done, Nir!" · task · "Claude Code · Herdr"). Click the cloud to jump to that agent.
  - When an agent is waiting for your approval or answer, Nova hops with an amber **!** ("Claude Code needs you"). Errors show a red ✕.
  - Several finishing at once are grouped ("3 tasks done!"). During fullscreen or snooze, they wait behind Nova's badge instead.
  - Built as pluggable "activity sources": Herdr is the first, and more apps will follow. See docs/DEVELOPING.md.
  - **Settings → Nova:** app activity on/off, per-app switches, "needs input" alerts, sound, and a **Preview** button (also in Nova's right-click menu: *Preview done animation*).
- **Downloads Stack built in.** nstart77 now includes [Downloads Stack](https://github.com/nirli-439/DownloadsStack) (your Downloads folder one click away, Mac-style) by default.
  - It's installed automatically on first run (or an existing install is adopted), starts with Windows, and checks for updates daily.
  - Search **Downloads Stack** to open it; **Settings → Downloads Stack** has install / update / uninstall and on/off.
  - Windows doesn't let apps pin themselves, so Nova shows the one click to pin it: right-click **Downloads Stack** in Start → **Pin to taskbar**.
  - The Setup installer has an **Include Downloads Stack** checkbox (on by default).

### Fixed
- **Pin to Taskbar** no longer hangs on Windows builds where the shell pin call never returns; it falls back to the hint after 8 seconds.

## [1.29.0] - 2026-12-04

### Added
- **Pin to Taskbar / Unpin from Taskbar** in the right-click (Ctrl+K) menu of app results. The label follows whether the app is actually pinned (shortcuts, Store apps and Chrome web apps are detected).
  - Windows 11 doesn't let other programs pin to the taskbar on their own, so **Pin to Taskbar** opens the app and Nova shows you the one click to pin it from its taskbar icon. If a future Windows build allows direct pinning, nstart77 uses it automatically.
  - **Unpin from Taskbar** tries to unpin directly and falls back to the same quick hint if Windows refuses.

## [1.28.0] - 2026-12-04

### Added
- **Hebrew-first dictation.** The default speech model is now the **ivrit.ai** Hebrew model (a Whisper large-v3-turbo fine-tuned on Hebrew, Apache-2.0, ~1.6 GB, one-time download), and Hebrew is the default language. In tests, Hebrew word errors dropped from 22–44% (tiny model) to about 4–6%.
- **Pick any language:** Settings → Dictation lists every Whisper language (עברית, English and Auto at the top). The dictation pill has an **HE / EN / AUTO** chip to switch on the fly.
- **Custom words:** add names and terms so they're spelled right.
- **GPU acceleration (Vulkan)** with automatic CPU fallback: the large Hebrew model transcribes live in ~0.4 s per pass on a GPU. Settings shows whether GPU or CPU is active. The very first GPU run can take ~30 s while the driver warms up.
- **Auto-stop on silence** (off / 2 / 3 / 5 s).
- **Voice commands:** "שורה חדשה" / "new line", "פסקה חדשה" / "new paragraph", "נקודה" / "period", "פסיק" / "comma", "סימן שאלה" / "question mark".
- More model choices: Turbo (compact, 574 MB) and Small (compact, 190 MB). Downloads resume if interrupted.

### Improved
- **Stopping:** keeps listening 350 ms after you stop so the last word isn't cut; only the final unconfirmed bit is re-transcribed, so text appears almost instantly; the stop sound is no longer recorded; nothing gets pasted twice.
- **Spacing and punctuation:** single spaces, no space before punctuation, numbers like 1,000 / 10:30 stay intact, gershayim (צה"ל) and maqaf kept tight, and a leading space is added only when you continue after existing text.
- Silence fillers Whisper likes to invent ("תודה רבה", "תודה שצפיתם", "Thanks for watching", subtitle credits) are removed.

## [1.27.0] - 2026-12-04

### Added
- **Built-in dictation, fully offline (open-source Wispr Flow alternative).** Press **Alt+H** in any text box and talk.
  - A small pill shows a live sound wave, a timer and your words as you speak; press Alt+H again (or ✓) and the text is inserted where your cursor was. **Esc** or ✕ cancels.
  - Runs on your own PC with open-source **Whisper** (whisper.cpp via Whisper.net) — nothing is sent to the cloud. Hebrew and English, auto-detected.
  - Toggle mode (press to start / stop) or push-to-talk (hold, release to insert).
  - **Settings → Dictation:** hotkey, mode, language, microphone, sounds, optional live typing, a test box, and one-click model download (tiny / base / small / large-v3-turbo; base ≈ 142 MB is the default).
  - Also as **Start Dictation** in search and a Dictation switch in the tray menu.
- **Nova knows your name.** On first run Nova asks what to call you (or skip). It greets you by name by time of day (in Hebrew for Hebrew names), uses it in some tips and notifications, and the launcher shows a subtle "Good evening, …" above suggestions.
- **More Nova personality:** varied greetings, rare light remarks (late night, Friday, weekend), and celebrations for day streaks, launch milestones and first uses of features. Turn it down with **Settings → Nova Personality**; change your name in Settings or from Nova's right-click menu.

### Removed
- The Gemini voice assistant on Alt+H (from 1.25.0). Alt+H is now local dictation.

## [1.26.0] - 2026-12-04

### Added
- **Herdr integration.** Your Herdr spaces and agents now appear in search.
  - Type a space name, or just `herdr`, and press Enter to jump to that space.
  - Running agents show as e.g. "Claude Code in my-project" with their status (working / idle / done / blocked). Enter shows the agent; **Tab** or **Ctrl+Enter** sends it a prompt typed right in the search bar; **Ctrl+J** jumps to its space.
  - `herdr <task>` (or `hd <task>`) starts a new space with Claude Code, Codex or Gemini working on that task (Alt+1–3 picks the agent, Ctrl+O picks the folder).
  - **Open Herdr** and **Herdr: New Agent Space** commands, plus a **Settings → Herdr** page (default agent, default folder, show agents in search), with one-click install when Herdr isn't installed.
- **Search bar: 5 new features.**
  - **Search history:** press ↑ in an empty bar to bring back earlier searches.
  - **Scoped search:** start with `app `, `cmd `, `note `, `snip `, `proj `, `ssh `, `docker ` (or Hebrew words like `אפליקציה `) to search only that kind; it shows as a chip, and Backspace removes it. `file ` and `clip ` jump into File Search and Clipboard.
  - **!bangs:** `!g`, `!yt`, `!gh`, `!w`, `!maps`, `!tr`, `!so`, `!npm` and more search those sites directly. Add your own in Settings, and pick your default web engine.
  - **Typed paths:** type `C:\…`, `~\…` or `%APPDATA%` to open, reveal or open a terminal there.
  - **Colour preview:** type `#3b82f6`, `rgb(…)` or `hsl(…)` to see the colour and copy it as HEX / RGB / HSL.

### Improved
- Search bar polish: a clear (×) button, rotating hints while the bar is empty, Tab / → to complete the top result, automatic right-to-left typing for Hebrew, and a footer hint showing what Tab does.
- New **Settings → General → Search Bar** section to turn each search feature on or off and clear search history.

## [1.25.0] - 2026-12-04

### Added
- **Gemini voice with Alt+H.** Press **Alt+H** anywhere: the Gemini app comes forward and its microphone turns on, so you can just speak your prompt. Press Alt+H again to stop.
  - If the mic can't be turned on automatically, nstart77 clicks into Gemini's prompt and starts Windows voice typing instead, and Nova tells you what happened.
  - If the Gemini app isn't installed, gemini.google.com opens and Nova asks you to click the mic.
  - Also available as **Gemini Voice Assistant** in search.
  - Change or turn off the hotkey in Settings → Gemini Desktop → Voice Assistant, which also has a *Start Voice* test button.
  - Note: Google hasn't released Gemini Live (spoken conversation) for Windows; this uses Gemini's voice dictation.

### Changed
- README is now feature-first, with fresh screenshots of the real interface.

### Fixed
- The weather answer showed its emoji twice.

## [1.24.1] - 2026-12-04

### Fixed
- **Settings crashed with "Cannot read properties of undefined (reading 'trim')".** Key remaps saved by the app used capitalised field names (`Trigger`, `Id`) that the Settings screen didn't recognise. Both spellings are now read correctly, and incomplete rules no longer crash the page.

## [1.24.0] - 2026-12-04

### Added
- **Smarter search, in Hebrew and English.** Instant answers appear at the top of the results without any AI:
  - **Weather:** "weather tel aviv", "מזג אוויר בחיפה", "weather tomorrow london", "תחזית לשבת בירושלים". Shows temperature, conditions, high/low, feels-like, humidity and chance of rain, from Open-Meteo (no API key needed). Set a default city in Settings → Calculator.
  - **Currency & units:** "100 דולר לשקל", "כמה זה 50 יורו בשקלים", "5 קילו בפאונד", "30 מעלות צלזיוס בפרנהייט".
  - **Time anywhere:** "מה השעה בניו יורק", "time in tokyo".
  - **Dates:** "days until 2027-01-01", "מתי פסח", "when is hanukkah", "מה התאריך היום" (includes the Hebrew date).
- **Ask Claude Code, Codex or Gemini CLI from the search bar.**
  - When your query reads like a question and there's no instant answer, an *Ask Claude Code* row appears. Press **Enter** and the answer shows right under the search bar, with Copy, Retry and Continue in terminal.
  - The AI never runs on its own; only when you press Enter.
  - If you ask something like "is it going to rain in Haifa tomorrow", the AI works out what you mean and the regular weather card is shown.
  - Choose which CLI in Settings → Calculator. If none is installed, the row offers a one-click install.
- **Nova polish:**
  - **Moving Nova:** drag it anywhere; double-click or *Reset position* puts it back. It remembers the position for each monitor.
  - **Personality:**
    - Its eyes follow the mouse.
    - It naps after 10 minutes without input and wakes up when you hover.
    - Hovering shows *Click to search*.
  - **Notifications:**
    - They queue one at a time with a counter and close after 12 seconds unless you hover.
    - A red dot marks ones you missed.
    - Notifications that arrive during a fullscreen app wait until you're back.
  - **Options:** Small or Normal size, a dark right-click menu, and *Snooze tips for 1 hour*.
  - Nova now steps aside only when the fullscreen app is on its own monitor.

### Changed
- **Tighter, less stretched search bar.** In compact mode the search box was being stretched to fill the whole window; it now keeps a fixed height. The bar is 50px with a 17px font, the footer is smaller, and the compact window height now matches its contents exactly.
- Nova shows notifications as text only. Reading them aloud is now off by default and can be turned on in Settings.

## [1.23.0] - 2026-12-04

### Changed
- **Nova now stays on screen.** The assistant lives above the taskbar all the time:
  - **Click Nova** to open nstart77.
  - **Right-click Nova** for *Open nstart77*, *Show a tip*, *Read notifications aloud* and *Hide Nova*.
  - Nova steps aside automatically while a fullscreen app is in front.
- **Nova speaks your notifications.** Notifications appear in Nova's speech bubble (with an **Open** button) and are read aloud with the Windows voice: finished timers, reminders, update alerts and new-app alerts. Turn the voice off from Nova's right-click menu, the tray menu, or Settings → General. If Nova is hidden, notifications use the regular toast.
- **Screenshot editor:** **Arrow** is now the first tool and is selected when the editor opens.

## [1.22.0] - 2026-12-04

### Added
- **Nova, the on-screen tips assistant.** A small animated helper pops up above the taskbar with "Try this…" tips about nstart77 features. **Try it** opens the launcher with the example ready to run; **Next tip** shows another.
  - The first tip appears 2 minutes after startup, then one every 45 minutes. Never while a fullscreen app is open, and tips you've seen aren't repeated.
  - Hide it anytime: **right-click the tray icon → Show tips assistant**. The same menu has *Show a tip now*. Also in Settings → General.
- **Suggestions when the search is empty.** The launcher now shows *Suggested* (what you usually use at this time of day and weekday) and *Recent*, with hints like "Often used around 9:00" or "Used 20m ago".
  - Compact mode shows your top 5 suggestions instead of only the search bar. Turn this off in Settings → *Show Suggestions in Compact Mode*.
  - Snippets, quicklinks, scripts, notes, SSH hosts, projects, Docker containers and WSL distros now count toward suggestions too.

### Changed
- **Screenshot preview:**
  - Closes after **10 seconds**.
  - The screen flashes white with a shutter sound, then the shot **zooms down into the preview**.
  - The toolbar now has only **Mark, Copy, Delete and Close**. The other actions are still on hotkeys.
  - Turn the effects or the sound off with the settings `captureEffects` / `captureSound`.

### Fixed
- *Kill process* in Network Ports always failed.
- Password copies could slip into clipboard history in rare cases. Copies marked as excluded by other password managers (KeePassXC, 1Password) are now skipped too.
- A failed password copy no longer drops your next real copy from clipboard history.
- Copied vault notes are now treated as secrets: kept out of history and cleared after 30s.
- Stricter checks on WSL distro names, Docker container IDs and Bitwarden server URLs before they're passed to a command line.
- Opening a terminal at a drive root (e.g. `C:\`) now works.
- An npm CLI install that times out is now stopped, with a clear message.
- Marking a task done from search now removes it from the results right away.
- Failed project, CLI, SSH and vault actions now show an error instead of failing silently.

## [1.21.0] - 2026-12-04

### Added
- **All-in-one search: no menus needed.**
  - **Password entries are always in main search, even while the vault is locked.** nstart77 keeps a search index of entry names, usernames and sites (never passwords or 2FA secrets), encrypted to your Windows account with DPAPI and refreshed on every unlock.
  - Pick a locked entry (🔒) and a masked master-password field appears right in the search bar: **Enter unlocks and copies** in one step. Clear the index anytime from Passwords → *Clear Password Search Index*.
  - **SSH hosts** (`Enter` connects), **projects** (`Enter` opens in VS Code; `Alt+C`/`Alt+X`/`Alt+G` open Claude Code / Codex / Gemini CLI), **open tasks** (`Enter` marks done) and **Docker containers** (`Enter` opens a shell or starts the container) now show in main results. They refresh in the background.

## [1.20.0] - 2026-12-04

### Added
- **Bitwarden setup is automatic and stays inside nstart77, no terminal needed:**
  - **Connect Bitwarden** panel: sign in with email + master password (+ two-step code), or with a **personal API key** (skips the new-device email check). Choose bitwarden.com, bitwarden.eu or a self-hosted server.
  - After the Bitwarden CLI installs, the sign-in panel opens automatically.
  - Opening *Passwords* goes straight to the next step: sign in if you're signed out, the master password field if the vault is locked.
  - **Use a session key:** paste a key from `bw unlock`, or have one picked up automatically from a `BW_SESSION` environment variable. The key is validated and kept in memory only.
  - The vault syncs automatically after unlocking, so new items appear without a manual sync.

### Fixed
- Bitwarden errors are now readable: "Wrong master password", "Email or master password is incorrect", "two-step code required", "can't reach the server", and so on, instead of raw CLI crypto errors.
- More tolerant parsing of the Bitwarden CLI's session output.

## [1.19.0] - 2026-12-04

### Added
- **nstart77 suggests and installs the tools integrations need.** A new shared installer covers Bitwarden CLI, KeePassXC, Claude Code, Codex, Gemini CLI (via npm, installing Node.js first if needed), WSL, VS Code, Windows Terminal and Git. Installs run in the background, show live progress, and the feature refreshes when they finish.
  - **Tools & Integrations** view lists every tool with its install status and a one-click Install.
  - Search for a tool you don't have (e.g. `bitwarden`, `claude code`, `keepass`) and the top suggestion is **Install …**.
  - **Passwords:** *Install Bitwarden CLI* / *Install KeePassXC* now install in-app instead of opening a command window.
  - **File Search / Projects:** missing AI CLIs show as *Install Claude Code / Codex / Gemini CLI* actions instead of being hidden.
  - **WSL view:** a setup banner offers WSL, Windows Terminal and VS Code when they're missing.
- **Password entries in main search:** with a vault unlocked, typing an entry's name lists it under *Passwords*. `Enter` copies the password, `Ctrl+U` the username, `Ctrl+T` the 2FA code.
- **"Search Passwords for …"** fallback row, which also guides you to set up or unlock a vault.

## [1.18.0] - 2026-12-04

### Added
- **Password managers:** search, view and copy logins from **Bitwarden** (`bw` CLI) and **KeePass** `.kdbx` files (via KeePassXC). Open *Passwords*, or type `pw <name>`.
  - Copy password (`Enter`), username (`Ctrl+U`) or 2FA code (`Ctrl+T`); show the password (`Ctrl+E`); open the site (`Ctrl+O`); lock (`Ctrl+L`).
  - Master passwords and sessions stay in memory only, and vaults lock after 15 idle minutes. Copied secrets are kept out of clipboard history and cleared after 30 seconds.
  - One-click install of the Bitwarden CLI or KeePassXC with winget.
- **Open a folder with an AI coding tool:** *Open in Claude Code* (`Alt+C`), *Codex* (`Alt+X`) or *Gemini CLI* (`Alt+G`) from File Search and Projects. Only tools you have installed are shown.
- **WSL Distros view:** each distro's state, WSL version, OS release and default flag, plus the WSL and kernel versions. Open a shell, the home folder or VS Code; set the default; terminate; shut down WSL. Type a distro name (e.g. `ubuntu`) in search to open it straight away.
- **Tasks from the search bar:** `task buy milk tomorrow` adds to the new nstart77 Tasks list, TickTick or Google Tasks.
- **Calendar events from the search bar:** `event lunch with Dana tomorrow 13:00` adds to Google Calendar or Outlook. Natural-language dates and times are understood, and the row shows the parsed time before you press Enter.
- **Desktop widgets:** sticky notes (as many as you like) and a tasks widget stay on the desktop behind your windows and come back after a restart.
- **Recommended App Packs:** one-click winget installs in Essentials, Developer, AI Tools, Productivity, Media & Creative, and Security & Privacy packs. **Mister Download Manager** is the recommended download manager.
- **AI Commands:** Summarize, Explain, Fix grammar, Rewrite, Make shorter, Translate, Explain code, Write a reply and Bullet list. They work on typed text or the clipboard, with Gemini, ChatGPT or Claude. Create your own **custom AI commands**, or type `ai <question>`.
- **11 new themes:** Dracula, Nord Snow Storm, Solarized Dark/Light, Catppuccin Latte, Tokyo Night, Gruvbox Dark, Rosé Pine, GitHub Light, and High Contrast Dark/Light.
- **Look & Feel settings:** font family (including custom fonts), font size, Compact or Comfortable density, corner radius, accent color, and theme import/export as JSON.

### Changed
- **New animated startup splash** that matches your theme. Turn it on or off and choose Animated or Minimal in *Settings → General*. See `docs/splash-screen.md`.
- **More detail in results:** apps show their install folder or "Store app"; frequently used items show "2h ago" or "used 12×". You can turn this off in Settings.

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

[1.21.0]: https://github.com/nirli-439/nstart77/compare/v1.20.0...v1.21.0
[1.20.0]: https://github.com/nirli-439/nstart77/compare/v1.19.0...v1.20.0
[1.19.0]: https://github.com/nirli-439/nstart77/compare/v1.18.0...v1.19.0
[1.18.0]: https://github.com/nirli-439/nstart77/compare/v1.17.0...v1.18.0
[1.17.0]: https://github.com/nirli-439/nstart77/compare/v1.16.0...v1.17.0
[1.16.0]: https://github.com/nirli-439/nstart77/compare/v1.15.0...v1.16.0
