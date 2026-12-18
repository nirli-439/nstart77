import React, { useEffect, useMemo, useRef, useState } from 'react';
import { parseKeyRemaps } from '../lib/keyRemaps';
import {
  AppWindow, BookOpen, Camera, ChevronLeft, ChevronRight, Clipboard, Code2, Coins, Command, Compass,
  Cpu, Download, Eye, EyeOff, FolderOpen, FolderSearch, Gamepad2, HardDrive, Info, Keyboard, Languages, LayoutGrid,
  Link2, Mic, Paintbrush, Plus, RefreshCw, RotateCcw, Scissors, Search, Settings, Sliders, Smile,
  Sparkles, StickyNote, Terminal, Timer, Trash2, Upload, Wrench, Puzzle,
} from 'lucide-react';
import {
  AppInfo, BootstrapData, callBridge, CommandOverride, CurrencyConfig, CurrencyRatesResponse, CustomTheme, FileIndexStatus, GeminiDesktopStatus, GoogleDriveIndexStatus, HotkeyStatus, isWebViewHost, KeyRemapRule,
  onBridgeEvent, UpdateCheckInfo, UpdateProgressEvent,
} from '../lib/bridge';
import { AiSettingsSection } from '../components/AiSettingsSection';
import { HerdrSettingsSection } from '../components/HerdrSettingsSection';
import { DownloadsStackSettingsSection } from '../components/DownloadsStackSettingsSection';
import { AddonsSettingsSection } from '../components/AddonsSettingsSection';
import { NovaActivitySettings } from '../components/NovaActivitySettings';
import { NotificationChatSettings } from '../components/NotificationChatSettings';
import { DictationSettingsSection } from '../components/DictationSettingsSection';
import { applyThemeToDocument, BUNDLED_THEMES, resolveEffectiveThemeId } from '../lib/themes';
import { LookAndFeelSettings } from '../components/LookAndFeelSettings';
import { SearchBarSettings } from '../components/SearchBarSettings';
import { CURRENCY_CATALOG, DEFAULT_CURRENCIES, getEffectiveRate, parseCurrenciesSetting } from '../lib/calculator';
import { sanitizeName, USER_NAME_MAX } from '../lib/greeting';
import { PERSONAL_COMMANDS, PersonalCommandDef } from '../data/commands';
import { isSimpleMode } from '../lib/simpleMode';

type NavId =
  | 'general'
  | 'launcher'
  | 'shortcuts'
  | 'keyboard'
  | 'advanced'
  | 'about'
  | 'addons'
  | 'applications'
  | 'appcontrol'
  | 'browser'
  | 'calculator'
  | 'clipboard'
  | 'developer'
  | 'dictation'
  | 'emoji'
  | 'file-search'
  | 'gemini'
  | 'herdr'
  | 'downloads-stack'
  | 'google-drive'
  | 'games'
  | 'navigation'
  | 'quicklinks'
  | 'raycast'
  | 'focus'
  | 'notes'
  | 'run'
  | 'screenshots'
  | 'scripts'
  | 'snippets'
  | 'system-actions'
  | 'translator'
  | 'typing-practice'
  | 'window-management'
  | 'windows-settings';

interface NavDef {
  id: NavId;
  label: string;
  section: 'core' | 'ext';
  iconBg?: string;
  extensionId?: string;
  keywords?: string[];
  renderIcon: () => React.ReactNode;
}

const DEFAULT_APP_SCOPES = [
  '~\\AppData\\Roaming\\Microsoft\\Internet Explorer\\Quick Launch\\User Pinned\\TaskBar',
  '~\\AppData\\Roaming\\Microsoft\\Windows\\Start Menu',
  '~\\Desktop',
  'C:\\ProgramData\\Microsoft\\Windows\\Start Menu',
  'C:\\Users\\Public\\Desktop',
];

/** Settings pages shown in Simple mode (lib/simpleMode.ts); the rest come back when it is turned off. */
const SIMPLE_NAV = new Set<string>(['general', 'launcher', 'shortcuts', 'keyboard', 'advanced', 'about', 'applications', 'games', 'calculator', 'clipboard', 'file-search']);

const NAV_ITEMS: NavDef[] = [
  // Core Settings
  { id: 'general', label: 'General', section: 'core', keywords: ['startup', 'tray', 'hotkey', 'appearance', 'theme', 'window mode', 'compact'], renderIcon: () => <Settings size={14} /> },
  { id: 'launcher', label: 'Launcher', section: 'core', keywords: ['monitor', 'frecency', 'behavior'], renderIcon: () => <LayoutGrid size={14} /> },
  { id: 'shortcuts', label: 'Shortcuts', section: 'core', keywords: ['alias', 'hotkey', 'commands'], renderIcon: () => <Command size={14} /> },
  { id: 'keyboard', label: 'Keyboard', section: 'core', keywords: ['start menu', 'win key', 'notes', 'clipboard'], renderIcon: () => <Keyboard size={14} /> },
  { id: 'addons', label: 'Add-ons', section: 'core', keywords: ['add-ons', 'addons', 'extensions', 'task manager', 'clipboard manager', 'keep awake', 'caffeine', 'sleep', 'downloads stack', 'mister download manager', 'download manager', 'replace', 'win+v', 'ctrl+shift+esc', 'taskmgr'], renderIcon: () => <Puzzle size={14} /> },
  { id: 'advanced', label: 'Advanced', section: 'core', keywords: ['backup', 'export', 'import', 'data folder'], renderIcon: () => <Wrench size={14} /> },
  { id: 'about', label: 'About', section: 'core', keywords: ['version', 'craft anything'], renderIcon: () => <Info size={14} /> },

  // Extensions (alphabetical, personal-only — zero AI / Teams / Cloud / Pro)
  { id: 'appcontrol', label: 'AppControl', section: 'ext', extensionId: 'appcontrol', iconBg: 'linear-gradient(180deg, #10B981, #047857)', keywords: ['appcontrol', 'freeze', 'eco mode', 'firewall', 'startup', 'process'], renderIcon: () => <Cpu size={12} color="#fff" /> },
  { id: 'applications', label: 'Applications', section: 'ext', iconBg: 'linear-gradient(180deg, #3B82F6, #1D4ED8)', keywords: ['apps', 'scopes', 'deep search', 'exe', 'launch'], renderIcon: () => <AppWindow size={12} color="#fff" /> },
  { id: 'browser', label: 'Browser', section: 'ext', extensionId: 'google-chrome', iconBg: 'linear-gradient(180deg, #0EA5E9, #0369A1)', keywords: ['chrome', 'bookmarks', 'history'], renderIcon: () => <Compass size={12} color="#fff" /> },
  { id: 'calculator', label: 'Calculator', section: 'ext', iconBg: 'linear-gradient(180deg, #F59E0B, #B45309)', keywords: ['math', 'units', 'currency', 'exchange', 'rates', 'usd', 'ils', 'eur', 'timezone'], renderIcon: () => <Sliders size={12} color="#fff" /> },
  { id: 'clipboard', label: 'Clipboard History', section: 'ext', iconBg: 'linear-gradient(180deg, #F97316, #C2410C)', keywords: ['copy', 'paste', 'ocr', 'retention', 'excluded apps'], renderIcon: () => <Clipboard size={12} color="#fff" /> },
  { id: 'developer', label: 'Developer', section: 'ext', extensionId: 'color-picker', iconBg: 'linear-gradient(180deg, #10B981, #047857)', keywords: ['color picker', 'kill process'], renderIcon: () => <Code2 size={12} color="#fff" /> },
  { id: 'dictation', label: 'Dictation', section: 'ext', iconBg: 'linear-gradient(180deg, #F43F5E, #BE123C)', keywords: ['dictation', 'dictate', 'voice', 'speech', 'speech to text', 'whisper', 'wispr', 'flow', 'microphone', 'mic', 'transcribe', 'push to talk', 'hebrew'], renderIcon: () => <Mic size={12} color="#fff" /> },
  { id: 'emoji', label: 'Emoji & Symbols', section: 'ext', iconBg: 'linear-gradient(180deg, #EC4899, #BE185D)', keywords: ['skin tone', 'unicode'], renderIcon: () => <Smile size={12} color="#fff" /> },
  { id: 'file-search', label: 'File Search', section: 'ext', iconBg: 'linear-gradient(180deg, #60A5FA, #2563EB)', keywords: ['folders', 'scopes', 'index', 'ignore', 'exclude', 'ignored folders'], renderIcon: () => <FolderSearch size={12} color="#fff" /> },
  { id: 'gemini', label: 'Gemini Desktop', section: 'ext', iconBg: 'linear-gradient(135deg, #4285F4, #8B5CF6, #EC4899)', keywords: ['gemini', 'google', 'popup', 'desktop', 'ask', 'chat', 'ai', 'chatgpt', 'claude', 'ai commands'], renderIcon: () => <Sparkles size={12} color="#fff" /> },
  { id: 'downloads-stack', label: 'Downloads Stack', section: 'ext', iconBg: 'linear-gradient(180deg, #38BDF8, #0369A1)', keywords: ['downloads', 'download', 'stack', 'downloads stack', 'recent downloads', 'ctrl+alt+d', 'taskbar', 'pin'], renderIcon: () => <Download size={12} color="#fff" /> },
  { id: 'herdr', label: 'Herdr', section: 'ext', iconBg: 'linear-gradient(180deg, #A16207, #713F12)', keywords: ['herdr', 'agents', 'claude code', 'codex', 'spaces', 'workspace', 'terminal', 'prompt'], renderIcon: () => <Terminal size={12} color="#fff" /> },
  { id: 'google-drive', label: 'Google Drive', section: 'ext', extensionId: 'google-drive', iconBg: 'linear-gradient(180deg, #34A853, #137333)', keywords: ['gdrive', 'google drive', 'sync', 'cloud', 'docs', 'sheets', 'ignore', 'exclude', 'ignored folders'], renderIcon: () => <HardDrive size={12} color="#fff" /> },
  { id: 'games', label: 'Games', section: 'ext', extensionId: 'games', iconBg: 'linear-gradient(180deg, #475569, #1E293B)', keywords: ['steam', 'epic'], renderIcon: () => <Gamepad2 size={12} color="#fff" /> },
  { id: 'navigation', label: 'Navigation', section: 'ext', iconBg: 'linear-gradient(180deg, #2563EB, #1E40AF)', keywords: ['switch windows', 'window switcher'], renderIcon: () => <Compass size={12} color="#fff" /> },
  { id: 'quicklinks', label: 'Quicklinks', section: 'ext', iconBg: 'linear-gradient(180deg, #8B5CF6, #6D28D9)', keywords: ['web search', 'urls', 'google', 'duckduckgo'], renderIcon: () => <Link2 size={12} color="#fff" /> },
  { id: 'raycast', label: 'nstart77', section: 'ext', iconBg: 'linear-gradient(180deg, #FF6363, #DC2626)', keywords: ['store', 'theme studio', 'confetti', 'quit', 'nstart77'], renderIcon: () => <Sparkles size={12} color="#fff" /> },
  { id: 'focus', label: 'Pomodoro Focus', section: 'ext', extensionId: 'pomodoro', iconBg: 'linear-gradient(180deg, #22C55E, #15803D)', keywords: ['timer', 'break', 'focus'], renderIcon: () => <Timer size={12} color="#fff" /> },
  { id: 'notes', label: 'Floating Notes', section: 'ext', extensionId: 'notes', iconBg: 'linear-gradient(180deg, #EF4444, #B91C1C)', keywords: ['markdown', 'opacity', 'topmost'], renderIcon: () => <StickyNote size={12} color="#fff" /> },
  { id: 'run', label: 'Run', section: 'ext', iconBg: 'linear-gradient(180deg, #3B82F6, #1E3A8A)', keywords: ['win+r', 'shell', 'command'], renderIcon: () => <Terminal size={12} color="#fff" /> },
  { id: 'screenshots', label: 'Screenshots', section: 'ext', extensionId: 'screen-capture', iconBg: 'linear-gradient(180deg, #06B6D4, #0E7490)', keywords: ['capture', 'snip', 'hud', 'cleanshot'], renderIcon: () => <Camera size={12} color="#fff" /> },
  { id: 'scripts', label: 'Script Commands', section: 'ext', iconBg: 'linear-gradient(180deg, #64748B, #334155)', keywords: ['powershell', 'python', 'bash', 'folder'], renderIcon: () => <Terminal size={12} color="#fff" /> },
  { id: 'snippets', label: 'Snippets', section: 'ext', iconBg: 'linear-gradient(180deg, #38BDF8, #0284C7)', keywords: ['auto expand', 'text expander', 'keywords'], renderIcon: () => <Scissors size={12} color="#fff" /> },
  { id: 'system-actions', label: 'System Actions', section: 'ext', iconBg: 'linear-gradient(180deg, #71717A, #3F3F46)', keywords: ['lock', 'sleep', 'volume', 'recycle bin', 'restart'], renderIcon: () => <Cpu size={12} color="#fff" /> },
  { id: 'translator', label: 'Translator', section: 'ext', extensionId: 'google-translate', iconBg: 'linear-gradient(180deg, #2563EB, #1D4ED8)', keywords: ['google translate', 'languages'], renderIcon: () => <Languages size={12} color="#fff" /> },
  { id: 'typing-practice', label: 'Typing Practice', section: 'ext', extensionId: 'typing-practice', iconBg: 'linear-gradient(180deg, #F43F5E, #BE123C)', keywords: ['wpm', 'speed'], renderIcon: () => <BookOpen size={12} color="#fff" /> },
  { id: 'window-management', label: 'Window Management', section: 'ext', extensionId: 'window-management', iconBg: 'linear-gradient(180deg, #0EA5E9, #0284C7)', keywords: ['snap', 'tile', 'gap', 'almost maximize', 'left half'], renderIcon: () => <LayoutGrid size={12} color="#fff" /> },
  { id: 'windows-settings', label: 'Windows Settings', section: 'ext', extensionId: 'windows-settings', iconBg: 'linear-gradient(180deg, #52525B, #27272A)', keywords: ['wifi', 'bluetooth', 'display', 'sound', 'ms-settings'], renderIcon: () => <Sliders size={12} color="#fff" /> },
];

function HotkeyInput({
  value,
  onChange,
  placeholder = 'Add Hotkey',
}: {
  value: string;
  onChange: (val: string) => void;
  placeholder?: string;
}) {
  const [recording, setRecording] = useState(false);

  return (
    <input
      readOnly
      className="ray-input"
      style={{
        width: 124,
        height: 28,
        padding: '0 8px',
        textAlign: 'center',
        cursor: 'pointer',
        borderColor: recording ? 'var(--accent)' : 'transparent',
        background: recording ? 'var(--color-surface-input)' : 'rgba(255,255,255,0.04)',
        color: value ? 'var(--color-text-primary)' : 'var(--color-text-tertiary)',
        fontFamily: 'var(--font-mono)',
        fontSize: 11.5,
      }}
      value={recording ? 'Press keys...' : value || placeholder}
      onFocus={() => setRecording(true)}
      onBlur={() => setRecording(false)}
      onKeyDown={(e) => {
        e.preventDefault();
        if (e.key === 'Escape') {
          setRecording(false);
          return;
        }
        if (e.key === 'Backspace' || e.key === 'Delete') {
          onChange('');
          setRecording(false);
          return;
        }
        if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return;
        const mods: string[] = [];
        if (e.ctrlKey) mods.push('Ctrl');
        if (e.altKey) mods.push('Alt');
        if (e.shiftKey) mods.push('Shift');
        if (mods.length === 0) return;
        const keyName = resolveDomKeyName(e);
        if (!keyName) return;
        onChange([...mods, keyName].join('+'));
        setRecording(false);
      }}
    />
  );
}

const SPECIAL_CODE_NAMES: Record<string, string> = {
  CapsLock: 'CapsLock',
  ScrollLock: 'ScrollLock',
  Insert: 'Insert',
  Delete: 'Delete',
  Home: 'Home',
  End: 'End',
  PageUp: 'PageUp',
  PageDown: 'PageDown',
  ArrowUp: 'Up',
  ArrowDown: 'Down',
  ArrowLeft: 'Left',
  ArrowRight: 'Right',
  Space: 'Space',
  Enter: 'Enter',
  Tab: 'Tab',
  Backspace: 'Backspace',
  Escape: 'Escape',
};

const VK_CODE_NAMES: Record<number, string> = {
  20: 'CapsLock',
  145: 'ScrollLock',
  32: 'Space',
  13: 'Enter',
  9: 'Tab',
  8: 'Backspace',
  27: 'Escape',
  45: 'Insert',
  46: 'Delete',
  36: 'Home',
  35: 'End',
  33: 'PageUp',
  34: 'PageDown',
  37: 'Left',
  38: 'Up',
  39: 'Right',
  40: 'Down',
};

function resolveDomKeyName(e: React.KeyboardEvent): string | null {
  if (e.code && SPECIAL_CODE_NAMES[e.code]) return SPECIAL_CODE_NAMES[e.code];
  const keyMatch = e.code?.match(/^Key([A-Z])$/);
  if (keyMatch) return keyMatch[1];
  const digitMatch = e.code?.match(/^Digit([0-9])$/);
  if (digitMatch) return digitMatch[1];
  const fMatch = e.code?.match(/^F([1-9]|1[0-9]|2[0-4])$/);
  if (fMatch) return `F${fMatch[1]}`;

  const kc = e.keyCode || e.which;
  if (kc && VK_CODE_NAMES[kc]) return VK_CODE_NAMES[kc];
  if (kc >= 48 && kc <= 57) return String.fromCharCode(kc);
  if (kc >= 65 && kc <= 90) return String.fromCharCode(kc);
  if (kc >= 112 && kc <= 135) return `F${kc - 111}`;

  if (
    !e.key ||
    e.key === 'Unidentified' ||
    e.key === 'Process' ||
    e.key === 'Dead' ||
    ['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)
  ) {
    return null;
  }
  return e.key === ' ' ? 'Space' : e.key.length === 1 ? e.key.toUpperCase() : e.key;
}

function RemapKeyInput({
  value,
  onChange,
  placeholder = 'Click & press key...',
  pauseHook = false,
}: {
  value: string;
  onChange: (val: string) => void;
  placeholder?: string;
  pauseHook?: boolean;
}) {
  const [recording, setRecording] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const onChangeRef = useRef(onChange);
  onChangeRef.current = onChange;

  useEffect(() => {
    if (!recording || !isWebViewHost) return;
    callBridge('keyboard.setCaptureMode', { capturing: true });
    const unsub = onBridgeEvent<{ key?: string; cancelled?: boolean }>('keyboard:capturedKey', (payload) => {
      if (!payload?.cancelled && payload?.key) {
        onChangeRef.current(payload.key);
      }
      setRecording(false);
      inputRef.current?.blur();
    });
    return () => {
      unsub();
      callBridge('keyboard.setCaptureMode', { capturing: false });
    };
  }, [recording]);

  return (
    <input
      ref={inputRef}
      readOnly
      className="ray-input"
      style={{
        width: 132,
        height: 30,
        padding: '0 8px',
        textAlign: 'center',
        cursor: 'pointer',
        borderColor: recording ? 'var(--accent)' : 'transparent',
        background: recording ? 'var(--color-surface-input)' : 'rgba(255,255,255,0.04)',
        color: value ? 'var(--color-text-primary)' : 'var(--color-text-tertiary)',
        fontFamily: 'var(--font-mono)',
        fontSize: 11.5,
      }}
      value={recording ? 'Press key/combo...' : value || placeholder}
      onFocus={() => {
        setRecording(true);
        if (pauseHook && !isWebViewHost) callBridge('keyboard.setRemapPaused', { paused: true });
      }}
      onBlur={() => {
        setRecording(false);
        if (pauseHook && !isWebViewHost) callBridge('keyboard.setRemapPaused', { paused: false });
      }}
      onKeyDown={(e) => {
        e.preventDefault();
        e.stopPropagation();

        if (isWebViewHost) return;

        if (e.code === 'AltRight') {
          onChange('RightAlt');
          setRecording(false);
          inputRef.current?.blur();
          return;
        }
        if (e.code === 'ControlRight') {
          onChange('RightCtrl');
          setRecording(false);
          inputRef.current?.blur();
          return;
        }

        if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return;

        const keyName = resolveDomKeyName(e);
        if (!keyName) return;

        const mods: string[] = [];
        if (e.ctrlKey) mods.push('Ctrl');
        if (e.altKey) mods.push('Alt');
        if (e.shiftKey) mods.push('Shift');

        onChange(mods.length ? [...mods, keyName].join('+') : keyName);
        setRecording(false);
        inputRef.current?.blur();
      }}
    />
  );
}

const Toggle: React.FC<{ checked: boolean; onChange: (next: boolean) => void }> = ({ checked, onChange }) => (
  <button
    type="button"
    role="switch"
    aria-checked={checked}
    className={`ray-toggle ${checked ? 'is-on' : ''}`}
    onClick={() => onChange(!checked)}
  />
);

const Row: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
  </div>
);

function mapInitialNav(raw: string | null): NavId {
  if (!raw) return 'general';
  if (raw === 'appearance') return 'general';
  if (NAV_ITEMS.some((n) => n.id === raw)) return raw as NavId;
  return 'general';
}

export const SettingsApp: React.FC = () => {
  const initialParam = new URLSearchParams(window.location.hash.split('?')[1] || '').get('tab');
  const [nav, setNav] = useState<NavId>(() => mapInitialNav(initialParam));
  const [history, setHistory] = useState<NavId[]>(() => [mapInitialNav(initialParam)]);
  const [historyIdx, setHistoryIdx] = useState(0);
  const [sidebarSearch, setSidebarSearch] = useState('');
  const [showThemeStudio, setShowThemeStudio] = useState(initialParam === 'appearance');

  const [settings, setSettings] = useState<Record<string, string>>({});
  const [bootstrapLoaded, setBootstrapLoaded] = useState(false);
  const [bootstrapError, setBootstrapError] = useState('');
  const confirmedSettings = useRef<Record<string, string>>({});
  const pendingSettings = useRef(new Map<string, { value: string; revision: number }>());
  const saveErrors = useRef(new Map<string, string>());
  const saveQueue = useRef(Promise.resolve());
  const saveRevision = useRef(0);
  const [saveFeedback, setSaveFeedback] = useState({ state: 'idle', message: '' });
  const loadedSections = useRef(new Set<NavId>());
  const activeSection = useRef(nav);
  activeSection.current = nav;
  const [systemAppearance, setSystemAppearance] = useState<'dark' | 'light'>('dark');
  const [hotkeyStatus, setHotkeyStatus] = useState<HotkeyStatus | null>(null);
  const [overrides, setOverrides] = useState<CommandOverride[]>([]);
  const [customThemes, setCustomThemes] = useState<CustomTheme[]>([]);
  const [extensionStates, setExtensionStates] = useState<Record<string, boolean>>({});
  const [apps, setApps] = useState<AppInfo[]>([]);
  const [games, setGames] = useState<AppInfo[]>([]);
  const [dataDir, setDataDir] = useState('');
  const [toast, setToast] = useState<string | null>(null);
  const [cmdFilter, setCmdFilter] = useState('');
  const [newScopePath, setNewScopePath] = useState('');
  const [newFileScopePath, setNewFileScopePath] = useState('');
  const [newFileExcludePath, setNewFileExcludePath] = useState('');
  const [newGdrivePath, setNewGdrivePath] = useState('');
  const [newGdriveExcludePath, setNewGdriveExcludePath] = useState('');
  const [gdriveIndex, setGdriveIndex] = useState<GoogleDriveIndexStatus | null>(null);
  const [updateInfo, setUpdateInfo] = useState<UpdateCheckInfo | null>(null);
  const [checkingUpdate, setCheckingUpdate] = useState(false);
  const [installingUpdate, setInstallingUpdate] = useState(false);
  const [updateProgress, setUpdateProgress] = useState<UpdateProgressEvent | null>(null);
  const [fileIndex, setFileIndex] = useState<FileIndexStatus | null>(null);
  const [currencyRates, setCurrencyRates] = useState<CurrencyRatesResponse | null>(null);
  const [refreshingRates, setRefreshingRates] = useState(false);
  const [addCurrencyCode, setAddCurrencyCode] = useState('');
  const [customCurCode, setCustomCurCode] = useState('');
  const [customCurSymbol, setCustomCurSymbol] = useState('');
  const [customCurName, setCustomCurName] = useState('');
  const [customCurRate, setCustomCurRate] = useState('');
  const [geminiStatus, setGeminiStatus] = useState<GeminiDesktopStatus | null>(null);

  const [studio, setStudio] = useState<CustomTheme>({
    id: 'custom-personal',
    name: 'Personal Studio',
    appearance: 'dark',
    accent: '#FF6363',
    background: '#16161B',
    backgroundSecondary: '#202028',
    foreground: '#FFFFFF',
    opacity: 0.94,
    radius: 12,
    fontScale: 1,
  });

  const flash = (msg: string) => {
    setToast(msg);
    setTimeout(() => setToast(null), 2200);
  };

  const navigate = (next: NavId) => {
    setNav(next);
    const sliced = history.slice(0, historyIdx + 1);
    if (sliced[sliced.length - 1] !== next) {
      const updated = [...sliced, next];
      setHistory(updated);
      setHistoryIdx(updated.length - 1);
    }
  };

  useEffect(() => {
    callBridge('settings.loading', { percent: 70, stage: 'Reading saved preferences…' }).catch(() => {});
    callBridge<BootstrapData>('settings.bootstrap', {}, 8000).then((b) => {
      confirmedSettings.current = b.settings;
      setSettings({ ...b.settings, ...Object.fromEntries(Array.from(pendingSettings.current, ([k, v]) => [k, v.value])) });
      const sysApp = b.systemAppearance ?? 'dark';
      setSystemAppearance(sysApp);
      setHotkeyStatus(b.hotkeyStatus);
      setOverrides(b.overrides);
      setCustomThemes(b.customThemes);
      setExtensionStates(b.extensionStates ?? {});
      setDataDir(b.dataDir);
      callBridge('settings.loading', { percent: 90, stage: 'Rendering saved preferences…' }).catch(() => {});
      applyThemeToDocument(
        resolveEffectiveThemeId(b.settings, sysApp),
        b.customThemes,
        b.settings.interfaceSize ?? 'medium'
      );
    }).catch(e => setBootstrapError(e instanceof Error ? e.message : 'Could not load settings.'))
      .finally(() => setBootstrapLoaded(true));

    const u1 = onBridgeEvent<{ tab: string }>('settings:tab', (p) => {
      if (p?.tab) {
        if (p.tab === 'appearance') setShowThemeStudio(true);
        navigate(mapInitialNav(p.tab));
      }
    });
    const u2 = onBridgeEvent<{ all: Record<string, string>; systemAppearance?: 'dark' | 'light' }>('settings:changed', (p) => {
      if (p?.all) {
        confirmedSettings.current = p.all;
        setSettings({ ...p.all, ...Object.fromEntries(Array.from(pendingSettings.current, ([k, v]) => [k, v.value])) });
        if (p.systemAppearance) setSystemAppearance(p.systemAppearance);
      }
    });
    const u3 = onBridgeEvent<CommandOverride[]>('overrides:changed', setOverrides);
    const u4 = onBridgeEvent<{ states?: Record<string, boolean> }>('extensions:changed', (p) => {
      if (p?.states) setExtensionStates(p.states);
    });
    const u5 = onBridgeEvent<AppInfo[]>('apps:changed', (list) => {
      if (Array.isArray(list)) setApps(list);
    });
    const u6 = onBridgeEvent<UpdateCheckInfo>('update:available', (info) => {
      if (info) setUpdateInfo(info);
    });
    const u7 = onBridgeEvent<UpdateProgressEvent>('update:progress', (prog) => {
      if (prog) setUpdateProgress(prog);
    });
    const u8 = onBridgeEvent<FileIndexStatus>('files:indexProgress', (st) => {
      if (st && activeSection.current === 'file-search') setFileIndex(st);
    });
    const u9 = onBridgeEvent<GoogleDriveIndexStatus>('gdrive:indexProgress', (st) => {
      if (st && activeSection.current === 'google-drive') setGdriveIndex(st);
    });
    const u10 = onBridgeEvent<CurrencyRatesResponse>('currency:ratesUpdated', (res) => {
      if (res) setCurrencyRates(res);
    });
    const u11 = onBridgeEvent<HotkeyStatus>('hotkey:status', (st) => {
      if (st) setHotkeyStatus(st);
    });
    return () => {
      u1();
      u2();
      u3();
      u4();
      u5();
      u6();
      u7();
      u8();
      u9();
      u10();
      u11();
    };
  }, []);

  useEffect(() => {
    if (!bootstrapLoaded) return;
    let first = 0;
    let second = 0;
    const ready = () => {
      cancelAnimationFrame(first);
      cancelAnimationFrame(second);
      first = requestAnimationFrame(() => {
        second = requestAnimationFrame(() => { callBridge('settings.ready').catch(() => {}); });
      });
    };
    ready();
    const unsubscribe = onBridgeEvent('settings:resume', ready);
    return () => { cancelAnimationFrame(first); cancelAnimationFrame(second); unsubscribe(); };
  }, [bootstrapLoaded]);

  useEffect(() => {
    if (loadedSections.current.has(nav)) return;
    loadedSections.current.add(nav);
    let request: Promise<unknown> | undefined;
    switch (nav) {
      case 'applications': request = callBridge<AppInfo[]>('apps.list').then(setApps); break;
      case 'games': request = callBridge<AppInfo[]>('games.list').then(setGames); break;
      case 'about': request = callBridge<UpdateCheckInfo>('update.status').then(setUpdateInfo); break;
      case 'file-search': request = callBridge<FileIndexStatus>('files.indexStatus').then(setFileIndex); break;
      case 'google-drive': request = callBridge<GoogleDriveIndexStatus>('gdrive.status').then(setGdriveIndex); break;
      case 'calculator': request = callBridge<CurrencyRatesResponse>('calc.currencyRates').then(setCurrencyRates); break;
      case 'gemini': request = callBridge<GeminiDesktopStatus>('gemini.status').then(setGeminiStatus); break;
    }
    request?.catch(() => loadedSections.current.delete(nav));
    // Indexing changes while another page is open; refresh its status on return.
    return () => {
      if (nav === 'file-search' || nav === 'google-drive') loadedSections.current.delete(nav);
    };
  }, [nav]);

  useEffect(() => {
    applyThemeToDocument(
      resolveEffectiveThemeId(settings, systemAppearance),
      customThemes,
      settings.interfaceSize ?? 'medium'
    );
  }, [settings, systemAppearance, customThemes]);

  const updateSetting = (key: string, value: string): Promise<void> => {
    const revision = ++saveRevision.current;
    pendingSettings.current.set(key, { value, revision });
    saveErrors.current.delete(key);
    setSettings((prev) => ({ ...prev, [key]: value }));
    setSaveFeedback({ state: 'saving', message: 'Saving…' });
    const job = saveQueue.current.then(async () => {
      try {
        const res = await callBridge<HotkeyStatus>('settings.set', { key, value }, 8000);
        confirmedSettings.current = { ...confirmedSettings.current, [key]: value };
        saveErrors.current.delete(key);
        if (res && typeof res.activeLauncherHotkey === 'string') setHotkeyStatus(res);
        if (key === 'keyRemaps') {
          flash('Keyboard mapping saved and applied');
        }
      } catch (e) {
        const message = e instanceof Error ? e.message : 'The app could not save this change.';
        saveErrors.current.set(key, message);
        if (pendingSettings.current.get(key)?.revision === revision) {
          setSettings(prev => ({ ...prev, [key]: confirmedSettings.current[key] ?? '' }));
        }
      } finally {
        if (pendingSettings.current.get(key)?.revision === revision) pendingSettings.current.delete(key);
        if (saveErrors.current.size) {
          setSaveFeedback({ state: 'error', message: `Couldn’t save: ${saveErrors.current.values().next().value}` });
        } else {
          setSaveFeedback(pendingSettings.current.size
            ? { state: 'saving', message: 'Saving…' }
            : { state: 'saved', message: 'Saved · Changes applied' });
        }
      }
    });
    saveQueue.current = job;
    return job;
  };

  const upsertOverride = async (id: string, patch: Partial<CommandOverride>) => {
    const existing = overrides.find((o) => o.commandId === id) ?? {
      commandId: id,
      alias: '',
      hotkey: '',
      enabled: true,
      pinned: false,
    };
    const next = { ...existing, ...patch };
    const updated = await callBridge<CommandOverride[]>('overrides.upsert', next);
    setOverrides(updated);
    flash('Saved');
  };

  const toggleExtension = async (extensionId: string, enabled: boolean) => {
    setExtensionStates((prev) => ({ ...prev, [extensionId]: enabled }));
    await callBridge('extensions.setInstalled', { id: extensionId, installed: enabled });
    flash(enabled ? 'Extension enabled' : 'Extension disabled');
  };

  const allThemes = useMemo(() => [...BUNDLED_THEMES, ...customThemes], [customThemes]);
  const darkThemes = useMemo(() => allThemes.filter((t) => t.appearance === 'dark'), [allThemes]);
  const lightThemes = useMemo(() => allThemes.filter((t) => t.appearance === 'light'), [allThemes]);

  const parseJsonList = (raw: string | undefined, fallback: string[]): string[] => {
    if (!raw) return fallback;
    try {
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) && parsed.length > 0 ? parsed : fallback;
    } catch {
      return fallback;
    }
  };

  const appScopes = useMemo(() => parseJsonList(settings.appSearchScopes, DEFAULT_APP_SCOPES), [settings.appSearchScopes]);
  const fileScopes = useMemo(() => parseJsonList(settings.fileSearchScopes, []), [settings.fileSearchScopes]);
  const fileExcludedFolders = useMemo(() => parseJsonList(settings.fileSearchExcludedFolders, []), [settings.fileSearchExcludedFolders]);

  const simple = isSimpleMode(settings);
  const filteredNav = useMemo(() => {
    const q = sidebarSearch.trim().toLowerCase();
    // Simple mode: only the pages for what the launcher still does.
    const items = simple ? NAV_ITEMS.filter((n) => SIMPLE_NAV.has(n.id)) : NAV_ITEMS;
    if (!q) return items;
    return items.filter(
      (item) => item.label.toLowerCase().includes(q) || item.keywords?.some((k) => k.toLowerCase().includes(q))
    );
  }, [sidebarSearch, simple]);

  const activeNavDef = NAV_ITEMS.find((n) => n.id === nav) ?? NAV_ITEMS[0];

  const commandsForPage = (predicate: (c: PersonalCommandDef) => boolean) => {
    const list = PERSONAL_COMMANDS.filter(predicate);
    if (list.length === 0) return null;
    return (
      <>
        <div className="ray-settings-section-title">Commands</div>
        <div className="ray-settings-group">
          {list.map((c) => {
            const ov = overrides.find((o) => o.commandId === c.id) ?? {
              commandId: c.id,
              alias: '',
              hotkey: '',
              enabled: true,
              pinned: false,
            };
            return (
              <div key={c.id} className="ray-settings-row" style={{ padding: '9px 14px', opacity: ov.enabled ? 1 : 0.45 }}>
                <div className="ray-settings-row-info">
                  <div className="ray-settings-row-title">{c.title}</div>
                  <div className="ray-settings-row-desc">{c.subtitle}</div>
                </div>
                <input
                  className="ray-input"
                  style={{ width: 96, height: 28, padding: '0 8px', fontSize: 11.5, background: 'rgba(255,255,255,0.04)', borderColor: 'transparent' }}
                  placeholder="Alias"
                  defaultValue={ov.alias ?? ''}
                  onBlur={(e) => {
                    if ((ov.alias ?? '') !== e.target.value) upsertOverride(c.id, { alias: e.target.value });
                  }}
                />
                <HotkeyInput value={ov.hotkey ?? ''} onChange={(val) => upsertOverride(c.id, { hotkey: val })} />
                <input
                  type="checkbox"
                  checked={ov.enabled}
                  onChange={(e) => upsertOverride(c.id, { enabled: e.target.checked })}
                  style={{ width: 15, height: 15, accentColor: 'var(--accent)', cursor: 'pointer' }}
                />
              </div>
            );
          })}
        </div>
      </>
    );
  };

  if (!bootstrapLoaded) return <div className="nsplash"><div className="nsplash-status">Loading saved settings…</div></div>;
  if (bootstrapError) return <div style={{ padding: 24 }} role="alert">
    <p>Could not load saved settings: {bootstrapError}</p>
    <button className="ray-btn" onClick={() => window.location.reload()}>Retry loading settings</button>
  </div>;

  return (
    <div className="ray-settings-layout">
      {/* Left Navigation Sidebar */}
      <aside className="ray-settings-sidebar">
        <div className="ray-settings-search-wrap">
          <Search size={13} className="ray-settings-search-icon" />
          <input
            className="ray-settings-search"
            placeholder="Search settings..."
            value={sidebarSearch}
            onChange={(e) => setSidebarSearch(e.target.value)}
          />
        </div>

        <div className="ray-settings-nav-scroll">
          {filteredNav
            .filter((n) => n.section === 'core')
            .map((item) => (
              <button
                key={item.id}
                className={`ray-settings-nav-item ${nav === item.id ? 'is-active' : ''}`}
                onClick={() => navigate(item.id)}
              >
                <span style={{ width: 20, height: 20, display: 'inline-flex', alignItems: 'center', justifyContent: 'center', opacity: 0.85 }}>
                  {item.renderIcon()}
                </span>
                <span style={{ flex: 1 }}>{item.label}</span>
              </button>
            ))}

          {filteredNav.some((n) => n.section === 'core') && filteredNav.some((n) => n.section === 'ext') && (
            <div className="ray-settings-nav-sep" />
          )}

          {filteredNav
            .filter((n) => n.section === 'ext')
            .map((item) => {
              const disabled = item.extensionId ? extensionStates[item.extensionId] === false : false;
              return (
                <button
                  key={item.id}
                  className={`ray-settings-nav-item ${nav === item.id ? 'is-active' : ''}`}
                  style={{ opacity: disabled ? 0.5 : 1 }}
                  onClick={() => navigate(item.id)}
                >
                  <span className="ray-settings-nav-badge" style={{ background: item.iconBg }}>
                    {item.renderIcon()}
                  </span>
                  <span style={{ flex: 1 }}>{item.label}</span>
                </button>
              );
            })}
        </div>
      </aside>

      {/* Main Content */}
      <main className="ray-settings-main">
        {/* Top Bar with Back/Forward + Title + Extension Toggle */}
        <div className="ray-settings-topbar">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 2 }}>
              <button
                className="ray-btn"
                style={{ width: 26, height: 26, padding: 0, opacity: historyIdx > 0 ? 1 : 0.35 }}
                disabled={historyIdx <= 0}
                onClick={() => {
                  const idx = historyIdx - 1;
                  setHistoryIdx(idx);
                  setNav(history[idx]);
                }}
              >
                <ChevronLeft size={14} />
              </button>
              <button
                className="ray-btn"
                style={{ width: 26, height: 26, padding: 0, opacity: historyIdx < history.length - 1 ? 1 : 0.35 }}
                disabled={historyIdx >= history.length - 1}
                onClick={() => {
                  const idx = historyIdx + 1;
                  setHistoryIdx(idx);
                  setNav(history[idx]);
                }}
              >
                <ChevronRight size={14} />
              </button>
            </div>
            <span style={{ fontSize: 13.5, fontWeight: 600 }}>{activeNavDef.label}</span>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            {saveFeedback.message && <span role="status" aria-live="polite" style={{
              fontSize: 12, maxWidth: 360, color: saveFeedback.state === 'error' ? 'var(--accent)' : 'var(--color-text-secondary)',
            }}>{saveFeedback.message}</span>}
            {activeNavDef.extensionId && (
              <Toggle
                checked={extensionStates[activeNavDef.extensionId] !== false}
                onChange={(v) => toggleExtension(activeNavDef.extensionId!, v)}
              />
            )}
          </div>
        </div>

        <div className="ray-settings-content">
          <div className="ray-settings-container">
            {nav === 'general' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Open at Login" desc="Automatically start nstart77 minimized in the tray on Windows boot">
                    <Toggle checked={settings.launchAtStartup !== 'false'} onChange={(v) => updateSetting('launchAtStartup', String(v))} />
                  </Row>
                  <Row title="Start Menu &amp; Desktop Shortcuts" desc="Create shortcuts for nstart77 in Windows Start Menu and on your Desktop">
                    <button
                      className="ray-btn"
                      onClick={async () => {
                        const res = await callBridge<{ ok: boolean; message: string }>('app.createShortcuts', { startMenu: true, desktop: true });
                        flash(res?.message || 'Shortcuts created');
                      }}
                    >
                      <Plus size={13} /> Create Shortcuts
                    </button>
                  </Row>
                  <Row title="Simple Mode" desc="Search only programs, files, clipboard, calculator, Alt+Tab and Kill Process. Turn off to bring back every other feature (Nova, notes, AI, extensions...). Background features follow after a restart.">
                    <Toggle checked={settings.simpleMode !== 'false'} onChange={(v) => updateSetting('simpleMode', String(v))} />
                  </Row>
                  <Row title="Show in System Tray" desc="Show quick-access icon in the Windows notification area">
                    <Toggle checked={settings.showInTray !== 'false'} onChange={(v) => updateSetting('showInTray', String(v))} />
                  </Row>
                  <Row title="Automatically Check for Updates" desc="Check GitHub Releases (nirli-439/nstart77) on startup and every 4 hours">
                    <Toggle checked={settings.autoCheckUpdates !== 'false'} onChange={(v) => updateSetting('autoCheckUpdates', String(v))} />
                  </Row>
                  <Row title="Update Notifications" desc="Show a Windows notification when a new nstart77 version arrives">
                    <Toggle checked={settings.notifyUpdates !== 'false'} onChange={(v) => updateSetting('notifyUpdates', String(v))} />
                  </Row>
                  <Row title="New Software Notifications" desc="Notify when new apps or runnable shortcuts are installed on your device">
                    <Toggle checked={settings.notifyNewApps !== 'false'} onChange={(v) => updateSetting('notifyNewApps', String(v))} />
                  </Row>
                  <Row title="Nova Assistant" desc="Nova stays above the taskbar: click to open nstart77, right-click for options. Shares tips now and then and shows notifications (steps aside for fullscreen apps)">
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <button
                        className="ray-btn"
                        disabled={settings.tipsAssistant === 'false'}
                        onClick={() => { callBridge('tips.showNow').catch(() => {}); }}
                      >
                        Show a Tip
                      </button>
                      <Toggle checked={settings.tipsAssistant !== 'false'} onChange={(v) => updateSetting('tipsAssistant', String(v))} />
                    </div>
                  </Row>
                  <Row title="Nova Size" desc="Drag Nova anywhere to move it; double-click (or right-click > Reset position) puts it back in the corner">
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <button
                        className="ray-btn"
                        disabled={settings.tipsAssistant === 'false' || !settings.novaPosition}
                        onClick={() => updateSetting('novaPosition', '')}
                      >
                        Reset Position
                      </button>
                      <select
                        className="ray-input"
                        style={{ width: 120 }}
                        disabled={settings.tipsAssistant === 'false'}
                        value={settings.novaSize === 'small' ? 'small' : 'normal'}
                        onChange={(e) => updateSetting('novaSize', e.target.value)}
                      >
                        <option value="normal">Normal</option>
                        <option value="small">Small</option>
                      </select>
                    </div>
                  </Row>
                  <Row title="Nova Reads Notifications Aloud" desc="Off by default. When on, Nova also speaks notifications using the Windows voice">
                    <Toggle checked={settings.tipsVoice === 'true'} onChange={(v) => updateSetting('tipsVoice', String(v))} />
                  </Row>
                  <Row title="Your Name" desc="Nova greets you by name now and then. Leave empty to stay anonymous">
                    <input
                      key={settings.userName ?? ''}
                      className="ray-input"
                      style={{ width: 180 }}
                      dir="auto"
                      maxLength={USER_NAME_MAX}
                      placeholder="Your name"
                      defaultValue={sanitizeName(settings.userName)}
                      onKeyDown={(e) => { if (e.key === 'Enter') e.currentTarget.blur(); }}
                      onBlur={(e) => {
                        const name = sanitizeName(e.target.value);
                        if (name !== sanitizeName(settings.userName)) {
                          updateSetting('userName', name);
                          updateSetting('userNameAsked', 'true');
                        } else e.target.value = name;
                      }}
                    />
                  </Row>
                  <Row title="Nova Personality" desc="Small talk, day-aware remarks and little celebrations (first uses, streaks, launch milestones). Respects tip snooze">
                    <Toggle checked={settings.novaPersonality !== 'false'} onChange={(v) => updateSetting('novaPersonality', String(v))} />
                  </Row>
                  <NovaActivitySettings settings={settings} updateSetting={updateSetting} />
                  <NotificationChatSettings settings={settings} updateSetting={updateSetting} />
                  <Row title="Replace Start Menu (Win Key)" desc="Press Win key alone to open nstart77; Win + key combos still work">
                    <Toggle checked={settings.replaceStartMenu !== 'false'} onChange={(v) => updateSetting('replaceStartMenu', String(v))} />
                  </Row>
                  <Row title="Replace Snipping Tool (Win+Shift+S & PrtSc)" desc="Use nstart77 Capture HUD with live dimensions, auto-copy, Pin & OCR text extraction">
                    <Toggle checked={settings.replaceSnippingTool !== 'false'} onChange={(v) => updateSetting('replaceSnippingTool', String(v))} />
                  </Row>
                  <Row
                    title="Secondary Launcher Hotkey (Optional)"
                    desc={
                      !(settings.launcherHotkey ?? 'Alt+Space')
                        ? 'Disabled — using Win (Start) key only'
                        : hotkeyStatus?.fallbackUsed
                          ? `Fallback active: ${hotkeyStatus.activeLauncherHotkey} (clear to use Win key only)`
                          : 'Optional extra shortcut alongside the Win (Start) key'
                    }
                  >
                    <HotkeyInput value={settings.launcherHotkey ?? 'Alt+Space'} onChange={(v) => updateSetting('launcherHotkey', v)} />
                    {(settings.launcherHotkey ?? 'Alt+Space') ? (
                      <button
                        className="ray-btn"
                        title="Disable secondary hotkey (use Win key only)"
                        style={{ height: 28, padding: '0 9px', fontSize: 11.5 }}
                        onClick={() => updateSetting('launcherHotkey', '')}
                      >
                        Disable
                      </button>
                    ) : (
                      <button
                        className="ray-btn"
                        title="Restore Alt+Space"
                        style={{ width: 28, height: 28, padding: 0 }}
                        onClick={() => updateSetting('launcherHotkey', 'Alt+Space')}
                      >
                        <RotateCcw size={13} />
                      </button>
                    )}
                  </Row>
                </div>

                <div className="ray-settings-section-title">Appearance</div>
                <div className="ray-settings-group">
                  <Row title="Follow System Appearance" desc={`Switch theme automatically when Windows changes (${systemAppearance})`}>
                    <Toggle
                      checked={settings.followSystemAppearance === 'true'}
                      onChange={(v) => updateSetting('followSystemAppearance', String(v))}
                    />
                  </Row>

                  {settings.followSystemAppearance === 'true' ? (
                    <>
                      <Row title="Dark Theme">
                        <select
                          className="ray-input"
                          style={{ width: 170 }}
                          value={settings.darkThemeId ?? 'raycast-dark'}
                          onChange={(e) => updateSetting('darkThemeId', e.target.value)}
                        >
                          {(darkThemes.length ? darkThemes : BUNDLED_THEMES).map((t) => (
                            <option key={t.id} value={t.id}>{t.name}</option>
                          ))}
                        </select>
                      </Row>
                      <Row title="Light Theme">
                        <select
                          className="ray-input"
                          style={{ width: 170 }}
                          value={settings.lightThemeId ?? 'raycast-light'}
                          onChange={(e) => updateSetting('lightThemeId', e.target.value)}
                        >
                          {(lightThemes.length ? lightThemes : BUNDLED_THEMES).map((t) => (
                            <option key={t.id} value={t.id}>{t.name}</option>
                          ))}
                        </select>
                      </Row>
                    </>
                  ) : (
                    <Row title="Theme" desc="Select a bundled or custom theme">
                      <select
                        className="ray-input"
                        style={{ width: 185 }}
                        value={settings.themeId ?? 'raycast-dark'}
                        onChange={(e) => updateSetting('themeId', e.target.value)}
                      >
                        {allThemes.map((t) => (
                          <option key={t.id} value={t.id}>{t.name}</option>
                        ))}
                      </select>
                    </Row>
                  )}

                  <Row title="Theme Studio" desc="Edit or create themes for nstart77">
                    <button className="ray-btn" onClick={() => setShowThemeStudio((s) => !s)}>
                      <Paintbrush size={13} /> {showThemeStudio ? 'Hide Studio' : 'Customize Theme'}
                    </button>
                  </Row>

                  <Row title="Interface Size" desc="Adjust the size of the launcher interface">
                    <div className="ray-size-group">
                      {([
                        { id: 'small', size: 11 },
                        { id: 'medium', size: 13 },
                        { id: 'large', size: 15.5 },
                      ] as const).map((opt) => (
                        <button
                          key={opt.id}
                          className={`ray-size-btn ${(settings.interfaceSize ?? 'medium') === opt.id ? 'is-active' : ''}`}
                          style={{ fontSize: opt.size }}
                          title={opt.id}
                          onClick={() => updateSetting('interfaceSize', opt.id)}
                        >
                          Aa
                        </button>
                      ))}
                    </div>
                  </Row>

                  <div className="ray-settings-row" style={{ alignItems: 'flex-start' }}>
                    <div className="ray-settings-row-info">
                      <div className="ray-settings-row-title">Window Mode</div>
                      <div className="ray-settings-row-desc">Choose your preferred mode when opening nstart77</div>
                    </div>
                    <div className="ray-window-mode-grid">
                      <button
                        className={`ray-window-mode-card ${settings.compactMode === 'true' ? 'is-active' : ''}`}
                        onClick={() => updateSetting('compactMode', 'true')}
                      >
                        <div className="ray-window-mode-preview" style={{ background: 'linear-gradient(135deg, #27272A, #18181B)' }}>
                          <div style={{ width: '78%', height: 12, borderRadius: 4, background: 'rgba(255,255,255,0.16)', border: '1px solid rgba(255,255,255,0.2)' }} />
                        </div>
                        <span className="ray-window-mode-label">Compact</span>
                      </button>
                      <button
                        className={`ray-window-mode-card ${settings.compactMode !== 'true' ? 'is-active' : ''}`}
                        onClick={() => updateSetting('compactMode', 'false')}
                      >
                        <div className="ray-window-mode-preview" style={{ background: 'linear-gradient(135deg, #1E3A8A, #0F172A)' }}>
                          <div style={{ width: '74%', height: 42, borderRadius: 6, background: 'rgba(15,23,42,0.8)', border: '1px solid rgba(255,255,255,0.2)' }} />
                        </div>
                        <span className="ray-window-mode-label">Expanded</span>
                      </button>
                    </div>
                  </div>

                  <Row title="Show Favorites in Compact Mode" desc="Show your favorites as icons in the compact window">
                    <Toggle
                      checked={settings.showFavoritesInCompact !== 'false'}
                      onChange={(v) => updateSetting('showFavoritesInCompact', String(v))}
                    />
                  </Row>
                  <Row title="Show Suggestions in Compact Mode" desc="List your top suggested and recent actions under the search bar">
                    <Toggle
                      checked={settings.compactSuggestions !== 'false'}
                      onChange={(v) => updateSetting('compactSuggestions', String(v))}
                    />
                  </Row>
                </div>

                <SearchBarSettings settings={settings} updateSetting={updateSetting} flash={flash} />

                <LookAndFeelSettings
                  settings={settings}
                  systemAppearance={systemAppearance}
                  customThemes={customThemes}
                  updateSetting={updateSetting}
                  onThemesChanged={setCustomThemes}
                  flash={flash}
                />

                {showThemeStudio && (
                  <>
                    <div className="ray-settings-section-title">Personal Theme Studio</div>
                    <div className="ray-settings-group" style={{ padding: 16 }}>
                      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: 10, marginBottom: 14 }}>
                        {allThemes.map((t) => {
                          const active = resolveEffectiveThemeId(settings, systemAppearance) === t.id;
                          return (
                            <button
                              key={t.id}
                              onClick={() => updateSetting('themeId', t.id)}
                              style={{
                                textAlign: 'left',
                                padding: 10,
                                borderRadius: 8,
                                border: active ? `2px solid ${t.accent}` : '1px solid var(--fg-20)',
                                background: t.background,
                                color: t.foreground,
                                cursor: 'pointer',
                              }}
                            >
                              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                                <strong style={{ fontSize: 12 }}>{t.name}</strong>
                                <span style={{ width: 10, height: 10, borderRadius: 99, background: t.accent }} />
                              </div>
                            </button>
                          );
                        })}
                      </div>

                      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(2, 1fr)', gap: 10 }}>
                        <div className="ray-field">
                          <label>Custom Theme Name</label>
                          <input className="ray-input" value={studio.name} onChange={(e) => setStudio({ ...studio, name: e.target.value })} />
                        </div>
                        <div className="ray-field">
                          <label>Appearance</label>
                          <select className="ray-input" value={studio.appearance} onChange={(e) => setStudio({ ...studio, appearance: e.target.value as 'dark' | 'light' })}>
                            <option value="dark">Dark</option>
                            <option value="light">Light</option>
                          </select>
                        </div>
                        <div className="ray-field">
                          <label>Accent Color</label>
                          <input type="color" value={studio.accent} onChange={(e) => setStudio({ ...studio, accent: e.target.value })} style={{ width: '100%', height: 32, border: 'none', background: 'transparent' }} />
                        </div>
                        <div className="ray-field">
                          <label>Background Color</label>
                          <input type="color" value={studio.background} onChange={(e) => setStudio({ ...studio, background: e.target.value, backgroundSecondary: e.target.value })} style={{ width: '100%', height: 32, border: 'none', background: 'transparent' }} />
                        </div>
                        <div className="ray-field">
                          <label>Corner Radius ({studio.radius}px)</label>
                          <input type="range" min={0} max={20} value={studio.radius} onChange={(e) => setStudio({ ...studio, radius: Number(e.target.value) })} />
                        </div>
                        <div className="ray-field">
                          <label>Base Font Scale ({studio.fontScale.toFixed(2)}x)</label>
                          <input type="range" min={0.85} max={1.25} step={0.05} value={studio.fontScale} onChange={(e) => setStudio({ ...studio, fontScale: Number(e.target.value) })} />
                        </div>
                      </div>
                      <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 12 }}>
                        <button
                          className="ray-btn primary"
                          onClick={async () => {
                            const updated = await callBridge<CustomTheme[]>('themes.upsert', studio);
                            setCustomThemes(updated);
                            await updateSetting('followSystemAppearance', 'false');
                            await updateSetting('themeId', studio.id);
                            flash('Custom theme saved & applied');
                          }}
                        >
                          Save & Apply Custom Theme
                        </button>
                      </div>
                    </div>
                  </>
                )}

                <div className="ray-settings-section-title">Region</div>
                <div className="ray-settings-group">
                  <Row title="Time Format" desc="Used in Calculator timezone conversions and timestamps">
                    <select className="ray-input" value={settings.timeFormat ?? '24h'} onChange={(e) => updateSetting('timeFormat', e.target.value)}>
                      <option value="24h">24-hour</option>
                      <option value="12h">12-hour</option>
                    </select>
                  </Row>
                </div>
              </>
            )}

            {nav === 'launcher' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Show on Active Monitor" desc="Open launcher centered on the monitor containing your mouse cursor">
                    <Toggle checked={settings.showOnActiveMonitor !== 'false'} onChange={(v) => updateSetting('showOnActiveMonitor', String(v))} />
                  </Row>
                  <Row title="Default Window Mode" desc="Start launcher in Compact bar or Expanded command list">
                    <select
                      className="ray-input"
                      value={settings.compactMode === 'true' ? 'compact' : 'expanded'}
                      onChange={(e) => updateSetting('compactMode', String(e.target.value === 'compact'))}
                    >
                      <option value="expanded">Expanded</option>
                      <option value="compact">Compact</option>
                    </select>
                  </Row>
                  <Row title="Confirm Destructive Commands" desc="Show a status confirmation for system shutdown/restart actions">
                    <Toggle checked={settings.confirmDestructive !== 'false'} onChange={(v) => updateSetting('confirmDestructive', String(v))} />
                  </Row>
                </div>
              </>
            )}

            {nav === 'shortcuts' && (
              <>
                <input
                  className="ray-input"
                  value={cmdFilter}
                  onChange={(e) => setCmdFilter(e.target.value)}
                  placeholder="Filter commands to assign aliases or global hotkeys..."
                />
                <div className="ray-settings-group">
                  {PERSONAL_COMMANDS.filter(
                    (c) => !cmdFilter.trim() || c.title.toLowerCase().includes(cmdFilter.toLowerCase()) || c.category.toLowerCase().includes(cmdFilter.toLowerCase())
                  ).map((c) => {
                    const ov = overrides.find((o) => o.commandId === c.id) ?? {
                      commandId: c.id,
                      alias: '',
                      hotkey: '',
                      enabled: true,
                      pinned: false,
                    };
                    return (
                      <div key={c.id} className="ray-settings-row" style={{ padding: '9px 14px', opacity: ov.enabled ? 1 : 0.45 }}>
                        <div className="ray-settings-row-info">
                          <div className="ray-settings-row-title">{c.title}</div>
                          <div className="ray-settings-row-desc">{c.category}</div>
                        </div>
                        <input
                          className="ray-input"
                          style={{ width: 96, height: 28, padding: '0 8px', fontSize: 11.5, background: 'rgba(255,255,255,0.04)', borderColor: 'transparent' }}
                          placeholder="Alias"
                          defaultValue={ov.alias ?? ''}
                          onBlur={(e) => {
                            if ((ov.alias ?? '') !== e.target.value) upsertOverride(c.id, { alias: e.target.value });
                          }}
                        />
                        <HotkeyInput value={ov.hotkey ?? ''} onChange={(val) => upsertOverride(c.id, { hotkey: val })} />
                        <input
                          type="checkbox"
                          checked={ov.enabled}
                          onChange={(e) => upsertOverride(c.id, { enabled: e.target.checked })}
                          style={{ width: 15, height: 15, accentColor: 'var(--accent)', cursor: 'pointer' }}
                        />
                      </div>
                    );
                  })}
                </div>
              </>
            )}

            {nav === 'keyboard' && (() => {
              const remaps: KeyRemapRule[] = parseKeyRemaps(settings.keyRemaps) as KeyRemapRule[];

              const saveRemaps = (next: KeyRemapRule[]) => {
                updateSetting('keyRemaps', JSON.stringify(next));
              };

              return (
                <>
                  <div className="ray-settings-group">
                    <Row title="Replace Start Menu (Win Key)" desc="Intercept solo Windows Key press to toggle nstart77">
                      <Toggle checked={settings.replaceStartMenu !== 'false'} onChange={(v) => updateSetting('replaceStartMenu', String(v))} />
                    </Row>
                    <Row title="Replace Alt+Tab (Task Switcher)" desc="Hold Alt+Tab to cycle open windows visually with nstart77 Task Switcher">
                      <Toggle checked={settings.replaceAltTab !== 'false'} onChange={(v) => updateSetting('replaceAltTab', String(v))} />
                    </Row>
                    <Row title="Replace Snipping Tool (Win+Shift+S & PrtSc)" desc="Intercept Win+Shift+S and PrintScreen with nstart77 Capture HUD + OCR">
                      <Toggle checked={settings.replaceSnippingTool !== 'false'} onChange={(v) => updateSetting('replaceSnippingTool', String(v))} />
                    </Row>
                    <Row
                      title="Secondary Launcher Hotkey (Optional)"
                      desc={!(settings.launcherHotkey ?? 'Alt+Space') ? 'Disabled — using Win (Start) key only' : 'Optional extra shortcut alongside the Win (Start) key'}
                    >
                      <HotkeyInput value={settings.launcherHotkey ?? 'Alt+Space'} onChange={(v) => updateSetting('launcherHotkey', v)} />
                      {(settings.launcherHotkey ?? 'Alt+Space') && (
                        <button
                          className="ray-btn"
                          style={{ height: 28, padding: '0 9px', fontSize: 11.5 }}
                          onClick={() => updateSetting('launcherHotkey', '')}
                        >
                          Disable
                        </button>
                      )}
                    </Row>
                    <Row title="Floating Notes Hotkey" desc="Toggle Floating Notes anywhere">
                      <HotkeyInput value={settings.notesHotkey ?? 'Alt+Shift+N'} onChange={(v) => updateSetting('notesHotkey', v)} />
                    </Row>
                    <Row title="Clipboard History Hotkey" desc="Open Clipboard History directly">
                      <HotkeyInput value={settings.clipboardHotkey ?? 'Alt+Shift+V'} onChange={(v) => updateSetting('clipboardHotkey', v)} />
                    </Row>
                    <Row
                      title="Dictation Hotkey"
                      desc={hotkeyStatus?.dictationConflict
                        ? `⚠ ${hotkeyStatus.dictationConflict}`
                        : (settings.dictationHotkey ?? 'Alt+H')
                          ? 'Local speech-to-text into the focused text box (Settings → Dictation)'
                          : 'Disabled'}
                    >
                      <HotkeyInput value={settings.dictationHotkey ?? 'Alt+H'} onChange={(v) => updateSetting('dictationHotkey', v)} />
                      {(settings.dictationHotkey ?? 'Alt+H') && (
                        <button
                          className="ray-btn"
                          style={{ height: 28, padding: '0 9px', fontSize: 11.5 }}
                          onClick={() => updateSetting('dictationHotkey', '')}
                        >
                          Disable
                        </button>
                      )}
                    </Row>
                  </div>

                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap', marginTop: 16, marginBottom: 8 }}>
                    <div style={{ minWidth: 0, flex: '1 1 260px' }}>
                      <div className="ray-settings-section-title" style={{ margin: 0 }}>Custom Shortcuts &amp; Key Remaps</div>
                      <div className="ray-settings-row-desc" style={{ marginTop: 2 }}>
                        Remap keys or shortcuts globally. CapsLock is managed by Windows.
                      </div>
                    </div>
                    <div style={{ display: 'flex', gap: 8, flexShrink: 0 }}>
                      <button
                        className="ray-btn"
                        onClick={async () => {
                          await callBridge('keyboard.resetRemaps');
                          flash('Reset remaps to defaults');
                        }}
                      >
                        <RotateCcw size={13} /> Reset Defaults
                      </button>
                      <button
                        className="ray-btn primary"
                        onClick={() => {
                          saveRemaps([
                            ...remaps,
                            {
                              id: `remap-${Date.now()}`,
                              trigger: '',
                              action: 'send-shortcut',
                              target: '',
                              enabled: true,
                              description: '',
                            },
                          ]);
                        }}
                      >
                        <Plus size={13} /> Add Shortcut
                      </button>
                    </div>
                  </div>

                  <div className="ray-settings-group">
                    {remaps.length === 0 ? (
                      <div className="ray-settings-row">
                        <div className="ray-settings-row-desc">No custom key remaps configured. Click Add Shortcut or Reset Defaults.</div>
                      </div>
                    ) : (
                      remaps.map((rule) => (
                        <div key={rule.id} className="ray-settings-row" style={{ padding: '10px 14px', gap: 8, flexWrap: 'wrap', opacity: rule.enabled ? 1 : 0.5 }}>
                          <RemapKeyInput
                            value={rule.trigger}
                            pauseHook
                            placeholder="Trigger key..."
                            onChange={(trigger) => saveRemaps(remaps.map((r) => (r.id === rule.id ? { ...r, trigger } : r)))}
                          />
                          <span style={{ color: 'var(--color-text-tertiary)', fontSize: 12 }}>→</span>
                          <select
                            className="ray-input"
                            style={{ width: 196, height: 30, fontSize: 12, padding: '0 10px' }}
                            value={rule.action}
                            onChange={(e) => saveRemaps(remaps.map((r) => (r.id === rule.id ? { ...r, action: e.target.value } : r)))}
                          >
                            <option value="switch-language">Switch Input Language</option>
                            <option value="send-shortcut">Send Key / Shortcut</option>
                            <option value="toggle-launcher">Toggle nstart77</option>
                            <option value="task-switcher">Open Task Switcher</option>
                            <option value="open-notes">Toggle Floating Notes</option>
                            <option value="open-clipboard">Open Clipboard History</option>
                            <option value="media-play-pause">Play / Pause Media</option>
                            <option value="media-next">Next Track</option>
                            <option value="media-prev">Previous Track</option>
                            <option value="volume-mute">Mute Volume</option>
                            <option value="disable">Disable Key</option>
                          </select>
                          {rule.action === 'send-shortcut' && (
                            <RemapKeyInput
                              value={rule.target}
                              placeholder="Target key..."
                              onChange={(target) => saveRemaps(remaps.map((r) => (r.id === rule.id ? { ...r, target } : r)))}
                            />
                          )}
                          <div style={{ flex: 1 }} />
                          <Toggle
                            checked={rule.enabled}
                            onChange={(enabled) => saveRemaps(remaps.map((r) => (r.id === rule.id ? { ...r, enabled } : r)))}
                          />
                          <button
                            className="ray-btn"
                            style={{ height: 26, padding: '0 8px' }}
                            title="Delete shortcut"
                            onClick={() => saveRemaps(remaps.filter((r) => r.id !== rule.id))}
                          >
                            <Trash2 size={12} />
                          </button>
                        </div>
                      ))
                    )}
                  </div>
                </>
              );
            })()}

            {nav === 'advanced' && (
              <div className="ray-settings-group">
                <Row title="Local Data Directory" desc={dataDir || 'SQLite database, icons, clipboard images & scripts'}>
                  <button className="ray-btn" onClick={() => callBridge('data.openFolder')}>
                    <FolderOpen size={13} /> Open Folder
                  </button>
                </Row>
                <Row title="Export Personal Backup (JSON)" desc="Export Quicklinks, Snippets, Themes, Overrides & Settings">
                  <button
                    className="ray-btn"
                    onClick={async () => {
                      const json = await callBridge<string>('data.exportBackup');
                      const blob = new Blob([json], { type: 'application/json' });
                      const url = URL.createObjectURL(blob);
                      const a = document.createElement('a');
                      a.href = url;
                      a.download = `nstart77-backup-${new Date().toISOString().slice(0, 10)}.json`;
                      a.click();
                      URL.revokeObjectURL(url);
                      flash('Backup exported');
                    }}
                  >
                    <Download size={13} /> Export JSON
                  </button>
                </Row>
                <Row title="Import Personal Backup (JSON)" desc="Restore from a previously exported JSON backup file">
                  <label className="ray-btn" style={{ cursor: 'pointer' }}>
                    <Upload size={13} /> Import JSON
                    <input
                      type="file"
                      accept=".json"
                      style={{ display: 'none' }}
                      onChange={async (e) => {
                        const file = e.target.files?.[0];
                        if (!file) return;
                        const text = await file.text();
                        await callBridge('data.importBackup', { json: text });
                        flash('Backup restored');
                      }}
                    />
                  </label>
                </Row>
              </div>
            )}

            {nav === 'about' && (
              <>
                <div className="ray-settings-group" style={{ padding: 24 }}>
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 14, marginBottom: 16 }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
                      <span className="ray-brand-dot" style={{ width: 44, height: 44, borderRadius: 12 }}>
                        <Sparkles size={20} />
                      </span>
                      <div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                          <span style={{ fontSize: 17, fontWeight: 700 }}>nstart77 for Windows</span>
                          <span className="ray-tag accent">v{updateInfo?.currentVersion ?? '1.1.0'}</span>
                          {updateInfo && (
                            <span className="ray-tag">{updateInfo.isSelfContained ? 'Standalone' : '.NET 8'}</span>
                          )}
                        </div>
                        <div style={{ fontSize: 12.5, color: 'var(--color-text-secondary)' }}>
                          Clean-room personal build — 100% local SQLite, zero AI, zero Teams, zero Telemetry
                        </div>
                      </div>
                    </div>
                  </div>
                  <div style={{ fontSize: 12.5, color: 'var(--color-text-secondary)', lineHeight: 1.7 }}>
                    Includes Root Launcher, Calculator &amp; Natural Timezone Conversions, Clipboard History with WinRT OCR, Snippets, Quicklinks, Window Management (27 layouts), Alt+Tab Task Switcher, AppControl, Applications &amp; Steam/Epic Games, Chrome Browser &amp; In-Page Reader, Screenshots HUD, Color Picker, Kill Process, Script Commands, Pomodoro Focus, Typing Practice, Floating Notes, and Local Extensions.
                  </div>
                </div>

                <div className="ray-settings-section-title">Software Updates (GitHub Releases)</div>
                <div className="ray-settings-group">
                  <Row
                    title={
                      updateInfo?.updateAvailable
                        ? `Update Available: v${updateInfo.latestVersion}`
                        : updateInfo?.latestVersion
                          ? `Up to Date (v${updateInfo.currentVersion})`
                          : `Current Version: v${updateInfo?.currentVersion ?? '1.1.0'}`
                    }
                    desc={
                      updateInfo?.error
                        ? `Check failed: ${updateInfo.error}`
                        : updateInfo?.updateAvailable
                          ? `${updateInfo.assetName ?? 'Windows x64 package'}${updateInfo.assetSizeBytes ? ` · ${(updateInfo.assetSizeBytes / (1024 * 1024)).toFixed(1)} MB` : ''}`
                          : 'Updates are downloaded cleanly from github.com/nirli-439/nstart77'
                    }
                  >
                    <button
                      className="ray-btn"
                      disabled={checkingUpdate || installingUpdate}
                      onClick={async () => {
                        setCheckingUpdate(true);
                        try {
                          const res = await callBridge<UpdateCheckInfo>('update.check');
                          setUpdateInfo(res);
                          if (res.error) flash(res.error);
                          else if (res.updateAvailable) flash(`Update v${res.latestVersion} available`);
                          else flash(`Up to date (v${res.currentVersion})`);
                        } finally {
                          setCheckingUpdate(false);
                        }
                      }}
                    >
                      <RotateCcw size={13} /> {checkingUpdate ? 'Checking...' : 'Check for Updates'}
                    </button>
                    {updateInfo?.updateAvailable && updateInfo.downloadUrl && (
                      <button
                        className="ray-btn primary"
                        disabled={installingUpdate}
                        onClick={async () => {
                          setInstallingUpdate(true);
                          setUpdateProgress({ stage: 'downloading', percent: 0, message: 'Starting update...' });
                          try {
                            const res = await callBridge<{ ok: boolean; message: string }>('update.install');
                            if (!res?.ok) {
                              flash(res?.message || 'Update failed');
                              setInstallingUpdate(false);
                            } else {
                              flash(res.message);
                            }
                          } catch {
                            flash('Update failed');
                            setInstallingUpdate(false);
                          }
                        }}
                      >
                        <Download size={13} /> {installingUpdate ? 'Installing...' : `Download & Install v${updateInfo.latestVersion}`}
                      </button>
                    )}
                    <button className="ray-btn" onClick={() => callBridge('update.openReleases')}>
                      <Link2 size={13} /> GitHub Releases
                    </button>
                  </Row>

                  {updateProgress && installingUpdate && (
                    <div style={{ padding: '10px 16px 14px', borderTop: '1px solid var(--border-subtle)' }}>
                      <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12, marginBottom: 6 }}>
                        <span>{updateProgress.message}</span>
                        <span>{updateProgress.percent}%</span>
                      </div>
                      <div style={{ width: '100%', height: 6, borderRadius: 99, background: 'rgba(255,255,255,0.1)', overflow: 'hidden' }}>
                        <div
                          style={{
                            width: `${Math.max(4, updateProgress.percent)}%`,
                            height: '100%',
                            background: 'var(--accent)',
                            transition: 'width 150ms ease',
                          }}
                        />
                      </div>
                    </div>
                  )}

                  {updateInfo?.updateAvailable && updateInfo.releaseNotes && (
                    <div style={{ padding: '12px 16px', borderTop: '1px solid var(--border-subtle)', fontSize: 12, color: 'var(--color-text-secondary)', whiteSpace: 'pre-wrap', maxHeight: 160, overflowY: 'auto' }}>
                      {updateInfo.releaseNotes.slice(0, 1200)}
                    </div>
                  )}
                </div>
              </>
            )}

            {nav === 'applications' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Hotkey Action" desc="Behavior when triggering an application hotkey">
                    <select
                      className="ray-input"
                      value={settings.appHotkeyAction ?? 'launch'}
                      onChange={(e) => updateSetting('appHotkeyAction', e.target.value)}
                    >
                      <option value="launch">Launch Application</option>
                      <option value="toggle">Toggle Visibility</option>
                    </select>
                  </Row>
                </div>

                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: 4 }}>
                  <div>
                    <div className="ray-settings-row-title">Search Scopes</div>
                    <div className="ray-settings-row-desc">Directories included when scanning for Applications</div>
                  </div>
                  <button
                    className="ray-btn"
                    onClick={() => callBridge<AppInfo[]>('apps.list', { refresh: true }).then((list) => { setApps(list); flash('Applications rescanned'); })}
                  >
                    <RotateCcw size={13} /> Rescan
                  </button>
                </div>

                <div className="ray-settings-group">
                  {appScopes.map((scope, idx) => (
                    <div key={`${scope}-${idx}`} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                        <FolderOpen size={14} style={{ color: 'var(--color-text-secondary)', flexShrink: 0 }} />
                        <span style={{ fontSize: 12.5, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{scope}</span>
                      </div>
                      <button
                        className="ray-btn"
                        style={{ height: 24, padding: '0 8px' }}
                        title="Remove scope"
                        onClick={() => {
                          const next = appScopes.filter((_, i) => i !== idx);
                          updateSetting('appSearchScopes', JSON.stringify(next));
                        }}
                      >
                        <Trash2 size={12} />
                      </button>
                    </div>
                  ))}
                  <div className="ray-settings-row" style={{ padding: '8px 14px', gap: 8 }}>
                    <input
                      className="ray-input"
                      style={{ flex: 1, height: 28, fontSize: 12 }}
                      placeholder="Add directory path (e.g. C:\PortableApps)..."
                      value={newScopePath}
                      onChange={(e) => setNewScopePath(e.target.value)}
                    />
                    <button
                      className="ray-btn"
                      style={{ height: 28 }}
                      onClick={() => {
                        const val = newScopePath.trim();
                        if (!val) return;
                        const next = [...appScopes, val];
                        updateSetting('appSearchScopes', JSON.stringify(next));
                        setNewScopePath('');
                        flash('Search scope added');
                      }}
                    >
                      <Plus size={13} /> Add
                    </button>
                  </div>
                </div>

                <div className="ray-settings-group">
                  <Row title="Deep Search" desc="Search beyond 3 levels deep inside added directories">
                    <Toggle checked={settings.appDeepSearch === 'true'} onChange={(v) => updateSetting('appDeepSearch', String(v))} />
                  </Row>
                </div>

                <div className="ray-settings-section-title">Applications ({apps.length})</div>
                <div className="ray-settings-group">
                  {apps.map((app) => {
                    const ov = overrides.find((o) => o.commandId === app.id) ?? {
                      commandId: app.id,
                      alias: '',
                      hotkey: '',
                      enabled: true,
                      pinned: false,
                    };
                    return (
                      <div key={app.id} className="ray-settings-row" style={{ padding: '8px 14px', opacity: ov.enabled ? 1 : 0.45 }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                          {app.iconUrl ? (
                            <img src={app.iconUrl} alt="" style={{ width: 18, height: 18, borderRadius: 4, objectFit: 'contain', flexShrink: 0 }} />
                          ) : (
                            <AppWindow size={16} style={{ opacity: 0.7, flexShrink: 0 }} />
                          )}
                          <span style={{ fontSize: 13, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{app.name}</span>
                        </div>
                        <input
                          className="ray-input"
                          style={{ width: 90, height: 26, padding: '0 8px', fontSize: 11.5, background: 'rgba(255,255,255,0.04)', borderColor: 'transparent' }}
                          placeholder="Alias"
                          defaultValue={ov.alias ?? ''}
                          onBlur={(e) => {
                            if ((ov.alias ?? '') !== e.target.value) upsertOverride(app.id, { alias: e.target.value });
                          }}
                        />
                        <HotkeyInput value={ov.hotkey ?? ''} onChange={(val) => upsertOverride(app.id, { hotkey: val })} />
                        <input
                          type="checkbox"
                          checked={ov.enabled}
                          onChange={(e) => upsertOverride(app.id, { enabled: e.target.checked })}
                          style={{ width: 15, height: 15, accentColor: 'var(--accent)', cursor: 'pointer' }}
                        />
                      </div>
                    );
                  })}
                </div>
              </>
            )}

            {nav === 'clipboard' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Clipboard History Hotkey" desc="Open Clipboard History from anywhere">
                    <HotkeyInput value={settings.clipboardHotkey ?? 'Alt+Shift+V'} onChange={(v) => updateSetting('clipboardHotkey', v)} />
                  </Row>
                  <Row title="History Retention" desc="Keep clipboard entries for up to">
                    <select className="ray-input" value={settings.clipboardRetentionDays ?? '30'} onChange={(e) => updateSetting('clipboardRetentionDays', e.target.value)}>
                      <option value="7">7 Days</option>
                      <option value="30">1 Month</option>
                      <option value="90">3 Months</option>
                      <option value="3650">Forever</option>
                    </select>
                  </Row>
                  <Row title="Maximum Items" desc="Maximum saved history entries">
                    <select className="ray-input" value={settings.clipboardMaxItems ?? '500'} onChange={(e) => updateSetting('clipboardMaxItems', e.target.value)}>
                      <option value="200">200</option>
                      <option value="500">500</option>
                      <option value="1500">1,500</option>
                    </select>
                  </Row>
                  <Row title="Excluded Applications" desc="Comma-separated process names ignored by Clipboard History">
                    <input className="ray-input" style={{ width: 220 }} value={settings.clipboardExcludedApps ?? ''} onChange={(e) => updateSetting('clipboardExcludedApps', e.target.value)} />
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Clipboard History')}
              </>
            )}

            {nav === 'snippets' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Auto-Expand Snippet Keywords" desc="Expand snippet keywords globally while typing in any app">
                    <Toggle checked={settings.snippetAutoExpand !== 'false'} onChange={(v) => updateSetting('snippetAutoExpand', String(v))} />
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Snippets')}
              </>
            )}

            {nav === 'file-search' && (
              <>
                <div className="ray-settings-group">
                  <Row
                    title={
                      fileIndex?.isIndexing
                        ? `Indexing Home Folder… ${fileIndex.percent}%`
                        : `File Search Index (${(fileIndex?.indexedCount ?? 0).toLocaleString()} items)`
                    }
                    desc={
                      fileIndex?.isIndexing
                        ? `${fileIndex.indexedCount.toLocaleString()} files found across ${fileIndex.directoriesScanned.toLocaleString()} folders${fileIndex.currentFolder ? ` · ${fileIndex.currentFolder}` : ''}`
                        : fileIndex?.lastIndexedAt
                          ? `Last indexed: ${new Date(fileIndex.lastIndexedAt).toLocaleString()}`
                          : 'Indexes your Home folder and custom scopes in the background'
                    }
                  >
                    <button
                      className="ray-btn"
                      disabled={fileIndex?.isIndexing}
                      onClick={async () => {
                        const st = await callBridge<FileIndexStatus>('files.reindex');
                        if (st) setFileIndex(st);
                        flash('Indexing started');
                      }}
                    >
                      <RotateCcw size={13} /> {fileIndex?.isIndexing ? 'Indexing...' : 'Reindex Now'}
                    </button>
                    <button
                      className="ray-btn"
                      onClick={async () => {
                        await callBridge('files.resetScopes');
                        flash('Reset scopes to Home folder');
                      }}
                    >
                      Reset to Home
                    </button>
                  </Row>
                  <Row
                    title="Automatic Re-index"
                    desc="Re-scans in the background at low CPU and disk priority, only when the index is older than this"
                  >
                    <select
                      className="ray-input"
                      style={{ width: 170 }}
                      value={settings.fileIndexIntervalHours ?? '6'}
                      onChange={(e) => updateSetting('fileIndexIntervalHours', e.target.value)}
                    >
                      <option value="1">Every hour</option>
                      <option value="3">Every 3 hours</option>
                      <option value="6">Every 6 hours</option>
                      <option value="12">Every 12 hours</option>
                      <option value="24">Once a day</option>
                      <option value="0">Manual only</option>
                    </select>
                  </Row>
                  {fileIndex?.isIndexing && (
                    <div style={{ padding: '0 16px 12px' }}>
                      <div style={{ width: '100%', height: 5, borderRadius: 99, background: 'rgba(255,255,255,0.1)', overflow: 'hidden' }}>
                        <div
                          style={{
                            width: `${Math.max(4, fileIndex.percent)}%`,
                            height: '100%',
                            background: 'var(--accent)',
                            transition: 'width 160ms ease',
                          }}
                        />
                      </div>
                    </div>
                  )}
                </div>

                <div className="ray-settings-group">
                  <Row title="Show Files in Main Search" desc="List up to 5 matching files under the other results as you type">
                    <Toggle checked={settings.rootFileResults !== 'false'} onChange={(v) => updateSetting('rootFileResults', String(v))} />
                  </Row>
                </div>

                <div className="ray-settings-section-title">Indexed Folders</div>
                <div className="ray-settings-group">
                  {fileScopes.map((dir, i) => (
                    <div key={`${dir}-${i}`} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                        <FolderSearch size={14} style={{ color: 'var(--color-text-secondary)' }} />
                        <span style={{ fontSize: 12.5 }}>{dir}</span>
                      </div>
                      <button
                        className="ray-btn"
                        style={{ height: 24, padding: '0 8px' }}
                        onClick={() => updateSetting('fileSearchScopes', JSON.stringify(fileScopes.filter((_, idx) => idx !== i)))}
                      >
                        <Trash2 size={12} />
                      </button>
                    </div>
                  ))}
                  <div className="ray-settings-row" style={{ padding: '8px 14px', gap: 8 }}>
                    <input
                      className="ray-input"
                      style={{ flex: 1, height: 28, fontSize: 12 }}
                      placeholder="Add search folder (e.g. D:\Projects)..."
                      value={newFileScopePath}
                      onChange={(e) => setNewFileScopePath(e.target.value)}
                    />
                    <button
                      className="ray-btn"
                      style={{ height: 28 }}
                      onClick={() => {
                        const v = newFileScopePath.trim();
                        if (!v) return;
                        updateSetting('fileSearchScopes', JSON.stringify([...fileScopes, v]));
                        setNewFileScopePath('');
                        flash('File Search scope added');
                      }}
                    >
                      <Plus size={13} /> Add
                    </button>
                  </div>
                </div>

                <div className="ray-settings-section-title">Ignored Folders ({fileExcludedFolders.length})</div>
                <div className="ray-settings-group">
                  {fileExcludedFolders.length === 0 ? (
                    <div className="ray-settings-row" style={{ padding: '9px 14px' }}>
                      <div className="ray-settings-row-desc">
                        No ignored folders yet. Add a full path (e.g. C:\Users\user\Videos) or folder name (e.g. Backups) to skip during file indexing.
                      </div>
                    </div>
                  ) : (
                    fileExcludedFolders.map((dir, i) => (
                      <div key={`${dir}-${i}`} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                          <EyeOff size={14} style={{ color: 'var(--color-text-secondary)', flexShrink: 0 }} />
                          <span style={{ fontSize: 12.5, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{dir}</span>
                        </div>
                        <button
                          className="ray-btn"
                          style={{ height: 24, padding: '0 8px' }}
                          onClick={() => {
                            updateSetting('fileSearchExcludedFolders', JSON.stringify(fileExcludedFolders.filter((_, idx) => idx !== i)));
                            flash('Removed from ignored folders');
                          }}
                        >
                          <Trash2 size={12} />
                        </button>
                      </div>
                    ))
                  )}
                  <div className="ray-settings-row" style={{ padding: '8px 14px', gap: 8 }}>
                    <input
                      className="ray-input"
                      style={{ flex: 1, height: 28, fontSize: 12 }}
                      placeholder="Ignore folder path or name (e.g. C:\Users\...\Videos or Backups)..."
                      value={newFileExcludePath}
                      onChange={(e) => setNewFileExcludePath(e.target.value)}
                      onKeyDown={(e) => {
                        if (e.key === 'Enter') {
                          const v = newFileExcludePath.trim();
                          if (!v) return;
                          if (!fileExcludedFolders.some((x) => x.toLowerCase() === v.toLowerCase())) {
                            updateSetting('fileSearchExcludedFolders', JSON.stringify([...fileExcludedFolders, v]));
                          }
                          setNewFileExcludePath('');
                          flash('Folder ignored from indexing');
                        }
                      }}
                    />
                    <button
                      className="ray-btn"
                      style={{ height: 28 }}
                      onClick={async () => {
                        const picked = await callBridge<string | null>('files.pickFolder', { title: 'Select Folder to Ignore from Indexing' });
                        if (!picked) return;
                        if (!fileExcludedFolders.some((x) => x.toLowerCase() === picked.toLowerCase())) {
                          updateSetting('fileSearchExcludedFolders', JSON.stringify([...fileExcludedFolders, picked]));
                        }
                        flash('Folder ignored from indexing');
                      }}
                    >
                      <FolderOpen size={13} /> Browse...
                    </button>
                    <button
                      className="ray-btn"
                      style={{ height: 28 }}
                      onClick={() => {
                        const v = newFileExcludePath.trim();
                        if (!v) return;
                        if (!fileExcludedFolders.some((x) => x.toLowerCase() === v.toLowerCase())) {
                          updateSetting('fileSearchExcludedFolders', JSON.stringify([...fileExcludedFolders, v]));
                        }
                        setNewFileExcludePath('');
                        flash('Folder ignored from indexing');
                      }}
                    >
                      <Plus size={13} /> Ignore
                    </button>
                  </div>
                </div>
                {commandsForPage((c) => c.category === 'File Search')}
              </>
            )}

            {nav === 'games' && (
              <>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <div>
                    <div className="ray-settings-row-title">Discovered Steam & Epic Games ({games.length})</div>
                    <div className="ray-settings-row-desc">Automatically discovered from Steam library manifests and Epic Games Store</div>
                  </div>
                  <button className="ray-btn" onClick={() => callBridge<AppInfo[]>('games.list').then((g) => { setGames(g); flash('Games refreshed'); })}>
                    <RotateCcw size={13} /> Refresh
                  </button>
                </div>
                <div className="ray-settings-group">
                  {games.length === 0 ? (
                    <div className="ray-settings-row">
                      <div className="ray-settings-row-desc">No Steam or Epic Games manifests detected on this machine.</div>
                    </div>
                  ) : (
                    games.map((g) => {
                      const ov = overrides.find((o) => o.commandId === g.id) ?? { commandId: g.id, alias: '', hotkey: '', enabled: true, pinned: false };
                      return (
                        <div key={g.id} className="ray-settings-row" style={{ padding: '8px 14px' }}>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                            {g.iconUrl ? <img src={g.iconUrl} alt="" style={{ width: 18, height: 18, borderRadius: 4 }} /> : <Gamepad2 size={15} />}
                            <span style={{ fontSize: 13 }}>{g.name}</span>
                          </div>
                          <HotkeyInput value={ov.hotkey ?? ''} onChange={(val) => upsertOverride(g.id, { hotkey: val })} />
                          <input type="checkbox" checked={ov.enabled} onChange={(e) => upsertOverride(g.id, { enabled: e.target.checked })} style={{ width: 15, height: 15, accentColor: 'var(--accent)' }} />
                        </div>
                      );
                    })
                  )}
                </div>
              </>
            )}

            {nav === 'window-management' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Window Snap Gap (px)" desc="Padding space between snapped windows and screen edges">
                    <input
                      type="number"
                      className="ray-input"
                      style={{ width: 86 }}
                      value={settings.windowGap ?? '8'}
                      onChange={(e) => updateSetting('windowGap', e.target.value)}
                    />
                  </Row>
                  <Row title="Almost Maximize Ratio" desc="Fraction of screen used by Almost Maximize layout">
                    <select className="ray-input" value={settings.almostMaximizeRatio ?? '0.9'} onChange={(e) => updateSetting('almostMaximizeRatio', e.target.value)}>
                      <option value="0.85">85%</option>
                      <option value="0.9">90%</option>
                      <option value="0.95">95%</option>
                    </select>
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Window Management')}
              </>
            )}

            {nav === 'notes' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Floating Notes Hotkey">
                    <HotkeyInput value={settings.notesHotkey ?? 'Alt+Shift+N'} onChange={(v) => updateSetting('notesHotkey', v)} />
                  </Row>
                  <Row title="Always On Top" desc="Keep Floating Notes above other windows">
                    <Toggle checked={settings.notesAlwaysOnTop !== 'false'} onChange={(v) => updateSetting('notesAlwaysOnTop', String(v))} />
                  </Row>
                  <Row title="Restore Desktop Widgets on Startup" desc="Re-open pinned sticky-note and tasks widgets when nstart77 starts">
                    <Toggle checked={settings.desktopWidgetsRestore !== 'false'} onChange={(v) => updateSetting('desktopWidgetsRestore', String(v))} />
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Raycast Notes')}
              </>
            )}

            {nav === 'screenshots' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Show Floating Preview HUD" desc="Display CleanShot-style preview window after capturing">
                    <Toggle checked={settings.captureShowHud !== 'false'} onChange={(v) => updateSetting('captureShowHud', String(v))} />
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Screen Capture')}
              </>
            )}

            {nav === 'scripts' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Script Commands Folder" desc="Open your @raycast.* scripts directory">
                    <button className="ray-btn" onClick={() => callBridge('scripts.openFolder')}>
                      <FolderOpen size={13} /> Open Scripts Folder
                    </button>
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Script Commands')}
              </>
            )}

            {nav === 'translator' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Default Source Language">
                    <select className="ray-input" value={settings.defaultTranslateSource ?? 'auto'} onChange={(e) => updateSetting('defaultTranslateSource', e.target.value)}>
                      <option value="auto">Auto Detect</option>
                      <option value="en">English</option>
                      <option value="he">Hebrew</option>
                      <option value="es">Spanish</option>
                      <option value="fr">French</option>
                      <option value="de">German</option>
                    </select>
                  </Row>
                  <Row title="Default Target Language">
                    <select className="ray-input" value={settings.defaultTranslateTarget ?? 'he'} onChange={(e) => updateSetting('defaultTranslateTarget', e.target.value)}>
                      <option value="en">English</option>
                      <option value="he">Hebrew</option>
                      <option value="es">Spanish</option>
                      <option value="fr">French</option>
                      <option value="de">German</option>
                    </select>
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Google Translate')}
              </>
            )}

            {nav === 'emoji' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Default Skin Tone" desc="Default skin tone modifier for Emoji Picker">
                    <select className="ray-input" value={settings.defaultSkinTone ?? '0'} onChange={(e) => updateSetting('defaultSkinTone', e.target.value)}>
                      <option value="0">Default (Yellow)</option>
                      <option value="1">Light</option>
                      <option value="2">Medium-Light</option>
                      <option value="3">Medium</option>
                      <option value="4">Medium-Dark</option>
                      <option value="5">Dark</option>
                    </select>
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Emoji & Symbols')}
              </>
            )}

            {nav === 'appcontrol' && commandsForPage((c) => c.category === 'AppControl')}
            {nav === 'browser' && commandsForPage((c) => c.category === 'Google Chrome')}
            {nav === 'google-drive' && (() => {
              let customPaths: string[] = [];
              try {
                const parsed = settings.googleDrivePaths ? JSON.parse(settings.googleDrivePaths) : [];
                if (Array.isArray(parsed)) customPaths = parsed;
              } catch { customPaths = []; }
              const gdriveExcludedFolders = parseJsonList(settings.googleDriveExcludedFolders, []);
              const ignoredDrives = parseJsonList(settings.googleDriveIgnoredDrives, []);
              const normDrivePath = (p: string) => p.trim().replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
              const isDriveIgnored = (d: { rootPath: string; ignored?: boolean }) =>
                Boolean(d.ignored) || ignoredDrives.some((x) => normDrivePath(x) === normDrivePath(d.rootPath));
              const detected = gdriveIndex?.detectedDrives ?? [];
              const activeCount = detected.filter((d) => !isDriveIgnored(d)).length;
              return (
                <>
                  <div className="ray-settings-group">
                    <Row
                      title={
                        gdriveIndex?.isIndexing
                          ? `Indexing Google Drive… ${gdriveIndex.percent}%`
                          : `Google Drive Index (${(gdriveIndex?.indexedCount ?? 0).toLocaleString()} items)`
                      }
                      desc={
                        gdriveIndex?.isIndexing
                          ? `${gdriveIndex.indexedCount.toLocaleString()} items${gdriveIndex.currentFolder ? ` · ${gdriveIndex.currentFolder}` : ''}`
                          : gdriveIndex?.lastIndexedAt
                            ? `Last indexed: ${new Date(gdriveIndex.lastIndexedAt).toLocaleString()}`
                            : 'Auto-detects mounted Google Drive for Desktop drives and mirrored folders'
                      }
                    >
                      <button
                        className="ray-btn"
                        disabled={gdriveIndex?.isIndexing}
                        onClick={async () => {
                          const st = await callBridge<GoogleDriveIndexStatus>('gdrive.reindex');
                          if (st) setGdriveIndex(st);
                          flash('Google Drive indexing started');
                        }}
                      >
                        <RotateCcw size={13} /> {gdriveIndex?.isIndexing ? 'Indexing...' : 'Reindex Now'}
                      </button>
                    </Row>
                    {gdriveIndex?.isIndexing && (
                      <div style={{ padding: '0 16px 12px' }}>
                        <div style={{ width: '100%', height: 5, borderRadius: 99, background: 'rgba(255,255,255,0.1)', overflow: 'hidden' }}>
                          <div
                            style={{
                              width: `${Math.max(4, gdriveIndex.percent)}%`,
                              height: '100%',
                              background: '#34A853',
                              transition: 'width 160ms ease',
                            }}
                          />
                        </div>
                      </div>
                    )}
                  </div>

                  <div className="ray-settings-section-title">
                    Detected Synced Drives ({activeCount < detected.length ? `${activeCount} active / ${detected.length} detected` : detected.length})
                  </div>
                  <div className="ray-settings-group">
                    {detected.length === 0 ? (
                      <div className="ray-settings-row">
                        <div className="ray-settings-row-desc">No synced Google Drive detected yet. Mount Google Drive for Desktop or add a folder below.</div>
                      </div>
                    ) : (
                      detected.map((d) => {
                        const ignored = isDriveIgnored(d);
                        return (
                          <div key={d.rootPath} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1, opacity: ignored ? 0.55 : 1 }}>
                              <HardDrive size={14} style={{ color: ignored ? 'var(--color-text-tertiary)' : '#34A853', flexShrink: 0 }} />
                              <span style={{ fontSize: 12.5, fontWeight: 500 }}>{d.accountLabel}</span>
                              <span style={{ fontSize: 11.5, color: 'var(--color-text-secondary)' }}>{d.rootPath}</span>
                            </div>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>
                              {ignored && (
                                <span
                                  className="ray-tag"
                                  style={{ background: 'rgba(239,68,68,0.16)', color: '#F87171', borderColor: 'rgba(239,68,68,0.28)' }}
                                >
                                  Ignored
                                </span>
                              )}
                              <span className="ray-tag">{d.kind}</span>
                              <button
                                className="ray-btn"
                                style={{ height: 24, padding: '0 9px', fontSize: 11.5 }}
                                onClick={async () => {
                                  const res = await callBridge<{ ok: boolean; message: string; status?: GoogleDriveIndexStatus }>(
                                    'gdrive.setDriveIgnored',
                                    { rootPath: d.rootPath, ignored: !ignored }
                                  );
                                  if (res?.status) setGdriveIndex(res.status);
                                  flash(res?.message || (ignored ? 'Drive included' : 'Drive ignored'));
                                }}
                              >
                                {ignored ? <><Eye size={12} /> Include</> : <><EyeOff size={12} /> Ignore</>}
                              </button>
                            </div>
                          </div>
                        );
                      })
                    )}
                  </div>

                  <div className="ray-settings-section-title">Custom Google Drive Folders</div>
                  <div className="ray-settings-group">
                    {customPaths.map((dir, i) => (
                      <div key={`${dir}-${i}`} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                          <FolderOpen size={14} style={{ color: 'var(--color-text-secondary)' }} />
                          <span style={{ fontSize: 12.5 }}>{dir}</span>
                        </div>
                        <button
                          className="ray-btn"
                          style={{ height: 24, padding: '0 8px' }}
                          onClick={() => updateSetting('googleDrivePaths', JSON.stringify(customPaths.filter((_, idx) => idx !== i)))}
                        >
                          <Trash2 size={12} />
                        </button>
                      </div>
                    ))}
                    <div className="ray-settings-row" style={{ padding: '8px 14px', gap: 8 }}>
                      <input
                        className="ray-input"
                        style={{ flex: 1, height: 28, fontSize: 12 }}
                        placeholder="Add synced Google Drive folder path..."
                        value={newGdrivePath}
                        onChange={(e) => setNewGdrivePath(e.target.value)}
                      />
                      <button
                        className="ray-btn"
                        style={{ height: 28 }}
                        onClick={() => {
                          const v = newGdrivePath.trim();
                          if (!v) return;
                          updateSetting('googleDrivePaths', JSON.stringify([...customPaths, v]));
                          setNewGdrivePath('');
                          flash('Google Drive folder added');
                        }}
                      >
                        <Plus size={13} /> Add
                      </button>
                    </div>
                  </div>

                  <div className="ray-settings-section-title">Ignored Folders ({gdriveExcludedFolders.length})</div>
                  <div className="ray-settings-group">
                    {gdriveExcludedFolders.length === 0 ? (
                      <div className="ray-settings-row" style={{ padding: '9px 14px' }}>
                        <div className="ray-settings-row-desc">
                          No ignored Google Drive folders yet. Add a full path (e.g. G:\My Drive\Archive) or folder name to skip during indexing.
                        </div>
                      </div>
                    ) : (
                      gdriveExcludedFolders.map((dir, i) => (
                        <div key={`${dir}-${i}`} className="ray-settings-row" style={{ padding: '9px 14px' }}>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                            <EyeOff size={14} style={{ color: 'var(--color-text-secondary)', flexShrink: 0 }} />
                            <span style={{ fontSize: 12.5, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{dir}</span>
                          </div>
                          <button
                            className="ray-btn"
                            style={{ height: 24, padding: '0 8px' }}
                            onClick={() => {
                              updateSetting('googleDriveExcludedFolders', JSON.stringify(gdriveExcludedFolders.filter((_, idx) => idx !== i)));
                              flash('Removed from ignored Google Drive folders');
                            }}
                          >
                            <Trash2 size={12} />
                          </button>
                        </div>
                      ))
                    )}
                    <div className="ray-settings-row" style={{ padding: '8px 14px', gap: 8 }}>
                      <input
                        className="ray-input"
                        style={{ flex: 1, height: 28, fontSize: 12 }}
                        placeholder="Ignore Drive folder path or name (e.g. G:\My Drive\Archive)..."
                        value={newGdriveExcludePath}
                        onChange={(e) => setNewGdriveExcludePath(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            const v = newGdriveExcludePath.trim();
                            if (!v) return;
                            if (!gdriveExcludedFolders.some((x) => x.toLowerCase() === v.toLowerCase())) {
                              updateSetting('googleDriveExcludedFolders', JSON.stringify([...gdriveExcludedFolders, v]));
                            }
                            setNewGdriveExcludePath('');
                            flash('Google Drive folder ignored');
                          }
                        }}
                      />
                      <button
                        className="ray-btn"
                        style={{ height: 28 }}
                        onClick={async () => {
                          const picked = await callBridge<string | null>('files.pickFolder', { title: 'Select Google Drive Folder to Ignore' });
                          if (!picked) return;
                          if (!gdriveExcludedFolders.some((x) => x.toLowerCase() === picked.toLowerCase())) {
                            updateSetting('googleDriveExcludedFolders', JSON.stringify([...gdriveExcludedFolders, picked]));
                          }
                          flash('Google Drive folder ignored');
                        }}
                      >
                        <FolderOpen size={13} /> Browse...
                      </button>
                      <button
                        className="ray-btn"
                        style={{ height: 28 }}
                        onClick={() => {
                          const v = newGdriveExcludePath.trim();
                          if (!v) return;
                          if (!gdriveExcludedFolders.some((x) => x.toLowerCase() === v.toLowerCase())) {
                            updateSetting('googleDriveExcludedFolders', JSON.stringify([...gdriveExcludedFolders, v]));
                          }
                          setNewGdriveExcludePath('');
                          flash('Google Drive folder ignored');
                        }}
                      >
                        <Plus size={13} /> Ignore
                      </button>
                    </div>
                  </div>
                  {commandsForPage((c) => c.category === 'Google Drive')}
                </>
              );
            })()}
            {nav === 'gemini' && (
              <>
                <div className="ray-settings-group">
                  <Row
                    title={
                      geminiStatus?.installed
                        ? `Gemini Desktop ${geminiStatus.running ? '(Running)' : '(Ready to Launch)'}`
                        : 'Gemini Desktop Not Found'
                    }
                    desc={
                      geminiStatus?.installed
                        ? `${geminiStatus.executablePath}${geminiStatus.detectedShortcut ? ` · Popup shortcut: ${geminiStatus.detectedShortcut}${geminiStatus.shortcutConflictsWithLauncher ? ' (matches nstart77 hotkey — Auto launches directly)' : ''}` : ''}`
                        : 'Install Google Gemini for Windows or set the custom executable path below'
                    }
                  >
                    <button
                      className="ray-btn"
                      onClick={async () => {
                        const st = await callBridge<GeminiDesktopStatus>('gemini.status');
                        if (st) setGeminiStatus(st);
                        flash('Refreshed Gemini status');
                      }}
                    >
                      <RefreshCw size={13} /> Refresh
                    </button>
                    <button
                      className="ray-btn primary"
                      onClick={async () => {
                        const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: '' });
                        if (res?.message) flash(res.message);
                      }}
                    >
                      <Sparkles size={13} /> Open Popup
                    </button>
                  </Row>
                </div>

                <div className="ray-settings-section-title">Behavior</div>
                <div className="ray-settings-group">
                  <Row
                    title='Show "Ask Gemini" in Root Search'
                    desc='Type "g <prompt>" or "gemini <prompt>" or pick Ask Gemini from fallback search actions'
                  >
                    <Toggle
                      checked={settings.showGeminiInRoot !== 'false'}
                      onChange={(v) => updateSetting('showGeminiInRoot', String(v))}
                    />
                  </Row>
                  <Row
                    title="Start New Chat Automatically"
                    desc="Opens a fresh chat (Ctrl+Shift+O) in Gemini Desktop before pasting your prompt"
                  >
                    <Toggle
                      checked={settings.geminiNewChat !== 'false'}
                      onChange={(v) => updateSetting('geminiNewChat', String(v))}
                    />
                  </Row>
                  <Row
                    title="Auto-Submit Prompt"
                    desc="Press Enter automatically after pasting your prompt into the Gemini Desktop popup"
                  >
                    <Toggle
                      checked={settings.geminiAutoSubmit !== 'false'}
                      onChange={(v) => updateSetting('geminiAutoSubmit', String(v))}
                    />
                  </Row>
                  <Row
                    title="Popup Trigger Mode"
                    desc="How nstart77 opens the Gemini Desktop popup"
                  >
                    <select
                      className="ray-input"
                      style={{ width: 220 }}
                      value={settings.geminiTriggerMode ?? 'auto'}
                      onChange={(e) => updateSetting('geminiTriggerMode', e.target.value)}
                    >
                      <option value="auto">Auto (avoid hotkey conflicts)</option>
                      <option value="launch">Launch / Focus Gemini.exe</option>
                      <option value="shortcut">Send Gemini Popup Shortcut</option>
                    </select>
                  </Row>
                  <Row
                    title="Custom Gemini Executable Path"
                    desc={settings.geminiAppPath ? settings.geminiAppPath : 'Auto-detected from LocalAppData / Start Menu'}
                  >
                    <button
                      className="ray-btn"
                      onClick={async () => {
                        const picked = await callBridge<string | null>('gemini.pickExe');
                        if (!picked) return;
                        await updateSetting('geminiAppPath', picked);
                        const st = await callBridge<GeminiDesktopStatus>('gemini.status');
                        if (st) setGeminiStatus(st);
                        flash('Updated Gemini path');
                      }}
                    >
                      <FolderOpen size={13} /> Browse...
                    </button>
                    {settings.geminiAppPath && (
                      <button
                        className="ray-btn"
                        onClick={async () => {
                          await updateSetting('geminiAppPath', '');
                          const st = await callBridge<GeminiDesktopStatus>('gemini.status');
                          if (st) setGeminiStatus(st);
                          flash('Cleared custom Gemini path');
                        }}
                      >
                        Clear
                      </button>
                    )}
                  </Row>
                </div>
                <AiSettingsSection settings={settings} updateSetting={updateSetting} />
                {commandsForPage((c) => c.category === 'Gemini Desktop')}
              </>
            )}
            {nav === 'herdr' && <HerdrSettingsSection settings={settings} updateSetting={updateSetting} flash={flash} />}
            {nav === 'addons' && <AddonsSettingsSection flash={flash} openTab={(t) => { if (NAV_ITEMS.some((n) => n.id === t)) navigate(t as NavId); }} />}
            {nav === 'downloads-stack' && <DownloadsStackSettingsSection settings={settings} updateSetting={updateSetting} flash={flash} />}
            {nav === 'dictation' && (
              <DictationSettingsSection settings={settings} updateSetting={updateSetting} flash={flash} hotkeyStatus={hotkeyStatus} HotkeyInput={HotkeyInput} />
            )}
            {nav === 'calculator' && (() => {
              const currencies = parseCurrenciesSetting(settings.calculatorCurrencies);
              const saveCurrencies = (next: CurrencyConfig[]) => {
                updateSetting('calculatorCurrencies', JSON.stringify(next));
              };
              const availableToAdd = CURRENCY_CATALOG.filter(
                (cat) => !currencies.some((c) => c.code === cat.code)
              );
              const selectedAddCode =
                addCurrencyCode && availableToAdd.some((c) => c.code === addCurrencyCode)
                  ? addCurrencyCode
                  : availableToAdd[0]?.code ?? '';
              const rateCtx = {
                currencies,
                liveRates: currencyRates?.rates,
                ratesUpdatedAt: currencyRates?.updatedAt,
                ratesSource: currencyRates?.source,
              };

              return (
                <>
                  <div className="ray-settings-group">
                    <Row
                      title="Default Target Currency"
                      desc="Used when typing shorthand like $100, €50, or 250 ils in the search bar"
                    >
                      <select
                        className="ray-input"
                        style={{ width: 170 }}
                        value={settings.defaultCurrency ?? currencies[1]?.code ?? currencies[0]?.code ?? 'ILS'}
                        onChange={(e) => {
                          updateSetting('defaultCurrency', e.target.value);
                          flash(`Default target set to ${e.target.value}`);
                        }}
                      >
                        {currencies.map((c) => (
                          <option key={c.code} value={c.code}>
                            {c.code} — {c.name}
                          </option>
                        ))}
                      </select>
                    </Row>
                    <Row
                      title="Live Exchange Rates"
                      desc={
                        currencyRates?.updatedAt
                          ? `Source: ${currencyRates.source === 'live' ? 'Live online' : 'Cached'} · Updated ${new Date(currencyRates.updatedAt).toLocaleString()}`
                          : 'Using built-in offline reference rates until refreshed'
                      }
                    >
                      <button
                        className="ray-btn"
                        disabled={refreshingRates}
                        onClick={async () => {
                          setRefreshingRates(true);
                          try {
                            const res = await callBridge<CurrencyRatesResponse>('calc.currencyRates', { force: true });
                            if (res) setCurrencyRates(res);
                            flash(res?.source === 'live' ? 'Live exchange rates updated' : 'Using offline/cached rates');
                          } finally {
                            setRefreshingRates(false);
                          }
                        }}
                      >
                        <RefreshCw size={13} /> {refreshingRates ? 'Refreshing...' : 'Refresh Rates'}
                      </button>
                    </Row>
                  </div>

                  <div className="ray-settings-section-title" style={{ marginTop: 6 }}>Smart Answers</div>
                  <div className="ray-settings-group">
                    <Row
                      title="Smart Answers in Search"
                      desc='Weather, time in a city, days until a date/holiday, Hebrew conversions ("100 דולר לשקל") and "Ask AI" for questions'
                    >
                      <Toggle checked={settings.smartAnswers !== 'false'} onChange={(v) => updateSetting('smartAnswers', String(v))} />
                    </Row>
                    <Row title="Default Weather City" desc='Used for a bare "weather" / "מזג אוויר" query (otherwise the last city you looked up)'>
                      <input
                        key={settings.weatherCity ?? ''}
                        className="ray-input"
                        style={{ width: 170 }}
                        placeholder="e.g. Tel Aviv"
                        defaultValue={settings.weatherCity ?? ''}
                        onBlur={(e) => {
                          const v = e.target.value.trim();
                          if (v !== (settings.weatherCity ?? '')) {
                            updateSetting('weatherCity', v);
                            flash(v ? `Weather city set to ${v}` : 'Weather city cleared');
                          }
                        }}
                      />
                    </Row>
                    <Row title="AI for Questions" desc="CLI that answers questions typed in the search bar (runs headless when you press Enter)">
                      <select
                        className="ray-input"
                        style={{ width: 170 }}
                        value={settings.smartCli ?? ''}
                        onChange={(e) => updateSetting('smartCli', e.target.value)}
                      >
                        <option value="">Auto (first installed)</option>
                        <option value="claude">Claude Code</option>
                        <option value="codex">Codex</option>
                        <option value="gemini">Gemini CLI</option>
                      </select>
                    </Row>
                  </div>

                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, marginTop: 6 }}>
                    <div>
                      <div className="ray-settings-section-title" style={{ margin: 0 }}>Currencies ({currencies.length})</div>
                      <div className="ray-settings-row-desc" style={{ marginTop: 2 }}>
                        Shown as quick conversion chips in the search bar · Leave custom rate blank to use live market rate
                      </div>
                    </div>
                    <button
                      className="ray-btn"
                      onClick={() => {
                        saveCurrencies(DEFAULT_CURRENCIES);
                        flash('Reset currencies to defaults');
                      }}
                    >
                      <RotateCcw size={13} /> Reset Defaults
                    </button>
                  </div>

                  <div className="ray-settings-group">
                    {currencies.map((cur) => {
                      const eff = getEffectiveRate(cur.code, rateCtx);
                      const effDisplay =
                        cur.code === 'USD'
                          ? 'Base currency (1 USD)'
                          : eff
                            ? `1 USD = ${eff.rate < 0.01 ? eff.rate.toFixed(6) : eff.rate.toFixed(4)} ${cur.code}${eff.isCustom ? ' (custom)' : eff.isLive ? ' (live)' : ' (ref)'}`
                            : 'No rate';
                      return (
                        <div key={cur.code} className="ray-settings-row" style={{ padding: '9px 14px', gap: 10 }}>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0, flex: 1 }}>
                            <span className="ray-tag" style={{ minWidth: 34, textAlign: 'center', fontWeight: 600 }}>
                              {cur.symbol.trim() || cur.code}
                            </span>
                            <div style={{ minWidth: 0 }}>
                              <div style={{ fontSize: 12.5, fontWeight: 600 }}>
                                {cur.code} <span style={{ fontWeight: 400, color: 'var(--color-text-secondary)' }}>— {cur.name}</span>
                              </div>
                              <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>{effDisplay}</div>
                            </div>
                          </div>
                          {cur.code !== 'USD' && (
                            <input
                              type="number"
                              step="any"
                              min="0"
                              className="ray-input"
                              style={{ width: 108, height: 28, fontSize: 11.5, padding: '0 8px' }}
                              placeholder="Custom rate..."
                              defaultValue={cur.customRate !== undefined ? String(cur.customRate) : ''}
                              onBlur={(e) => {
                                const rawVal = e.target.value.trim();
                                const num = rawVal ? parseFloat(rawVal) : undefined;
                                const valid = num !== undefined && Number.isFinite(num) && num > 0 ? num : undefined;
                                if (valid !== cur.customRate) {
                                  saveCurrencies(currencies.map((x) => (x.code === cur.code ? { ...x, customRate: valid } : x)));
                                  flash(valid ? `Custom rate saved for ${cur.code}` : `Using live rate for ${cur.code}`);
                                }
                              }}
                            />
                          )}
                          <button
                            className="ray-btn"
                            style={{ height: 26, padding: '0 8px' }}
                            disabled={currencies.length <= 1}
                            title={currencies.length <= 1 ? 'Keep at least one currency' : `Remove ${cur.code}`}
                            onClick={() => {
                              if (currencies.length <= 1) return;
                              saveCurrencies(currencies.filter((x) => x.code !== cur.code));
                              flash(`Removed ${cur.code}`);
                            }}
                          >
                            <Trash2 size={12} />
                          </button>
                        </div>
                      );
                    })}

                    {availableToAdd.length > 0 && (
                      <div className="ray-settings-row" style={{ padding: '9px 14px', gap: 8 }}>
                        <Coins size={14} style={{ color: 'var(--color-text-secondary)', flexShrink: 0 }} />
                        <select
                          className="ray-input"
                          style={{ flex: 1, height: 30, fontSize: 12 }}
                          value={selectedAddCode}
                          onChange={(e) => setAddCurrencyCode(e.target.value)}
                        >
                          {availableToAdd.map((c) => (
                            <option key={c.code} value={c.code}>
                              {c.code} — {c.name} ({c.symbol.trim() || c.code})
                            </option>
                          ))}
                        </select>
                        <button
                          className="ray-btn primary"
                          style={{ height: 30 }}
                          onClick={() => {
                            const entry = CURRENCY_CATALOG.find((c) => c.code === selectedAddCode);
                            if (!entry) return;
                            saveCurrencies([...currencies, { code: entry.code, name: entry.name, symbol: entry.symbol }]);
                            flash(`Added ${entry.code}`);
                          }}
                        >
                          <Plus size={13} /> Add Currency
                        </button>
                      </div>
                    )}

                    <div className="ray-settings-row" style={{ padding: '9px 14px', gap: 8, flexWrap: 'wrap' }}>
                      <input
                        className="ray-input"
                        style={{ width: 84, height: 28, fontSize: 12, textTransform: 'uppercase' }}
                        placeholder="Code (SOL)"
                        maxLength={8}
                        value={customCurCode}
                        onChange={(e) => setCustomCurCode(e.target.value.toUpperCase())}
                      />
                      <input
                        className="ray-input"
                        style={{ width: 82, height: 28, fontSize: 12 }}
                        placeholder="Symbol"
                        maxLength={6}
                        value={customCurSymbol}
                        onChange={(e) => setCustomCurSymbol(e.target.value)}
                      />
                      <input
                        className="ray-input"
                        style={{ flex: 1, minWidth: 110, height: 28, fontSize: 12 }}
                        placeholder="Name (optional)"
                        value={customCurName}
                        onChange={(e) => setCustomCurName(e.target.value)}
                      />
                      <input
                        type="number"
                        step="any"
                        min="0"
                        className="ray-input"
                        style={{ width: 118, height: 28, fontSize: 12 }}
                        placeholder="Per 1 USD"
                        value={customCurRate}
                        onChange={(e) => setCustomCurRate(e.target.value)}
                      />
                      <button
                        className="ray-btn"
                        style={{ height: 28 }}
                        onClick={() => {
                          const code = customCurCode.trim().toUpperCase();
                          const rate = parseFloat(customCurRate.trim());
                          if (!code || !/^[A-Z]{2,8}$/.test(code)) {
                            flash('Enter a 2–8 letter currency code');
                            return;
                          }
                          if (!Number.isFinite(rate) || rate <= 0) {
                            flash('Enter a valid rate per 1 USD');
                            return;
                          }
                          if (currencies.some((c) => c.code === code)) {
                            flash(`${code} is already in the list`);
                            return;
                          }
                          saveCurrencies([
                            ...currencies,
                            {
                              code,
                              name: customCurName.trim() || code,
                              symbol: customCurSymbol.trim() || `${code} `,
                              customRate: rate,
                            },
                          ]);
                          setCustomCurCode('');
                          setCustomCurSymbol('');
                          setCustomCurName('');
                          setCustomCurRate('');
                          flash(`Added custom currency ${code}`);
                        }}
                      >
                        <Plus size={13} /> Add Custom
                      </button>
                    </div>
                  </div>
                  {commandsForPage((c) => c.category === 'Calculator')}
                </>
              );
            })()}
            {nav === 'developer' && commandsForPage((c) => c.category === 'Color Picker' || c.category === 'System Utilities' || c.category === 'Developer Utilities')}
            {nav === 'navigation' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Replace Alt+Tab Window Switcher" desc="Use nstart77 Task Switcher when pressing Alt+Tab or Alt+Shift+Tab">
                    <Toggle checked={settings.replaceAltTab !== 'false'} onChange={(v) => updateSetting('replaceAltTab', String(v))} />
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'Navigation' || c.category === 'Task Switcher')}
              </>
            )}
            {nav === 'quicklinks' && commandsForPage((c) => c.category === 'Quicklinks' || c.category === 'Google Search')}
            {nav === 'raycast' && (
              <>
                <div className="ray-settings-group">
                  <Row title="Open Theme Studio" desc="Create or customize your own color theme">
                    <button className="ray-btn" onClick={() => { setShowThemeStudio(true); navigate('general'); }}>
                      <Paintbrush size={13} /> Open Theme Studio
                    </button>
                  </Row>
                </div>
                {commandsForPage((c) => c.category === 'nstart77' || c.category === 'Extension Store' || c.category === 'Fun')}
              </>
            )}
            {nav === 'focus' && commandsForPage((c) => c.category === 'Pomodoro')}
            {nav === 'run' && commandsForPage((c) => c.id === 'cmd:win-run')}
            {nav === 'system-actions' && commandsForPage((c) => c.category === 'System Actions')}
            {nav === 'typing-practice' && commandsForPage((c) => c.category === 'Typing Practice')}
            {nav === 'windows-settings' && commandsForPage((c) => c.category === 'Windows Settings')}
          </div>
        </div>
      </main>

      {toast && (
        <div className="ray-toast">
          <span style={{ width: 7, height: 7, borderRadius: 99, background: 'var(--green)' }} />
          <span>{toast}</span>
        </div>
      )}
    </div>
  );
};
