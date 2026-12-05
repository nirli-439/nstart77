import { AI_AND_APP_PACK_COMMANDS } from './aiPackCommands';

export type BuiltinRoute =
  | 'store'
  | 'clipboard'
  | 'snippets'
  | 'quicklinks'
  | 'files'
  | 'google-drive'
  | 'packages'
  | 'dictionary'
  | 'translate'
  | 'google-search'
  | 'chrome'
  | 'screen-capture'
  | 'window-management'
  | 'switch-windows'
  | 'emoji'
  | 'processes'
  | 'appcontrol'
  | 'scripts'
  | 'color-picker'
  | 'calc-history'
  | 'focus-timer'
  | 'typing-practice'
  | 'plugin-runner'
  | 'network-ports'
  | 'dev-tools'
  | 'github'
  | 'world-clock'
  | 'services'
  | 'projects'
  | 'system-dashboard'
  | 'quick-timers'
  | 'docker-wsl'
  | 'tasks'
  | 'ssh-hosts'
  | 'passwords'
  | 'tools'
  | 'wsl'
  | 'env-explorer'
  | 'text-transform'
  | 'app-packs'
  | 'ai-commands';

export interface PersonalCommandDef {
  id: string;
  title: string;
  subtitle: string;
  category: string;
  icon: string;
  extensionId?: string;
  keywords?: string[];
  route?: BuiltinRoute;
  chromeFilter?: 'all' | 'page' | 'tab' | 'history' | 'download' | 'bookmark' | 'topsite' | 'extension';
  appControlTab?: 'activity' | 'events' | 'rules' | 'startup';
  packageSource?: 'all' | 'winget' | 'choco';
  wmLayout?: string;
  topmostAction?: boolean;
  systemAction?: string;
  msSettingsUri?: string;
  captureAction?: 'area' | 'full' | 'window' | 'ocr';
  specialAction?:
    | 'open-notes'
    | 'open-settings'
    | 'open-themes'
    | 'confetti'
    | 'paste-sequential'
    | 'reset-paste-sequence'
    | 'pick-color'
    | 'chrome-new-tab'
    | 'uuid'
    | 'password'
    | 'json-format'
    | 'b64-encode'
    | 'b64-decode'
    | 'url-encode'
    | 'url-decode'
    | 'word-count'
    | 'reload-apps'
    | 'toggle-compact'
    | 'check-updates'
    | 'reindex-files'
    | 'reindex-gdrive'
    | 'ignore-folder'
    | 'manage-ignored-folders'
    | 'ask-gemini'
    | 'gemini-popup'
    | 'gemini-clipboard'
    | 'start-dictation'
    | 'media-play-pause'
    | 'media-next'
    | 'media-prev'
    | 'toggle-capslock-lang'
    | 'widget-new-note'
    | 'widget-tasks'
    | 'widget-hide-all'
    | 'widget-show-all'
    | 'open-tour'
    | 'quit';
  hasInlineArg?: boolean;
  inlinePlaceholder?: string;
  /** AI Commands preset id (or 'ask-clipboard') run on the clipboard, see lib/aiCommands */
  aiCommand?: string;
}

export const WINDOW_LAYOUTS: {
  id: string;
  title: string;
  subtitle: string;
  preview: { x: number; y: number; w: number; h: number };
}[] = [
  { id: 'left-half', title: 'Left Half', subtitle: 'Resize focused window to the left half', preview: { x: 0, y: 0, w: 0.5, h: 1 } },
  { id: 'right-half', title: 'Right Half', subtitle: 'Resize focused window to the right half', preview: { x: 0.5, y: 0, w: 0.5, h: 1 } },
  { id: 'top-half', title: 'Top Half', subtitle: 'Resize focused window to the top half', preview: { x: 0, y: 0, w: 1, h: 0.5 } },
  { id: 'bottom-half', title: 'Bottom Half', subtitle: 'Resize focused window to the bottom half', preview: { x: 0, y: 0.5, w: 1, h: 0.5 } },
  { id: 'maximize', title: 'Maximize', subtitle: 'Maximize focused window to fit the screen', preview: { x: 0, y: 0, w: 1, h: 1 } },
  { id: 'almost-maximize', title: 'Almost Maximize', subtitle: 'Maximize focused window with outer breathing margin', preview: { x: 0.08, y: 0.08, w: 0.84, h: 0.84 } },
  { id: 'toggle-fullscreen', title: 'Toggle Full Screen', subtitle: 'Toggle full screen / maximized state for active window', preview: { x: 0, y: 0, w: 1, h: 1 } },
  { id: 'layout-development', title: 'Development', subtitle: 'Arrange primary window 2/3 left and secondary window 1/3 right', preview: { x: 0, y: 0, w: 0.66, h: 1 } },
  { id: 'center', title: 'Center', subtitle: 'Center focused window on screen', preview: { x: 0.18, y: 0.16, w: 0.64, h: 0.68 } },
  { id: 'center-half', title: 'Center Half', subtitle: 'Half width centered vertically', preview: { x: 0.25, y: 0, w: 0.5, h: 1 } },
  { id: 'center-two-thirds', title: 'Center Two-Thirds', subtitle: 'Two-thirds width centered on screen', preview: { x: 0.17, y: 0, w: 0.66, h: 1 } },
  { id: 'first-third', title: 'First Third', subtitle: 'Left third of the screen', preview: { x: 0, y: 0, w: 0.33, h: 1 } },
  { id: 'center-third', title: 'Center Third', subtitle: 'Middle third of the screen', preview: { x: 0.33, y: 0, w: 0.34, h: 1 } },
  { id: 'last-third', title: 'Last Third', subtitle: 'Right third of the screen', preview: { x: 0.67, y: 0, w: 0.33, h: 1 } },
  { id: 'first-two-thirds', title: 'First Two-Thirds', subtitle: 'Left two-thirds of the screen', preview: { x: 0, y: 0, w: 0.66, h: 1 } },
  { id: 'last-two-thirds', title: 'Last Two-Thirds', subtitle: 'Right two-thirds of the screen', preview: { x: 0.34, y: 0, w: 0.66, h: 1 } },
  { id: 'top-left-quarter', title: 'Top Left Quarter', subtitle: 'Snap window to top-left quarter', preview: { x: 0, y: 0, w: 0.5, h: 0.5 } },
  { id: 'top-right-quarter', title: 'Top Right Quarter', subtitle: 'Snap window to top-right quarter', preview: { x: 0.5, y: 0, w: 0.5, h: 0.5 } },
  { id: 'bottom-left-quarter', title: 'Bottom Left Quarter', subtitle: 'Snap window to bottom-left quarter', preview: { x: 0, y: 0.5, w: 0.5, h: 0.5 } },
  { id: 'bottom-right-quarter', title: 'Bottom Right Quarter', subtitle: 'Snap window to bottom-right quarter', preview: { x: 0.5, y: 0.5, w: 0.5, h: 0.5 } },
  { id: 'maximize-height', title: 'Maximize Height', subtitle: 'Expand window vertically to fill work area', preview: { x: 0.25, y: 0, w: 0.5, h: 1 } },
  { id: 'maximize-width', title: 'Maximize Width', subtitle: 'Expand window horizontally to fill work area', preview: { x: 0, y: 0.2, w: 1, h: 0.6 } },
  { id: 'make-larger', title: 'Make Larger', subtitle: 'Grow focused window symmetrically', preview: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 } },
  { id: 'make-smaller', title: 'Make Smaller', subtitle: 'Shrink focused window symmetrically', preview: { x: 0.25, y: 0.25, w: 0.5, h: 0.5 } },
  { id: 'next-display', title: 'Next Display', subtitle: 'Move focused window to next monitor', preview: { x: 0.55, y: 0.15, w: 0.4, h: 0.7 } },
  { id: 'previous-display', title: 'Previous Display', subtitle: 'Move focused window to previous monitor', preview: { x: 0.05, y: 0.15, w: 0.4, h: 0.7 } },
  { id: 'restore', title: 'Restore Window', subtitle: 'Restore window to its previous size and position', preview: { x: 0.2, y: 0.2, w: 0.6, h: 0.6 } },
];

export const PERSONAL_COMMANDS: PersonalCommandDef[] = [
  { id: 'cmd:nfence-open', title: 'Open nFence', subtitle: 'Show your desktop fences; download nFence if it is not installed', category: 'nFence', icon: 'layout-grid', systemAction: 'nfence-open', keywords: ['nfence', 'fences', 'desktop', 'organize'] },
  { id: 'cmd:nfence-toggle', title: 'Show / Hide Desktop Fences', subtitle: 'Toggle nFence desktop organizers', category: 'nFence', icon: 'layout-grid', systemAction: 'nfence-toggle', keywords: ['nfence', 'fences', 'desktop', 'toggle', 'hide'] },
  { id: 'cmd:nfence-new', title: 'New Desktop Fence', subtitle: 'Create a new nFence container for desktop items', category: 'nFence', icon: 'plus', systemAction: 'nfence-new', keywords: ['nfence', 'fences', 'desktop', 'create', 'organize'] },
  { id: 'cmd:nfence-storage', title: 'Open nFence Storage', subtitle: 'Browse the ordinary folders holding your fence items', category: 'nFence', icon: 'folder', systemAction: 'nfence-storage', keywords: ['nfence', 'fences', 'files', 'storage'] },
  { id: 'cmd:nfence-updates', title: 'Get nFence Updates', subtitle: 'Download the latest nFence release from GitHub', category: 'nFence', icon: 'refresh-cw', systemAction: 'open-url', msSettingsUri: 'https://github.com/nirli-439/nfence/releases/latest', keywords: ['nfence', 'fences', 'install', 'update'] },
  // Extension Store & Flagship Extensions
  { id: 'cmd:store', title: 'Store', subtitle: 'Browse, install and create local extensions', category: 'Extensions', icon: 'store', keywords: ['extensions', 'plugins', 'store', 'install', 'marketplace'], route: 'store' },
  { id: 'cmd:ask-gemini', title: 'Ask Gemini', subtitle: 'Send a prompt directly to the Google Gemini Desktop popup', category: 'Gemini Desktop', icon: 'gemini', keywords: ['gemini', 'ask', 'google', 'popup', 'chat', 'prompt'], specialAction: 'ask-gemini', hasInlineArg: true, inlinePlaceholder: 'Ask Gemini anything...' },
  { id: 'cmd:gemini-popup', title: 'Open Gemini Desktop Popup', subtitle: 'Open or focus the native Google Gemini Desktop popup window', category: 'Gemini Desktop', icon: 'gemini', keywords: ['gemini', 'popup', 'desktop', 'open', 'chat'], specialAction: 'gemini-popup' },
  { id: 'cmd:gemini-clipboard', title: 'Ask Gemini About Clipboard', subtitle: 'Open Gemini Desktop popup and send your current clipboard text', category: 'Gemini Desktop', icon: 'gemini', keywords: ['gemini', 'clipboard', 'explain', 'summarize', 'popup'], specialAction: 'gemini-clipboard' },
  { id: 'cmd:start-dictation', title: 'Start Dictation', subtitle: 'Talk instead of type: local Whisper speech-to-text into the focused text box (Alt+H)', category: 'Dictation', icon: 'mic', keywords: ['dictation', 'dictate', 'voice', 'speech', 'speech to text', 'transcribe', 'talk', 'mic', 'microphone', 'whisper', 'wispr', 'flow', 'הכתבה'], specialAction: 'start-dictation' },
  { id: 'cmd:translate', title: 'Google Translate', subtitle: 'Translate text across languages instantaneously', category: 'Google Translate', icon: 'languages', extensionId: 'google-translate', keywords: ['translate', 'language', 'hebrew', 'spanish'], route: 'translate' },
  { id: 'cmd:google-search', title: 'Google Search', subtitle: 'Live Google search autocomplete suggestions', category: 'Google Search', icon: 'google', extensionId: 'google-search', keywords: ['google', 'suggest', 'autocomplete', 'web'], route: 'google-search' },
  { id: 'cmd:chrome', title: 'Google Chrome', subtitle: 'Search open tabs, history, downloads, bookmarks & extensions in Chrome', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'bookmarks', 'history', 'tabs', 'browser', 'downloads'], route: 'chrome', chromeFilter: 'all' },
  { id: 'cmd:chrome-read-page', title: 'Read Current Chrome Page', subtitle: 'Inspect live text, headings and links inside the active Chrome tab', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'read page', 'inside', 'page content', 'extract', 'links', 'dom', 'browser'], route: 'chrome', chromeFilter: 'page' },
  { id: 'cmd:chrome-tabs', title: 'Search Chrome Open Tabs', subtitle: 'Switch to or close open tabs across Chrome windows', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'tabs', 'open tabs', 'browser', 'switch tab'], route: 'chrome', chromeFilter: 'tab' },
  { id: 'cmd:chrome-history', title: 'Search Chrome History', subtitle: 'Browse and search visited pages in Google Chrome', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'history', 'visited', 'browser'], route: 'chrome', chromeFilter: 'history' },
  { id: 'cmd:chrome-downloads', title: 'Search Chrome Downloads', subtitle: 'Find and open files downloaded in Google Chrome', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'downloads', 'files', 'pdf', 'browser'], route: 'chrome', chromeFilter: 'download' },
  { id: 'cmd:chrome-bookmarks', title: 'Search Chrome Bookmarks', subtitle: 'Search saved bookmarks across Chrome profiles', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'bookmarks', 'favorites', 'browser'], route: 'chrome', chromeFilter: 'bookmark' },
  { id: 'cmd:chrome-extensions', title: 'Chrome Extensions', subtitle: 'Browse installed Google Chrome extensions', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'extensions', 'addons', 'browser'], route: 'chrome', chromeFilter: 'extension' },
  { id: 'cmd:chrome-new-tab', title: 'New Chrome Tab', subtitle: 'Open a fresh tab in Google Chrome', category: 'Google Chrome', icon: 'chrome', extensionId: 'google-chrome', keywords: ['chrome', 'new tab', 'browser'], specialAction: 'chrome-new-tab' },
  { id: 'cmd:screen-capture', title: 'Screen Capture', subtitle: 'Capture area, full screen or window with floating preview', category: 'Screen Capture', icon: 'capture', extensionId: 'screen-capture', keywords: ['screenshot', 'cleanshot', 'snip', 'capture'], route: 'screen-capture' },
  { id: 'cmd:capture-area', title: 'Capture Area', subtitle: 'Drag to capture any screen region with Copy/Save/Pin HUD', category: 'Screen Capture', icon: 'crop', extensionId: 'screen-capture', keywords: ['screenshot', 'snip', 'area', 'region'], captureAction: 'area' },
  { id: 'cmd:capture-full', title: 'Capture Full Screen', subtitle: 'Capture entire primary display with floating preview', category: 'Screen Capture', icon: 'capture', extensionId: 'screen-capture', keywords: ['screenshot', 'full screen'], captureAction: 'full' },
  { id: 'cmd:capture-window', title: 'Capture Active Window', subtitle: 'Capture foreground window with floating preview', category: 'Screen Capture', icon: 'capture', extensionId: 'screen-capture', keywords: ['screenshot', 'window'], captureAction: 'window' },
  { id: 'cmd:capture-ocr', title: 'Capture Area & Extract Text (OCR)', subtitle: 'Snip any screen region and copy extracted text directly to clipboard', category: 'Screen Capture', icon: 'crop', extensionId: 'screen-capture', keywords: ['ocr', 'text', 'extract', 'snip', 'screenshot', 'copy text', 'snipping tool'], captureAction: 'ocr' },

  // Core Views
  { id: 'cmd:clipboard', title: 'Clipboard History', subtitle: 'Search copied text, links, images (with OCR), colors and files', category: 'Clipboard History', icon: 'clipboard', extensionId: 'clipboard-ocr', keywords: ['paste', 'copy', 'history', 'clip', 'ocr'], route: 'clipboard' },
  { id: 'cmd:paste-seq', title: 'Paste Sequentially', subtitle: 'Paste clipboard items one after another', category: 'Clipboard History', icon: 'layers', extensionId: 'clipboard-ocr', keywords: ['clipboard', 'sequence'], specialAction: 'paste-sequential' },
  { id: 'cmd:reset-seq', title: 'Reset Paste Sequence', subtitle: 'Reset sequential paste back to the newest item', category: 'Clipboard History', icon: 'rotate-ccw', extensionId: 'clipboard-ocr', specialAction: 'reset-paste-sequence' },

  { id: 'cmd:snippets', title: 'Search Snippets', subtitle: 'Create, search and auto-expand text snippets', category: 'Snippets', icon: 'scissors', extensionId: 'snippets', keywords: ['expand', 'template', 'text'], route: 'snippets' },
  { id: 'cmd:quicklinks', title: 'Quicklinks', subtitle: 'Open frequently used websites, searches and folders', category: 'Quicklinks', icon: 'link', extensionId: 'quicklinks', keywords: ['bookmark', 'url', 'web'], route: 'quicklinks' },
  { id: 'cmd:files', title: 'Search Files', subtitle: 'Find files and folders across your Home folder & scopes', category: 'File Search', icon: 'folder-search', extensionId: 'file-search', keywords: ['finder', 'explorer', 'documents', 'home'], route: 'files' },
  { id: 'cmd:reindex-files', title: 'Reindex Home Folder Files', subtitle: 'Rebuild the local file search index across your Home folder', category: 'File Search', icon: 'refresh-cw', extensionId: 'file-search', keywords: ['index', 'reindex', 'files', 'home', 'search', 'refresh'], specialAction: 'reindex-files' },
  { id: 'cmd:ignore-folder', title: 'Ignore Folder from Indexing', subtitle: 'Pick a folder to exclude from local file or Google Drive indexing', category: 'File Search', icon: 'eye-off', extensionId: 'file-search', keywords: ['ignore', 'exclude', 'skip', 'folder', 'index', 'indexing', 'hide'], specialAction: 'ignore-folder' },
  { id: 'cmd:manage-ignored-folders', title: 'Manage Ignored Indexing Folders', subtitle: 'View, add or remove folders excluded from file search indexing', category: 'File Search', icon: 'folder-search', extensionId: 'file-search', keywords: ['ignore', 'exclude', 'folders', 'index', 'settings'], specialAction: 'manage-ignored-folders' },
  { id: 'cmd:google-drive', title: 'Search Google Drive', subtitle: 'Search synced Google Drive folders, Docs, Sheets, Slides and files', category: 'Google Drive', icon: 'hard-drive', extensionId: 'google-drive', keywords: ['gdrive', 'google drive', 'docs', 'sheets', 'slides', 'my drive', 'shared', 'cloud'], route: 'google-drive' },
  { id: 'cmd:google-drive-reindex', title: 'Reindex Google Drive', subtitle: 'Rescan all synced Google Drive accounts and folders', category: 'Google Drive', icon: 'refresh-cw', extensionId: 'google-drive', keywords: ['gdrive', 'google drive', 'reindex', 'sync', 'refresh'], specialAction: 'reindex-gdrive' },
  { id: 'cmd:install-packages', title: 'Install Software (Winget & Chocolatey)', subtitle: 'Search and install apps from Winget, Microsoft Store, and Chocolatey', category: 'Package Manager', icon: 'package', extensionId: 'package-manager', keywords: ['winget', 'chocolatey', 'choco', 'install', 'software', 'package', 'download', 'app'], route: 'packages', packageSource: 'all' },
  { id: 'cmd:winget', title: 'Search Winget Packages', subtitle: 'Search and install Windows software via Winget', category: 'Package Manager', icon: 'package', extensionId: 'package-manager', keywords: ['winget', 'install', 'msstore', 'microsoft'], route: 'packages', packageSource: 'winget' },
  { id: 'cmd:chocolatey', title: 'Search Chocolatey Packages', subtitle: 'Search and install Windows packages from Chocolatey Community', category: 'Package Manager', icon: 'package', extensionId: 'package-manager', keywords: ['chocolatey', 'choco', 'install', 'nuget'], route: 'packages', packageSource: 'choco' },
  { id: 'cmd:dictionary', title: 'Define Word', subtitle: 'Look up English word definitions, phonetics and synonyms', category: 'Dictionary', icon: 'book-open', extensionId: 'dictionary', keywords: ['dictionary', 'meaning', 'synonyms', 'word'], route: 'dictionary' },
  { id: 'cmd:notes', title: 'Floating Notes', subtitle: 'Toggle always-on-top scratchpad notes window', category: 'Notes', icon: 'sticky-note', keywords: ['scratchpad', 'markdown', 'memo'], specialAction: 'open-notes' },
  { id: 'cmd:wm', title: 'Window Management', subtitle: 'Browse and trigger all 27 window snap layouts', category: 'Window Management', icon: 'layout-grid', extensionId: 'window-management', keywords: ['tile', 'snap', 'resize', 'move'], route: 'window-management' },
  { id: 'cmd:switch-windows', title: 'Task Switcher (Alt+Tab)', subtitle: 'Switch, close, minimize or pin any open desktop window', category: 'Task Switcher', icon: 'app-window', extensionId: 'task-switcher', keywords: ['alt tab', 'alt+tab', 'focus', 'window', 'task switcher', 'switch windows'], route: 'switch-windows' },
  { id: 'cmd:toggle-topmost', title: 'Toggle Active Window Always on Top', subtitle: 'Pin or unpin the active window above all other windows', category: 'Task Switcher', icon: 'layers', extensionId: 'task-switcher', keywords: ['pin window', 'always on top', 'topmost'], topmostAction: true },
  { id: 'cmd:appcontrol', title: 'AppControl', subtitle: 'Live CPU/RAM telemetry, connections, Freeze, Eco Mode & Firewall block', category: 'AppControl', icon: 'activity', extensionId: 'appcontrol', keywords: ['appcontrol', 'activity monitor', 'freeze', 'suspend', 'eco mode', 'firewall', 'network', 'process'], route: 'appcontrol', appControlTab: 'activity' },
  { id: 'cmd:appcontrol-events', title: 'AppControl Events', subtitle: 'Live process start/exit log and AppControl history', category: 'AppControl', icon: 'activity', extensionId: 'appcontrol', keywords: ['appcontrol', 'events', 'process log', 'history'], route: 'appcontrol', appControlTab: 'events' },
  { id: 'cmd:appcontrol-rules', title: 'AppControl Firewall & Rules', subtitle: 'Manage blocked network apps and AppControl rules', category: 'AppControl', icon: 'lock', extensionId: 'appcontrol', keywords: ['appcontrol', 'firewall', 'block', 'rules'], route: 'appcontrol', appControlTab: 'rules' },
  { id: 'cmd:appcontrol-startup', title: 'AppControl Startup Apps', subtitle: 'Inspect and remove Windows login startup programs', category: 'AppControl', icon: 'cpu', extensionId: 'appcontrol', keywords: ['appcontrol', 'startup', 'autorun', 'boot'], route: 'appcontrol', appControlTab: 'startup' },
  { id: 'cmd:emoji', title: 'Search Emoji & Symbols', subtitle: 'Find and copy emojis, arrows and special symbols', category: 'Emoji & Symbols', icon: 'smile', extensionId: 'emoji-picker', keywords: ['emoticon', 'unicode', 'glyph'], route: 'emoji' },
  { id: 'cmd:color-picker', title: 'Color Picker', subtitle: 'Pick any pixel color on screen or browse history', category: 'Color Picker', icon: 'pipette', extensionId: 'color-picker', keywords: ['eyedropper', 'hex', 'rgb', 'palette'], specialAction: 'pick-color' },
  { id: 'cmd:color-history', title: 'Color History', subtitle: 'Browse previously picked colors', category: 'Color Picker', icon: 'palette', extensionId: 'color-picker', keywords: ['hex', 'swatch'], route: 'color-picker' },
  { id: 'cmd:calc-history', title: 'Calculator History', subtitle: 'View recent equations and unit conversions', category: 'Calculator', icon: 'calculator', keywords: ['math', 'convert'], route: 'calc-history' },
  { id: 'cmd:scripts', title: 'Script Commands', subtitle: 'Run local PowerShell, Python, Node and Batch scripts', category: 'Script Commands', icon: 'terminal', extensionId: 'script-commands', keywords: ['bash', 'ps1', 'automation'], route: 'scripts' },
  { id: 'cmd:network-ports', title: 'Network & Ports Inspector', subtitle: 'Inspect listening TCP/UDP ports, copy local/public IP, or kill a port process', category: 'Developer', icon: 'network', extensionId: 'network-ports', keywords: ['port', 'localhost', 'tcp', 'udp', 'ip', 'network', 'wifi', 'netstat'], route: 'network-ports' },
  { id: 'cmd:dev-tools', title: 'Developer Tools', subtitle: 'JSON formatter, JWT decoder, SHA-256 hashes, timestamps, Base64, case converter & generators', category: 'Developer', icon: 'code', extensionId: 'dev-tools', keywords: ['json', 'jwt', 'hash', 'sha256', 'timestamp', 'unix', 'base64', 'url', 'uuid', 'password', 'case', 'dev'], route: 'dev-tools' },
  { id: 'cmd:github-search', title: 'Search GitHub Repositories', subtitle: 'Live GitHub repo search with stars, Issues/PRs and git clone copy', category: 'Developer', icon: 'github', extensionId: 'github-search', keywords: ['github', 'git', 'repo', 'repository', 'clone', 'open source'], route: 'github' },
  { id: 'cmd:world-clock', title: 'World Clock', subtitle: 'Live multi-city world clock with day/night indicators and one-press copy', category: 'Productivity', icon: 'clock', extensionId: 'world-clock', keywords: ['clock', 'time', 'timezone', 'world', 'utc', 'city'], route: 'world-clock' },
  { id: 'cmd:windows-services', title: 'Windows Services', subtitle: 'Search, start, stop, and restart Windows Services', category: 'System', icon: 'server', extensionId: 'windows-services', keywords: ['services', 'windows service', 'daemon', 'restart', 'start', 'stop'], route: 'services' },
  { id: 'cmd:projects', title: 'VS Code & Git Projects', subtitle: 'Switch VS Code / Cursor workspaces and local Git repositories', category: 'Developer', icon: 'projects', extensionId: 'vscode-projects', keywords: ['vscode', 'cursor', 'git', 'repo', 'project', 'workspace', 'code'], route: 'projects' },
  { id: 'cmd:system-dashboard', title: 'System Dashboard & Media', subtitle: 'Live RAM, Disk, Battery, Uptime telemetry & quick media controls', category: 'System', icon: 'cpu', extensionId: 'system-dashboard', keywords: ['system', 'health', 'ram', 'disk', 'battery', 'uptime', 'media', 'dashboard'], route: 'system-dashboard' },
  { id: 'cmd:quick-timers', title: 'Quick Timers', subtitle: 'Start multiple countdown timers with chime alerts (e.g. 5m tea)', category: 'Productivity', icon: 'timer', extensionId: 'quick-timers', keywords: ['timer', 'countdown', 'alarm', 'stopwatch', 'break'], route: 'quick-timers' },
  { id: 'cmd:media-play-pause', title: 'Media: Play / Pause', subtitle: 'Toggle playback in Spotify, YouTube or active media player', category: 'Media', icon: 'play', keywords: ['play', 'pause', 'music', 'spotify', 'media'], specialAction: 'media-play-pause' },
  { id: 'cmd:media-next', title: 'Media: Next Track', subtitle: 'Skip to the next song or video', category: 'Media', icon: 'skip-forward', keywords: ['next', 'skip', 'track', 'music', 'spotify', 'media'], specialAction: 'media-next' },
  { id: 'cmd:media-prev', title: 'Media: Previous Track', subtitle: 'Jump back to the previous song or video', category: 'Media', icon: 'skip-back', keywords: ['previous', 'prev', 'back', 'track', 'music', 'spotify', 'media'], specialAction: 'media-prev' },
  { id: 'cmd:docker-wsl', title: 'Docker & WSL Manager', subtitle: 'Start, stop, shell into Docker containers & launch WSL distros', category: 'Developer', icon: 'box', extensionId: 'docker-wsl', keywords: ['docker', 'container', 'wsl', 'ubuntu', 'linux', 'devops'], route: 'docker-wsl' },
  { id: 'cmd:tools', title: 'Tools & Integrations', subtitle: 'See and install the CLIs nstart77 integrations need (Bitwarden, KeePassXC, Claude Code, Codex, Gemini CLI, WSL...)', category: 'System', icon: 'package', extensionId: 'tools', keywords: ['tools', 'integrations', 'install', 'cli', 'setup', 'dependencies', 'missing', 'bitwarden', 'keepass', 'claude', 'codex', 'gemini', 'wsl', 'node'], route: 'tools' },
  { id: 'cmd:passwords', title: 'Passwords', subtitle: 'Search & copy logins from Bitwarden and KeePass', category: 'Security', icon: 'password', extensionId: 'passwords', keywords: ['password', 'passwords', 'bitwarden', 'keepass', 'keepassxc', 'vault', 'login', 'credentials', 'creds', 'totp', '2fa', 'pw'], route: 'passwords' },
  { id: 'cmd:ssh-hosts', title: 'SSH Quick Connect', subtitle: 'Connect to servers from ~/.ssh/config in Windows Terminal', category: 'Developer', icon: 'terminal', extensionId: 'ssh-hosts', keywords: ['ssh', 'server', 'remote', 'terminal', 'vps', 'host'], route: 'ssh-hosts' },
  { id: 'cmd:wsl', title: 'WSL Distros', subtitle: 'Open shells, home folders & VS Code for WSL distros; set default, terminate, shutdown', category: 'Developer', icon: 'terminal', extensionId: 'wsl', keywords: ['wsl', 'linux', 'ubuntu', 'debian', 'distro', 'bash', 'shell', 'subsystem'], route: 'wsl' },
  { id: 'cmd:env-explorer', title: 'Environment Variables & PATH', subtitle: 'Search User/System env vars & detect broken PATH folders', category: 'Developer', icon: 'variable', extensionId: 'env-explorer', keywords: ['env', 'path', 'environment', 'variables', 'broken path'], route: 'env-explorer' },
  { id: 'cmd:text-transform', title: 'Smart Text Transform', subtitle: 'Sort, dedupe, extract URLs/emails/IPs, slugify, strip HTML & paste', category: 'Productivity', icon: 'wand', extensionId: 'text-transform', keywords: ['text', 'sort', 'dedupe', 'unique', 'extract', 'urls', 'emails', 'slug', 'html', 'transform'], route: 'text-transform' },
  { id: 'cmd:tasks', title: 'nstart77 Tasks', subtitle: 'Local task list with due dates — or type "task buy milk tomorrow" in search', category: 'Productivity', icon: 'list-todo', extensionId: 'tasks-calendar', keywords: ['todo', 'tasks', 'to-do', 'reminders', 'checklist', 'due'], route: 'tasks' },
  { id: 'cmd:widget-new-note', title: 'New Sticky Note Widget', subtitle: 'Pin a sticky note to the desktop (saved in Floating Notes)', category: 'Productivity', icon: 'sticky-note', extensionId: 'tasks-calendar', keywords: ['sticky', 'note', 'widget', 'desktop', 'post-it'], specialAction: 'widget-new-note' },
  { id: 'cmd:widget-tasks', title: 'Show Tasks Widget', subtitle: 'Show your nstart77 tasks as a desktop widget', category: 'Productivity', icon: 'list-todo', extensionId: 'tasks-calendar', keywords: ['tasks', 'todo', 'widget', 'desktop'], specialAction: 'widget-tasks' },
  { id: 'cmd:widget-hide-all', title: 'Hide All Widgets', subtitle: 'Hide every desktop widget (sticky notes + tasks)', category: 'Productivity', icon: 'eye-off', extensionId: 'tasks-calendar', keywords: ['widgets', 'desktop', 'hide', 'sticky'], specialAction: 'widget-hide-all' },
  { id: 'cmd:widget-show-all', title: 'Show All Widgets', subtitle: 'Bring back hidden desktop widgets', category: 'Productivity', icon: 'sticky-note', extensionId: 'tasks-calendar', keywords: ['widgets', 'desktop', 'show', 'restore', 'sticky'], specialAction: 'widget-show-all' },
  { id: 'cmd:toggle-capslock-lang', title: 'Toggle CapsLock Language Switcher', subtitle: 'Enable or disable CapsLock as input language switcher (Shift+CapsLock for real CapsLock)', category: 'Keyboard', icon: 'languages', keywords: ['capslock', 'caps lock', 'language', 'switch', 'keyboard', 'hebrew', 'english', 'remap', 'shortcut'], specialAction: 'toggle-capslock-lang' },
  { id: 'cmd:processes', title: 'Kill Process', subtitle: 'Find and kill running processes sorted by memory usage', category: 'Kill Process', icon: 'activity', extensionId: 'kill-process', keywords: ['process manager', 'task manager', 'kill', 'memory', 'cpu'], route: 'processes' },

  // Personal Touches
  { id: 'cmd:focus-timer', title: 'Pomodoro Timer', subtitle: 'Focus and break timers with live tray status', category: 'Pomodoro', icon: 'timer', extensionId: 'pomodoro', keywords: ['focus timer', 'pomodoro', 'countdown', 'break'], route: 'focus-timer' },
  { id: 'cmd:typing-practice', title: 'Typing Practice', subtitle: 'Minimalist WPM & accuracy typing test', category: 'Typing Practice', icon: 'keyboard', extensionId: 'typing-practice', keywords: ['wpm', 'speed', 'test'], route: 'typing-practice' },
  { id: 'cmd:confetti', title: 'Confetti', subtitle: 'Celebrate with a burst of confetti', category: 'Fun', icon: 'sparkles', keywords: ['party', 'celebrate'], specialAction: 'confetti' },

  // Settings, Personal Toggles & Utilities
  { id: 'cmd:settings', title: 'Settings', subtitle: 'Configure hotkeys, extensions, shortcuts and backups', category: 'nstart77', icon: 'settings', keywords: ['preferences', 'options', 'config'], specialAction: 'open-settings' },
  { id: 'cmd:themes', title: 'Theme Studio', subtitle: 'Customize colors, opacity, corner radius and themes', category: 'nstart77', icon: 'paintbrush', keywords: ['appearance', 'dark', 'light', 'colors'], specialAction: 'open-themes' },
  { id: 'cmd:toggle-compact', title: 'Toggle Compact Mode', subtitle: 'Switch launcher between Compact bar and Expanded list', category: 'nstart77', icon: 'layout-grid', keywords: ['compact', 'expanded', 'window mode'], specialAction: 'toggle-compact' },
  { id: 'util:reload-apps', title: 'Reload Applications & Games', subtitle: 'Rescan installed Windows apps and Steam/Epic games', category: 'nstart77', icon: 'refresh-cw', keywords: ['refresh', 'rescan', 'apps', 'games'], specialAction: 'reload-apps' },
  { id: 'cmd:check-updates', title: 'Check for Updates', subtitle: 'Check GitHub Releases for a newer version of nstart77', category: 'nstart77', icon: 'refresh-cw', keywords: ['update', 'upgrade', 'github', 'version', 'release'], specialAction: 'check-updates' },
  { id: 'cmd:quick-guide', title: 'Quick Guide (5-Step Tour)', subtitle: 'Interactive 5-step walkthrough of nstart77 features and shortcuts', category: 'nstart77', icon: 'book-open', keywords: ['help', 'guide', 'tour', 'tips', 'tooltips', 'how to', 'shortcuts'], specialAction: 'open-tour' },
  { id: 'cmd:quit', title: 'Quit nstart77', subtitle: 'Exit the background launcher and tray process', category: 'nstart77', icon: 'power', specialAction: 'quit' },

  // Developer & Personal Clipboard Utilities (100% Local)
  { id: 'util:uuid', title: 'Generate UUID', subtitle: 'Generate a random v4 UUID and copy to clipboard', category: 'Developer Utilities', icon: 'sparkles', keywords: ['guid', 'uuid', 'random', 'id'], specialAction: 'uuid' },
  { id: 'util:password', title: 'Generate Strong Password', subtitle: 'Generate a 20-character cryptographic password & copy', category: 'Developer Utilities', icon: 'lock', keywords: ['password', 'random', 'secret'], specialAction: 'password' },
  { id: 'util:my-ip', title: 'My IP Address', subtitle: 'Copy your local & public IP address to clipboard', category: 'Developer Utilities', icon: 'globe', keywords: ['ip', 'ipv4', 'network'], systemAction: 'my-ip' },
  { id: 'util:json-format', title: 'Format JSON in Clipboard', subtitle: 'Pretty-print JSON from clipboard and copy result', category: 'Developer Utilities', icon: 'terminal-square', keywords: ['json', 'pretty', 'format', 'lint'], specialAction: 'json-format' },
  { id: 'util:b64-encode', title: 'Base64 Encode', subtitle: 'Encode text to Base64 and copy to clipboard', category: 'Developer Utilities', icon: 'terminal-square', keywords: ['base64', 'encode'], specialAction: 'b64-encode', hasInlineArg: true, inlinePlaceholder: 'Text to Base64 encode...' },
  { id: 'util:b64-decode', title: 'Base64 Decode', subtitle: 'Decode Base64 string and copy to clipboard', category: 'Developer Utilities', icon: 'terminal-square', keywords: ['base64', 'decode'], specialAction: 'b64-decode', hasInlineArg: true, inlinePlaceholder: 'Base64 string to decode...' },
  { id: 'util:url-encode', title: 'URL Encode', subtitle: 'Percent-encode a URL or string and copy to clipboard', category: 'Developer Utilities', icon: 'link', keywords: ['url', 'encode', 'uri'], specialAction: 'url-encode', hasInlineArg: true, inlinePlaceholder: 'Text to URL encode...' },
  { id: 'util:url-decode', title: 'URL Decode', subtitle: 'Decode percent-encoded URL text and copy to clipboard', category: 'Developer Utilities', icon: 'link', keywords: ['url', 'decode', 'uri'], specialAction: 'url-decode', hasInlineArg: true, inlinePlaceholder: 'Encoded URL text...' },
  { id: 'util:word-count', title: 'Count Words & Characters in Clipboard', subtitle: 'Count words, lines and characters in clipboard text', category: 'Developer Utilities', icon: 'book-open', keywords: ['word count', 'characters', 'lines', 'clipboard'], specialAction: 'word-count' },

  // Run Command
  { id: 'cmd:win-run', title: 'Run Command', subtitle: 'Execute a Windows shell command, path or URI', category: 'System', icon: 'terminal-square', keywords: ['win+r', 'exec', 'shell'], systemAction: 'run-command', hasInlineArg: true, inlinePlaceholder: 'Command or URI (e.g. wt, cmd, regedit)...' },

  // Direct System Actions
  { id: 'sys:lock', title: 'Lock Screen', subtitle: 'Lock your Windows workstation immediately', category: 'System Actions', icon: 'lock', systemAction: 'lock-screen' },
  { id: 'sys:sleep', title: 'Sleep', subtitle: 'Put your computer to sleep', category: 'System Actions', icon: 'moon', systemAction: 'sleep' },
  { id: 'sys:empty-trash', title: 'Empty Recycle Bin', subtitle: 'Permanently empty the Windows Recycle Bin', category: 'System Actions', icon: 'trash-2', keywords: ['trash', 'bin'], systemAction: 'empty-trash' },
  { id: 'sys:theme-toggle', title: 'Toggle System Dark / Light Mode', subtitle: 'Switch Windows theme between Dark and Light', category: 'System Actions', icon: 'sun-moon', keywords: ['appearance', 'dark mode', 'light mode'], systemAction: 'toggle-system-theme' },
  { id: 'sys:vol-up', title: 'Turn Volume Up', subtitle: 'Increase system audio volume', category: 'System Actions', icon: 'volume-2', systemAction: 'volume-up' },
  { id: 'sys:vol-down', title: 'Turn Volume Down', subtitle: 'Decrease system audio volume', category: 'System Actions', icon: 'volume-1', systemAction: 'volume-down' },
  { id: 'sys:vol-mute', title: 'Toggle Mute', subtitle: 'Mute or unmute system audio', category: 'System Actions', icon: 'volume-x', systemAction: 'volume-mute' },
  { id: 'sys:screenshot', title: 'Take Screenshot', subtitle: 'Open Windows Snipping Tool capture', category: 'System Actions', icon: 'camera', keywords: ['snip', 'capture'], systemAction: 'screenshot' },
  { id: 'sys:show-desktop', title: 'Show Desktop', subtitle: 'Minimize all open windows', category: 'System Actions', icon: 'monitor', systemAction: 'show-desktop' },
  { id: 'sys:taskmgr', title: 'Open Task Manager', subtitle: 'Launch Windows Task Manager', category: 'System Actions', icon: 'cpu', systemAction: 'task-manager' },
  { id: 'sys:win-settings', title: 'Open Windows Settings', subtitle: 'Launch Windows Settings app', category: 'System Actions', icon: 'sliders', systemAction: 'windows-settings' },
  { id: 'sys:restart-explorer', title: 'Restart Explorer', subtitle: 'Restart Windows Explorer shell process', category: 'System Actions', icon: 'refresh-cw', systemAction: 'restart-explorer' },
  { id: 'sys:sign-out', title: 'Sign Out', subtitle: 'Sign out of current Windows user session', category: 'System Actions', icon: 'log-out', systemAction: 'sign-out' },
  { id: 'sys:restart', title: 'Restart Computer', subtitle: 'Restart Windows', category: 'System Actions', icon: 'rotate-cw', systemAction: 'restart' },
  { id: 'sys:shutdown', title: 'Shut Down Computer', subtitle: 'Power off Windows', category: 'System Actions', icon: 'power', systemAction: 'shutdown' },

  // Windows Settings Deep Links
  { id: 'winset:wifi', title: 'Wi-Fi Settings', subtitle: 'Open Windows Wi-Fi & wireless settings', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:network-wifi', keywords: ['wifi', 'wireless', 'network'] },
  { id: 'winset:bluetooth', title: 'Bluetooth & Devices Settings', subtitle: 'Manage Bluetooth devices and peripherals', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:bluetooth', keywords: ['bluetooth', 'devices', 'mouse', 'keyboard'] },
  { id: 'winset:display', title: 'Display Settings', subtitle: 'Monitors, resolution, scaling and HDR', category: 'Windows Settings', icon: 'monitor', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:display', keywords: ['screen', 'resolution', 'monitor', 'refresh rate'] },
  { id: 'winset:sound', title: 'Sound Settings', subtitle: 'Output, input devices and system volume', category: 'Windows Settings', icon: 'volume-2', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:sound', keywords: ['audio', 'mic', 'speakers', 'headphones'] },
  { id: 'winset:power', title: 'Power & Battery Settings', subtitle: 'Power mode, screen timeout and sleep settings', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:powersleep', keywords: ['battery', 'sleep', 'power plan'] },
  { id: 'winset:storage', title: 'Storage Settings', subtitle: 'Disk usage, Storage Sense and cleanup', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:storagesense', keywords: ['disk', 'space', 'drive'] },
  { id: 'winset:apps', title: 'Installed Apps Settings', subtitle: 'View, modify or uninstall Windows apps', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:appsfeatures', keywords: ['uninstall', 'programs', 'apps'] },
  { id: 'winset:startup', title: 'Startup Apps Settings', subtitle: 'Configure apps that launch at login', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:startupapps', keywords: ['startup', 'boot', 'autostart'] },
  { id: 'winset:personalization', title: 'Personalization Settings', subtitle: 'Wallpaper, colors and lock screen', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:personalization', keywords: ['wallpaper', 'colors', 'themes'] },
  { id: 'winset:taskbar', title: 'Taskbar Settings', subtitle: 'Taskbar alignment, behaviors and tray icons', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:taskbar', keywords: ['taskbar', 'tray'] },
  { id: 'winset:datetime', title: 'Date & Time Settings', subtitle: 'Timezone, clock and automatic time sync', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:dateandtime', keywords: ['clock', 'timezone'] },
  { id: 'winset:privacy', title: 'Privacy & Security Settings', subtitle: 'Windows Security, permissions and camera/mic access', category: 'Windows Settings', icon: 'lock', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:privacy', keywords: ['security', 'defender', 'permissions'] },
  { id: 'winset:update', title: 'Windows Update Settings', subtitle: 'Check for Windows updates and restart options', category: 'Windows Settings', icon: 'refresh-cw', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:windowsupdate', keywords: ['update', 'patch'] },
  { id: 'winset:network', title: 'Network & Internet Settings', subtitle: 'Ethernet, VPN, proxy and hotspot', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:network', keywords: ['vpn', 'ethernet', 'proxy'] },
  { id: 'winset:about', title: 'About This PC Settings', subtitle: 'Windows version, hardware specs and PC name', category: 'Windows Settings', icon: 'sliders', extensionId: 'windows-settings', systemAction: 'open-url', msSettingsUri: 'ms-settings:about', keywords: ['specs', 'ram', 'cpu', 'windows version'] },

  // Individual Window Management root commands (so they're searchable directly from Root like Raycast!)
  ...WINDOW_LAYOUTS.map((w) => ({
    id: `wm:${w.id}`,
    title: w.title,
    subtitle: w.subtitle,
    category: 'Window Management',
    icon: 'layout',
    extensionId: 'window-management',
    keywords: ['window', 'snap', 'tile', w.id.replace(/-/g, ' ')],
    wmLayout: w.id,
  })),

  // Recommended App Packs + AI Commands (data/aiPackCommands.ts)
  ...AI_AND_APP_PACK_COMMANDS,
];
