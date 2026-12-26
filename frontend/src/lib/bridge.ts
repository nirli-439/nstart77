export interface AppInfo {
  id: string;
  name: string;
  path: string;
  arguments?: string;
  workingDirectory?: string;
  iconUrl?: string;
  source: string;
}

export interface ClipboardItem {
  id: number;
  kind: 'text' | 'link' | 'color' | 'image' | 'files';
  content: string;
  preview: string;
  imageUrl?: string;
  sourceApp?: string;
  charCount: number;
  wordCount: number;
  imageWidth?: number;
  imageHeight?: number;
  ocrText?: string;
  pinned: boolean;
  createdAt: number;
  updatedAt: number;
}

export interface SnippetItem {
  id: number;
  name: string;
  keyword: string;
  content: string;
  category: string;
  enabled: boolean;
  createdAt?: number;
  updatedAt?: number;
}

export interface QuicklinkItem {
  id: number;
  name: string;
  link: string;
  openWith?: string;
  icon: string;
  createdAt?: number;
}

export interface NoteItem {
  id: number;
  title: string;
  content: string;
  pinned: boolean;
  createdAt: number;
  updatedAt: number;
}

export interface CommandOverride {
  commandId: string;
  alias?: string;
  hotkey?: string;
  enabled: boolean;
  pinned: boolean;
}

export interface FrecencyEntry {
  itemId: string;
  count: number;
  lastUsedAt: number;
  /** Unix-ms timestamps of the most recent uses (oldest first, capped host-side). */
  history?: number[];
}

export interface FileSearchResult {
  matchKind?: 'exact' | 'stem' | 'prefix' | 'contains' | 'mixed' | 'path' | null;
  name: string;
  path: string;
  directory: string;
  extension: string;
  isDirectory: boolean;
  sizeBytes: number;
  modifiedAt: number;
}

export interface FilePreview {
  kind: 'text' | 'image' | 'binary' | 'directory' | 'none';
  textContent?: string;
  imageUrl?: string;
  sizeBytes: number;
  modifiedAt: number;
  lineCount?: number;
}

export interface ProcessInfo {
  pid: number;
  name: string;
  windowTitle?: string;
  memoryMb: number;
  path?: string;
}

export interface ScriptCommand {
  id: string;
  title: string;
  path: string;
  extension: string;
  mode: string;
  packageName: string;
  description?: string;
  icon?: string;
  arguments: { index: number; placeholder: string; optional: boolean }[];
}

export interface ScriptRunResult {
  exitCode: number;
  stdout: string;
  stderr: string;
  durationMs: number;
}

export interface ColorHistoryItem {
  id: number;
  hex: string;
  rgb: string;
  hsl: string;
  createdAt: number;
}

export interface CalcHistoryItem {
  id: number;
  expression: string;
  result: string;
  kind: string;
  createdAt: number;
}

export interface FocusSessionItem {
  id: number;
  label: string;
  durationMinutes: number;
  completed: boolean;
  startedAt: number;
}

export interface CustomTheme {
  id: string;
  name: string;
  appearance: 'dark' | 'light';
  background: string;
  backgroundSecondary: string;
  foreground: string;
  accent: string;
  opacity: number;
  radius: number;
  fontScale: number;
}

export interface HotkeyStatus {
  requestedLauncherHotkey: string;
  activeLauncherHotkey: string;
  fallbackUsed: boolean;
  conflictMessage?: string;
  notesHotkey: string;
  clipboardHotkey: string;
  dictationHotkey?: string;
  dictationConflict?: string;
}

export interface ChromeEntry {
  kind: 'tab' | 'topsite' | 'history' | 'download' | 'bookmark' | 'extension';
  title: string;
  url: string;
  folder?: string;
  profile: string;
  visitCount: number;
  lastVisitAt: number;
  windowHandle?: number;
  tabIndex?: number;
  isActive?: boolean;
  faviconUrl?: string;
  filePath?: string;
  fileSizeBytes?: number;
  description?: string;
}

export interface StartupApp {
  name: string;
  command: string;
  location: string;
  enabled: boolean;
}

export interface OpenWindow {
  hwnd: number;
  pid: number;
  title: string;
  processName: string;
  executablePath?: string;
  iconUrl?: string;
  isMinimized: boolean;
  isTopmost: boolean;
  memoryMb: number;
}

export interface AppControlConn {
  remoteAddress: string;
  remotePort: number;
  state: string;
}

export interface AppControlApp {
  key: string;
  name: string;
  processName: string;
  company?: string;
  version?: string;
  executablePath?: string;
  iconUrl?: string;
  pids: number[];
  processCount: number;
  mainHwnd: number;
  windowTitle?: string;
  cpuPercent: number;
  memoryMb: number;
  threads: number;
  priority: string;
  isSuspended: boolean;
  isEcoMode: boolean;
  isFirewallBlocked: boolean;
  connections: AppControlConn[];
}

export interface AppControlSnapshot {
  cpuPercent: number;
  memoryUsedGb: number;
  memoryTotalGb: number;
  memoryLoadPercent: number;
  totalProcesses: number;
  totalConnections: number;
  apps: AppControlApp[];
}

export interface AppControlEvent {
  timestamp: number;
  kind: 'started' | 'exited';
  name: string;
  company?: string;
  pid: number;
  path?: string;
  source: 'live' | 'appcontrol-db';
}

export interface AppControlRule {
  id: string;
  name: string;
  executablePath: string;
  action: string;
  value: string;
  enabled: boolean;
  source: string;
}

export interface ChromePageLink {
  title: string;
  url: string;
}

export interface ChromePageContent {
  title: string;
  url: string;
  windowHandle: number;
  headings: string[];
  text: string;
  links: ChromePageLink[];
  wordCount: number;
  charCount: number;
  source: 'uia-live' | 'http-fetch' | 'empty';
}

export interface CaptureResult {
  fileName: string;
  path: string;
  previewUrl: string;
  width: number;
  height: number;
  createdAt: number;
}

export interface CustomExtensionCommand {
  id: string;
  title: string;
  subtitle: string;
  kind: 'script' | 'shell' | 'url' | 'http';
  mode?: 'toast' | 'copy' | 'output' | 'list';
  command: string;
  placeholder?: string;
  keywords?: string[];
}

export interface CustomExtension {
  id: string;
  name: string;
  description: string;
  author: string;
  category: string;
  icon: string;
  version?: string;
  homepage?: string;
  folderPath: string;
  commands: CustomExtensionCommand[];
}

export interface NetworkPortInfo {
  protocol: string;
  localAddress: string;
  localPort: number;
  state: string;
  pid: number;
  processName: string;
}

export interface NetworkInterfaceInfo {
  name: string;
  description: string;
  type: string;
  status: string;
  ipv4: string;
  mac: string;
}

export interface WindowsServiceInfo {
  name: string;
  displayName: string;
  status: string;
  startType: string;
}

export interface ProjectEntry {
  name: string;
  path: string;
  source: string;
  branch?: string;
}

export interface DiskDriveInfo {
  name: string;
  label: string;
  totalGb: number;
  freeGb: number;
  usedPercent: number;
}

export interface SystemDashboardInfo {
  machineName: string;
  osVersion: string;
  cpuCores: number;
  totalRamGb: number;
  usedRamGb: number;
  ramUsedPercent: number;
  uptime: string;
  batteryPercent?: number;
  batteryCharging?: boolean;
  drives: DiskDriveInfo[];
}

export interface DockerContainerInfo {
  id: string;
  name: string;
  image: string;
  state: string;
  status: string;
  ports: string;
}

export interface WslDistroInfo {
  name: string;
  state: string;
  version: string;
  isDefault: boolean;
}

export interface SshHostInfo {
  alias: string;
  hostName: string;
  user: string;
  port: string;
  identityFile: string;
}

export interface EnvVarInfo {
  name: string;
  value: string;
  scope: string;
  isPathEntry: boolean;
  pathExists?: boolean;
}

export interface BootstrapData {
  settings: Record<string, string>;
  systemAppearance?: 'dark' | 'light';
  hotkeyStatus: HotkeyStatus;
  frecency: FrecencyEntry[];
  overrides: CommandOverride[];
  customThemes: CustomTheme[];
  extensionStates?: Record<string, boolean>;
  localExtensions?: CustomExtension[];
  dataDir: string;
}

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (msg: unknown) => void;
        addEventListener: (type: 'message', listener: (ev: { data: unknown }) => void) => void;
      };
    };
  }
}

export interface UpdateCheckInfo {
  currentVersion: string;
  latestVersion: string;
  updateAvailable: boolean;
  releaseName: string;
  releaseNotes: string;
  releaseUrl: string;
  publishedAt: string;
  assetName?: string;
  downloadUrl?: string;
  assetSizeBytes: number;
  checksumsUrl?: string;
  isSelfContained: boolean;
  error?: string;
}

export interface UpdateProgressEvent {
  stage: 'checking' | 'downloading' | 'verifying' | 'extracting' | 'restarting' | 'error';
  percent: number;
  message: string;
}

export interface FileIndexStatus {
  isIndexing: boolean;
  indexedCount: number;
  directoriesScanned: number;
  totalTopDirs: number;
  completedTopDirs: number;
  percent: number;
  currentFolder: string;
  lastIndexedAt: number;
  scopes: string[];
}

export interface PackageItem {
  id: string;
  name: string;
  version: string;
  source: 'winget' | 'msstore' | 'chocolatey' | string;
  manager: 'winget' | 'choco' | string;
  summary: string;
  author: string;
  packageUrl: string;
  installCommand: string;
}

export interface PackageManagerStatus {
  wingetAvailable: boolean;
  chocoAvailable: boolean;
}

export interface KeyRemapRule {
  id: string;
  trigger: string;
  action: string;
  target: string;
  enabled: boolean;
  description?: string;
}

export interface GoogleDriveRoot {
  accountLabel: string;
  rootPath: string;
  kind: string;
  ignored?: boolean;
}

export interface GoogleDriveItem {
  name: string;
  path: string;
  directory: string;
  driveLabel: string;
  section: string;
  extension: string;
  kind: 'folder' | 'doc' | 'sheet' | 'slide' | 'pdf' | 'image' | 'video' | 'file' | string;
  isDirectory: boolean;
  sizeBytes: number;
  modifiedAt: number;
}

export interface GoogleDriveIndexStatus {
  isIndexing: boolean;
  indexedCount: number;
  directoriesScanned: number;
  percent: number;
  currentFolder: string;
  lastIndexedAt: number;
  detectedDrives: GoogleDriveRoot[];
}

export interface CurrencyConfig {
  code: string;
  name: string;
  symbol: string;
  customRate?: number;
}

export interface CurrencyRatesResponse {
  rates: Record<string, number>;
  updatedAt: number;
  source: 'live' | 'cached' | 'offline';
}

export interface GeminiDesktopStatus {
  installed: boolean;
  running: boolean;
  executablePath?: string;
  detectedShortcut?: string;
  detectedStcShortcut?: string;
  shortcutConflictsWithLauncher: boolean;
  triggerMode: 'auto' | 'launch' | 'shortcut' | string;
  newChat?: boolean;
  autoSubmit: boolean;
}

type Pending = { resolve: (v: any) => void; reject: (e: Error) => void; timer?: ReturnType<typeof setTimeout> };
const pending = new Map<string, Pending>();
const listeners = new Map<string, Set<(payload: any) => void>>();
let seq = 0;

if (typeof window !== 'undefined' && window.chrome?.webview) {
  window.chrome.webview.addEventListener('message', (ev) => {
    const data = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data;
    if (!data) return;
    if (data.id && pending.has(data.id)) {
      const p = pending.get(data.id)!;
      pending.delete(data.id);
      clearTimeout(p.timer);
      if (data.error) p.reject(new Error(data.error.message || 'Bridge error'));
      else p.resolve(data.result);
      return;
    }
    if (data.event && listeners.has(data.event)) {
      for (const cb of listeners.get(data.event)!) cb(data.payload);
    }
  });
}

export const isWebViewHost = Boolean(typeof window !== 'undefined' && window.chrome?.webview);

export function onBridgeEvent<T = any>(event: string, cb: (payload: T) => void): () => void {
  if (!listeners.has(event)) listeners.set(event, new Set());
  listeners.get(event)!.add(cb);
  return () => listeners.get(event)?.delete(cb);
}

export function callBridge<T = any>(method: string, params?: Record<string, any>, timeoutMs = 0): Promise<T> {
  if (!window.chrome?.webview) {
    return mockCall<T>(method, params);
  }
  const id = `req_${++seq}_${Date.now()}`;
  return new Promise<T>((resolve, reject) => {
    const timer = timeoutMs > 0 ? setTimeout(() => {
      pending.delete(id);
      reject(new Error('The app did not respond. Please retry.'));
    }, timeoutMs) : undefined;
    pending.set(id, { resolve, reject, timer });
    try { window.chrome!.webview!.postMessage({ id, method, params: params ?? {} }); }
    catch (error) {
      clearTimeout(timer);
      pending.delete(id);
      reject(error);
    }
  });
}

// Browser-only mock fallback for fast Vite preview/testing
const mockStore = {
  settings: {
    launcherHotkey: 'Alt+Space',
    notesHotkey: 'Alt+Shift+N',
    clipboardHotkey: 'Alt+Shift+V',
    dictationHotkey: 'Alt+H',
    themeId: 'raycast-dark',
    compactMode: 'false',
    snippetAutoExpand: 'true',
    windowGap: '8',
    almostMaximizeRatio: '0.9',
  } as Record<string, string>,
  clipboard: [
    { id: 1, kind: 'text', content: 'npm run build && dotnet build', preview: 'npm run build && dotnet build', sourceApp: 'WindowsTerminal', charCount: 29, wordCount: 5, pinned: true, createdAt: Date.now() - 60000, updatedAt: Date.now() - 60000 },
    { id: 2, kind: 'color', content: '#FF6363', preview: '#FF6363', sourceApp: 'Code', charCount: 7, wordCount: 1, pinned: false, createdAt: Date.now() - 180000, updatedAt: Date.now() - 180000 },
    { id: 3, kind: 'link', content: 'https://github.com/storytold/craft-anything', preview: 'https://github.com/storytold/craft-anything', sourceApp: 'chrome', charCount: 43, wordCount: 1, pinned: false, createdAt: Date.now() - 360000, updatedAt: Date.now() - 360000 },
  ] as ClipboardItem[],
  snippets: [
    { id: 1, name: "Today's Date", keyword: '!date', content: '{date}', category: 'Dates', enabled: true },
    { id: 2, name: 'Shrug', keyword: '!shrug', content: '¯\\_(ツ)_/¯', category: 'Fun', enabled: true },
  ] as SnippetItem[],
  quicklinks: [
    { id: 1, name: 'Google Search', link: 'https://www.google.com/search?q={query}', icon: 'search' },
    { id: 2, name: 'GitHub Search', link: 'https://github.com/search?q={query}', icon: 'code' },
  ] as QuicklinkItem[],
  notes: [
    { id: 1, title: 'Quick Scratchpad', content: '# Welcome\n\n- [ ] Test Floating Notes', pinned: true, createdAt: Date.now(), updatedAt: Date.now() },
  ] as NoteItem[],
};

async function mockCall<T>(method: string, params?: Record<string, any>): Promise<T> {
  switch (method) {
    case 'bootstrap.get':
      return {
        settings: mockStore.settings,
        systemAppearance: 'dark',
        hotkeyStatus: { requestedLauncherHotkey: 'Alt+Space', activeLauncherHotkey: 'Alt+Space', fallbackUsed: false, notesHotkey: 'Alt+Shift+N', clipboardHotkey: 'Alt+Shift+V' },
        frecency: [],
        overrides: [],
        customThemes: [],
        extensionStates: {},
        localExtensions: [],
        dataDir: 'C:\\Users\\user\\AppData\\Local\\nstart77',
      } as T;
    case 'games.list': return [] as T;
    case 'apps.uninstall': return { ok: true, message: 'Launched uninstaller' } as T;
    case 'clipboard.readText': return '' as T;
    case 'extensions.list':
      return { states: {}, local: [], directory: '' } as T;
    case 'chrome.search': return [] as T;
    case 'chrome.readPage':
      return { title: '', url: '', windowHandle: 0, headings: [], text: '', links: [], wordCount: 0, charCount: 0, source: 'empty' } as T;
    case 'google.suggest': return params?.query ? [params.query, `${params.query} docs`] as T : [] as T;
    case 'translate.run': return { translatedText: params?.text ? `[${params.targetLang}] ${params.text}` : '', detectedSource: 'en' } as T;
    case 'capture.list': return [] as T;
    case 'apps.snapshot':
    case 'apps.list':
      return [
        { id: 'app:wt', name: 'Windows Terminal', path: 'wt.exe', source: 'system' },
        { id: 'app:notepad', name: 'Notepad', path: 'notepad.exe', source: 'system' },
        { id: 'app:explorer', name: 'File Explorer', path: 'explorer.exe', source: 'system' },
      ] as T;
    case 'clipboard.list': return mockStore.clipboard as T;
    case 'snippets.list': return mockStore.snippets as T;
    case 'quicklinks.list': return mockStore.quicklinks as T;
    case 'notes.list': return mockStore.notes as T;
    case 'files.search': return [] as T;
    case 'files.indexStatus':
    case 'files.reindex':
      return {
        isIndexing: false,
        indexedCount: 0,
        directoriesScanned: 0,
        totalTopDirs: 0,
        completedTopDirs: 0,
        percent: 100,
        currentFolder: '',
        lastIndexedAt: 0,
        scopes: [],
      } as T;
    case 'files.resetScopes': return [] as T;
    case 'files.pickFolder': return null as T;
    case 'files.ignoreFolder': return { ok: true, message: 'Ignored folder from file indexing', excluded: [] } as T;
    case 'packages.status':
      return { wingetAvailable: true, chocoAvailable: false } as T;
    case 'packages.search':
      return [] as T;
    case 'packages.install':
    case 'packages.upgrade':
    case 'packages.uninstall':
    case 'packages.installChoco':
      return { ok: true, message: 'Launched package operation' } as T;
    case 'app.createShortcuts':
      return { ok: true, message: 'Created Start Menu & Desktop shortcuts' } as T;
    case 'app.launcherReady':
      return true as T;
    case 'keyboard.setRemapPaused':
    case 'keyboard.setCaptureMode':
    case 'keyboard.resetRemaps':
    case 'keyboard.switchLanguage':
      return true as T;
    case 'gdrive.status':
    case 'gdrive.reindex':
      return {
        isIndexing: false,
        indexedCount: 0,
        directoriesScanned: 0,
        percent: 100,
        currentFolder: '',
        lastIndexedAt: 0,
        detectedDrives: [],
      } as T;
    case 'gdrive.search': return [] as T;
    case 'gdrive.resolveLink': return null as T;
    case 'gdrive.preview': return { kind: 'none', sizeBytes: 0, modifiedAt: 0 } as T;
    case 'gdrive.ignoreFolder': return { ok: true, message: 'Ignored folder from Google Drive indexing', excluded: [] } as T;
    case 'gdrive.setDriveIgnored': return { ok: true, message: 'Updated drive ignore state', ignored: [] } as T;
    case 'system.processes': return [{ pid: 1000, name: 'chrome', memoryMb: 420.5, windowTitle: 'New Tab' }] as T;
    case 'wm.listWindows': return [] as T;
    case 'appcontrol.snapshot':
      return { cpuPercent: 4.2, memoryUsedGb: 12.1, memoryTotalGb: 32, memoryLoadPercent: 38, totalProcesses: 140, totalConnections: 24, apps: [] } as T;
    case 'appcontrol.events': return [] as T;
    case 'appcontrol.rules': return [] as T;
    case 'appcontrol.startup': return [] as T;
    case 'scripts.list': return [] as T;
    case 'color.history': return [{ id: 1, hex: '#FF6363', rgb: 'rgb(255, 99, 99)', hsl: 'hsl(0, 100%, 69%)', createdAt: Date.now() }] as T;
    case 'calc.history': return [] as T;
    case 'calc.currencyRates': return { rates: {}, updatedAt: 0, source: 'offline' } as T;
    case 'gemini.status':
      return {
        installed: false,
        running: false,
        triggerMode: 'auto',
        autoSubmit: true,
        shortcutConflictsWithLauncher: false,
      } as T;
    case 'gemini.ask':
      return { ok: true, message: 'Opened Gemini Desktop popup' } as T;
    case 'dictation.toggle':
    case 'dictation.cancel':
    case 'dictation.downloadModel':
    case 'dictation.deleteModel':
      return { ok: true, message: '' } as T;
    case 'dictation.models':
      return [
        { id: 'tiny', label: 'Tiny', note: 'Fastest, least accurate', sizeBytes: 77691713, installed: false, selected: false, downloading: false, received: 0, total: 77691713 },
        { id: 'base', label: 'Base', note: 'Fast and good (recommended)', sizeBytes: 147951465, installed: true, selected: true, downloading: false, received: 0, total: 147951465 },
      ] as T;
    case 'dictation.microphones':
      return [{ index: 0, name: 'Microphone (Mock)', channels: 1 }] as T;
    case 'gemini.pickExe':
      return null as T;
    case 'focus.sessions': return [] as T;
    case 'update.check':
    case 'update.status':
      return {
        currentVersion: '1.1.0',
        latestVersion: '1.1.0',
        updateAvailable: false,
        releaseName: 'nLaunch v1.1.0',
        releaseNotes: '',
        releaseUrl: 'https://github.com/nirli-439/nstart77/releases',
        publishedAt: '',
        assetSizeBytes: 0,
        isSelfContained: true,
      } as T;
    case 'update.install':
      return { ok: false, message: 'Mock mode' } as T;
    case 'settings.bootstrap': return mockCall<T>('bootstrap.get');
    case 'settings.set':
      if (params?.key) mockStore.settings[params.key] = params.value;
      return { requestedLauncherHotkey: 'Alt+Space', activeLauncherHotkey: 'Alt+Space', fallbackUsed: false, notesHotkey: 'Alt+Shift+N', clipboardHotkey: 'Alt+Shift+V' } as T;
    default:
      return true as T;
  }
}
