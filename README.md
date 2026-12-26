<p align="center">
  <img src="docs/images/icon.png" alt="nLaunch" width="88" height="88" />
</p>

<h1 align="center">nLaunch</h1>

<p align="center">
  <strong>nstart77 is now nLaunch.</strong><br/>
  Press <kbd>Alt</kbd>+<kbd>Space</kbd> to find something on your PC or start an AI task.
</p>

<p align="center">
  <a href="https://github.com/nirli-439/nstart77/releases/latest"><img src="https://img.shields.io/github/v/release/nirli-439/nstart77?style=for-the-badge&color=FF6363&label=Download" alt="Download" /></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10 / 11" />
</p>

<p align="center">
  <img src="docs/images/features/suggestions.png" alt="Suggestions based on what you usually open at this time of day" width="88%" />
</p>

---

## New in 1.32.0

**Find apps, files and folders together.** Exact names come before loose matches. Search by app name, executable, alias, filename or folder. Press **Enter** to open a result or **Ctrl+Enter** on a file to show it in Explorer.

| Type | What happens |
| --- | --- |
| `code.exe` | Finds the app by executable name |
| `invoices .pdf` | Finds PDFs with “invoices” in the name or folder path |
| `files *.xlsx` | Opens File Search for spreadsheets |
| `cmd dir /b` | Lists your home folder in a new Command Prompt window |
| `codex review my changes` | Starts Codex in a fresh Herdr space |
| `agy explain the build errors` | Starts Antigravity in a fresh Herdr space |

**Run a command.** Type `cmd` followed by a command and press **Enter**. The window stays open for follow-up commands. Use `command settings` to filter launcher commands. Direct shell commands skip launcher history.

**Start an AI task.** Install Herdr and the CLI you want to use. Type `codex`, `agy`, `claude` or `gemini` followed by your request. Press **Enter** to send it, or **Ctrl+O** to choose a folder and start there. Set your usual project in **Settings → Herdr → Default Folder**. The default is your Windows home folder. A tool name alone stays a normal search. Use `files` before a filename that starts with one of these names.

Local search runs on your PC. Direct requests skip launcher history and go to the selected agent through Herdr. That agent may use an online service and work with files in the selected folder.

File search covers your home folder by default. Add locations under **Settings → File Search**, or add a portable app folder under **Settings → Applications**. Code projects appear as folders. Hidden files and common build folders stay out of the file index.

**Simple mode** includes local search, direct Herdr requests, calculator, clipboard and window switching. Turn it off in **Settings → General** for the additional features below.

## ✨ Ask it anything, in Hebrew or English

Type a question and the answer appears right in the search bar. No browser, no app switching.

<table>
  <tr>
    <td width="50%"><img src="docs/images/features/weather.png" alt="Weather" /><br/><sub><b>Weather</b>: <code>weather tel aviv</code> · <code>מזג אוויר בחיפה</code> · <code>תחזית לשבת</code></sub></td>
    <td width="50%"><img src="docs/images/features/currency-hebrew.png" alt="Currency" /><br/><sub><b>Currency &amp; units</b>: <code>100 דולר לשקל</code> · <code>5 קילו בפאונד</code> · <code>30c to f</code></sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/features/time-in-city.png" alt="Time" /><br/><sub><b>Time anywhere</b>: <code>מה השעה בטוקיו</code> · <code>time in new york</code></sub></td>
    <td width="50%"><img src="docs/images/features/ask-ai.png" alt="Ask AI" /><br/><sub><b>Ask Claude Code, Codex or Gemini</b>: anything else, answered inline</sub></td>
  </tr>
</table>

Also: math, dates and holidays (`מתי פסח`, `days until 2027-01-01`), and a live currency converter.

---

## 🔎 Everything in one search

Apps, passwords, projects, SSH hosts, tasks and Docker containers all show up in the same results. Press **Enter** to act, or **Ctrl+K** for more.

<table>
  <tr>
    <td width="50%"><img src="docs/images/features/search-apps.png" alt="Apps" /><br/><sub><b>Apps</b>: type a letter or two, press Enter or <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd></sub></td>
    <td width="50%"><img src="docs/images/features/passwords.png" alt="Passwords" /><br/><sub><b>Bitwarden &amp; KeePass</b>: find a login and copy it, even while the vault is locked</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/features/projects-actions.png" alt="Projects" /><br/><sub><b>Projects</b>: open in VS Code, Terminal, Claude Code, Codex or Gemini CLI</sub></td>
    <td width="50%"></td>
  </tr>
</table>

---

## 🟣 Meet Nova

A small on-screen buddy above your taskbar. Click it to search. It shares tips now and then and shows your notifications (timers, reminders, updates). Drag it anywhere, snooze it, or hide it from the tray. Nova asks your name on first run and greets you by it, cheers your streaks and milestones, and has a little personality (which you can turn down in Settings). When a Herdr agent finishes a task, Nova jumps with a green ✔ and shows the task name in a thought cloud.

<p align="center">
  <img src="docs/images/features/nova-tip.png" alt="Nova shares a tip" width="49%" />
  <img src="docs/images/features/nova-notification.png" alt="Nova shows a notification" width="49%" />
</p>

---

## 📋 Clipboard, windows and more

<table>
  <tr>
    <td width="50%"><img src="docs/images/features/clipboard.png" alt="Clipboard history" /><br/><sub><b>Clipboard history</b>: text, images, links and colors (<kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>V</kbd>)</sub></td>
    <td width="50%"><img src="docs/images/features/window-management.png" alt="Window management" /><br/><sub><b>Window layouts</b>: 27 snap layouts, each with its own hotkey</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/features/ai-commands.png" alt="AI commands" /><br/><sub><b>AI commands</b>: summarize, fix spelling, rewrite or translate any text</sub></td>
    <td width="50%"><img src="docs/images/features/app-packs.png" alt="App packs" /><br/><sub><b>App packs</b>: set up a fresh PC with your favorite apps in one click</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/features/emoji.png" alt="Emoji" /><br/><sub><b>Emoji &amp; symbols</b> picker</sub></td>
    <td width="50%"><img src="docs/images/features/world-clock.png" alt="World clock" /><br/><sub><b>World clock</b> with day/night at a glance</sub></td>
  </tr>
</table>

**Also included:**
- **nFence desktop organizer**: search `nFence` to open or install it, show/hide fences, create a fence, browse storage, or get updates. Uses the per-user installation of [nFence](https://github.com/nirli-439/nfence).
- Screenshots that zoom into a mini preview, with a markup editor
- <kbd>Alt</kbd>+<kbd>Tab</kbd> window switcher
- Snippets
- Floating notes
- Tasks and calendar
- Sticky-note desktop widgets
- File and Google Drive search
- One-click app installs
- Developer tools
- WSL and Docker
- Timers
- …and a plugin store

---

## 🎨 Make it yours

Themes, fonts, density, and a compact mode that shows just your top picks.

<p align="center">
  <img src="docs/images/features/theme-light.png" alt="Light theme" width="49%" />
  <img src="docs/images/features/theme-tokyo-night.png" alt="Tokyo Night theme" width="49%" />
</p>
<p align="center">
  <img src="docs/images/features/compact-mode.png" alt="Compact mode" width="70%" />
</p>

---

## 🎙️ Dictation, fully offline

Press <kbd>Alt</kbd>+<kbd>H</kbd> in any text box and just talk. A small pill shows a live sound wave and your words as you speak; press again and the text lands where your cursor was. Powered by open-source Whisper running on your own PC, so nothing leaves your machine. Hebrew-first with the ivrit.ai Hebrew model (any Whisper language works), GPU-accelerated, with voice commands like "שורה חדשה", toggle or push-to-talk.

---

## ⌨️ Handy shortcuts

| | |
| :--- | :--- |
| <kbd>Alt</kbd>+<kbd>Space</kbd> or <kbd>Win</kbd> | Open nLaunch |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | Run result 1–9 |
| <kbd>Ctrl</kbd>+<kbd>K</kbd> | More actions |
| <kbd>Alt</kbd>+<kbd>H</kbd> | Dictation |
| <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>V</kbd> | Clipboard history |
| <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>N</kbd> | Floating notes |
| <kbd>Ctrl</kbd>+<kbd>,</kbd> | Settings |

---

## 📥 Install

1. Download the **Setup.exe** from the [latest release](https://github.com/nirli-439/nstart77/releases/latest).
2. Run it. nLaunch starts in your tray.
3. Press <kbd>Alt</kbd>+<kbd>Space</kbd>.

New installations use `%LOCALAPPDATA%\Programs\nLaunch`. Existing users can update in place. nLaunch keeps the `nstart77.exe` filename and data folder for compatibility. Run Setup to refresh Windows shortcuts and the Installed Apps name.

<sub>What's new: [CHANGELOG](CHANGELOG.md) · Building from source and plugins: [docs/DEVELOPING.md](docs/DEVELOPING.md)</sub>
