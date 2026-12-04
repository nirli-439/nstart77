import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { parseKeyRemaps } from '../lib/keyRemaps';
import {
  Activity, KeyRound, ArrowLeft, ArrowRight, BookOpen, Box, Calculator, Camera, Clipboard, Clock, Code2, Command, Cpu, Crop, ExternalLink, EyeOff,
  FolderGit2, FolderSearch, Gamepad2, GitBranch, Globe, HardDrive, HelpCircle, Keyboard, Languages, Layers, LayoutGrid, Link2, Lock, Monitor, Moon, Network, Package, Paintbrush,
  Mic, Pipette, Play, Power, RefreshCw, RotateCcw, Scissors, Search, Server, Settings, SkipBack, SkipForward, Sliders, Smile,
  Sparkles, StickyNote, Store, Pin, PinOff, SunMoon, Terminal, Timer, Trash2, Variable, Volume1, Volume2, VolumeX, Wand2, AppWindow,
} from 'lucide-react';
import {
  AppInfo, BootstrapData, callBridge, CommandOverride, CurrencyRatesResponse, CustomExtension, CustomTheme, FileIndexStatus, FrecencyEntry,
  GoogleDriveIndexStatus, NoteItem, onBridgeEvent, QuicklinkItem, ScriptCommand, ScriptRunResult, SnippetItem, UpdateCheckInfo,
} from '../lib/bridge';
import { evaluateCalculator, parseCurrenciesSetting } from '../lib/calculator';
import { frecencyBoost, fuzzyMatch } from '../lib/fuzzy';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { applyThemeToDocument, resolveEffectiveThemeId } from '../lib/themes';
import { BuiltinRoute, PERSONAL_COMMANDS, PersonalCommandDef, WINDOW_LAYOUTS } from '../data/commands';
import { ActionItem, ActionPanel } from '../components/ActionPanel';
import { ConfettiCanvas } from '../components/ConfettiCanvas';
import { SnowfallOverlay } from '../components/SnowfallOverlay';
import { BootSplash, BootSplashFade } from '../components/BootSplash';
import { RowDetail, RowUsage, useRowDetails } from '../components/ResultRowDetails';
import { HighlightText, Shortcut, WindowLayoutThumb } from '../components/Keycap';
import { ClipboardHistoryView } from '../views/ClipboardHistoryView';
import { SnippetsView } from '../views/SnippetsView';
import { QuicklinksView } from '../views/QuicklinksView';
import { FileSearchView } from '../views/FileSearchView';
import { WindowManagementView } from '../views/WindowManagementView';
import { WindowSwitcherView } from '../views/WindowSwitcherView';
import { EmojiPickerView } from '../views/EmojiPickerView';
import { ProcessManagerView } from '../views/ProcessManagerView';
import { AppControlTab, AppControlView } from '../views/AppControlView';
import { ScriptCommandsView } from '../views/ScriptCommandsView';
import { ColorPickerView } from '../views/ColorPickerView';
import { CalculatorHistoryView } from '../views/CalculatorHistoryView';
import { FocusTimerView } from '../views/FocusTimerView';
import { TypingPracticeView } from '../views/TypingPracticeView';
import { DictionaryView } from '../views/DictionaryView';
import { ExtensionStoreView } from '../views/ExtensionStoreView';
import { TranslateView } from '../views/TranslateView';
import { GoogleSearchView } from '../views/GoogleSearchView';
import { ChromeView } from '../views/ChromeView';
import { GoogleDriveView } from '../views/GoogleDriveView';
import { ScreenCaptureView } from '../views/ScreenCaptureView';
import { PackageManagerView } from '../views/PackageManagerView';
import { NetworkPortsView } from '../views/NetworkPortsView';
import { DevToolsView } from '../views/DevToolsView';
import { GitHubSearchView } from '../views/GitHubSearchView';
import { WorldClockView } from '../views/WorldClockView';
import { WindowsServicesView } from '../views/WindowsServicesView';
import { ActivePluginSession, PluginRunnerView } from '../views/PluginRunnerView';
import { ProjectsView } from '../views/ProjectsView';
import { SystemDashboardView } from '../views/SystemDashboardView';
import { formatTimerClock, parseTimerExpression, QuickTimerItem, QuickTimersView } from '../views/QuickTimersView';
import { DockerWslView } from '../views/DockerWslView';
import { SshHostsView } from '../views/SshHostsView';
import { PasswordsView } from '../views/PasswordsView';
import { ToolsView } from '../views/ToolsView';
import { buildPasswordFallbackRow, buildPasswordRootRows, buildToolRootRows, usePasswordRootMatches } from '../lib/rootExtras';
import { useRequiredTools } from '../lib/requiredTools';
import { buildIndexRootRows, useRootIndex } from '../lib/rootIndex';
import { buildHerdrRootRows, useHerdr } from '../lib/herdr';
import { buildDownloadsStackRootRows, useDownloadsStack } from '../lib/downloadsStack';
import { buildNotifChatRootRows, notifChatEnabled, useNotifChatItems } from '../lib/notifChat';
import { WslView } from '../views/WslView';
import { buildWslRootRows, useWslRootDistros } from '../lib/devLaunch';
import { EnvExplorerView } from '../views/EnvExplorerView';
import { TextTransformView } from '../views/TextTransformView';
import { TasksView } from '../views/TasksView';
import { buildProductivityRows, insertProductivityRows, productivityIcon } from '../lib/productivityRows';
import { AppPacksView } from '../views/AppPacksView';
import { AiCommandsView } from '../views/AiCommandsView';
import { buildAiRootRows, runRootAiCommand, setAiSettingsSnapshot } from '../lib/aiRootIntegration';
import { formatUsedAgo, rankSuggestions, recentUses } from '../lib/suggestions';
import { evaluateSmartCalc, useSmartAnswers } from '../lib/smartAnswers';
import { findScope, settingOn } from '../lib/searchBar';
import { buildSearchBarFallbackRows, buildSearchBarTopRows, searchBarFallbackLead, usePathProbe } from '../lib/searchBarRows';
import { useSearchBarController } from '../lib/searchBarController';
import { SearchBarField } from '../components/SearchBarField';
import { greetingFor } from '../lib/greeting';

interface RootRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  hotkey?: string;
  alias?: string;
  indices?: number[];
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: (inlineArg?: string) => void;
  extraActions?: ActionItem[];
  hasInlineArg?: boolean;
  inlinePlaceholder?: string;
  /** Tab key action; overrides hasInlineArg's Tab-runs-onExecute (e.g. Herdr: prompt an agent). */
  onTab?: () => void;
  /** Usage hint shown on Suggested/Recent rows (e.g. "Often used around 9:00"). */
  hint?: string;
}

/** Rows that don't record their own usage but are worth suggesting later (recorded by runRow). */
const GENERIC_USAGE_PREFIXES = ['ql:', 'sn:', 'note:', 'script:', 'ssh:', 'project:', 'docker:', 'wsl:', 'ext:'];
const SUGGESTED_MAX = 6;
const RECENT_MAX = 5;
const COMPACT_SUGGESTIONS_MAX = 5;
/**
 * Native launcher-window heights (DIPs). These mirror the CSS exactly (tokens.css, raycast.css,
 * lookAndFeel.css): change one, change the other, or compact mode gets clipped or padded.
 *   shell border            1 top + 1 bottom                        = 2
 *   search bar              --main-window-header-height             = 50 (comfortable 54)
 *   suggestion strip        1 border + 4 + rows * row height + 4    = rows * 32 + 9 (comfortable 34)
 *   favorites dock          1 border + 8 + 32 button + 8            = 49
 */
const LAUNCHER_METRICS = {
  expandedHeight: 475,
  shellBorder: 2,
  favsDock: 49,
  stripChrome: 9,
  compact: { header: 50, stripRow: 32 },
  comfortable: { header: 54, stripRow: 34 },
} as const;

function matchesActionShortcut(e: KeyboardEvent, shortcut?: string[]): boolean {
  if (!shortcut || shortcut.length === 0) return false;
  const needCtrl = shortcut.some((k) => k === 'Ctrl');
  const needShift = shortcut.some((k) => k === 'Shift');
  const needAlt = shortcut.some((k) => k === 'Alt');
  if (e.ctrlKey !== needCtrl || e.shiftKey !== needShift || e.altKey !== needAlt || e.metaKey) return false;

  const keyToken = shortcut[shortcut.length - 1];
  const target = keyToken === '↵' || keyToken === 'Enter' ? 'enter' : keyToken.toLowerCase();
  return e.key.toLowerCase() === target;
}

function AppIcon({ src }: { src?: string }) {
  const [failed, setFailed] = useState(false);
  if (!src || failed) return <AppWindow size={15} />;
  return <img src={src} alt="" onError={() => setFailed(true)} />;
}

const TOUR_STEPS: {
  title: string;
  desc: string;
  keys: string[];
}[] = [
  {
    title: 'Launch & Install Software',
    desc: 'Type to search apps, Start Menu shortcuts & Steam/Epic games, or install missing software straight from Winget & Chocolatey.',
    keys: ['Alt+Space', 'Win', 'Ctrl+1..9'],
  },
  {
    title: 'Calculator, Currency & Ask Gemini',
    desc: 'Calculate math, convert live currencies ($100, 100 usd to ils), check timezones, or type "g <question>" to ask the Gemini Desktop popup.',
    keys: ['$100', '100 usd to ils', 'g <prompt>'],
  },
  {
    title: 'Home Folder & Google Drive Search',
    desc: 'Search indexed Home folder files and synced Google Drives. Press Ctrl+I on any result to ignore its folder from indexing.',
    keys: ['Search Files', 'Search Google Drive', 'Ctrl+I'],
  },
  {
    title: 'Task Switcher, Clipboard & Notes',
    desc: 'Switch open windows visually with Alt+Tab (Alt+1..9), search Clipboard History with OCR, open Floating Notes, or manage apps in AppControl.',
    keys: ['Alt+Tab', 'Alt+Shift+V', 'Alt+Shift+N'],
  },
  {
    title: 'Key Remaps, Action Menu & Settings',
    desc: 'CapsLock switches input language (Shift+CapsLock for real CapsLock). Press Ctrl+K for actions or Ctrl+, for Settings.',
    keys: ['CapsLock', 'Ctrl+K', 'Ctrl+,'],
  },
];

function renderCommandIcon(icon: string, wmLayout?: string): React.ReactNode {
  if (wmLayout) {
    const found = WINDOW_LAYOUTS.find((w) => w.id === wmLayout);
    if (found) return <WindowLayoutThumb {...found.preview} id={found.id} />;
  }
  switch (icon) {
    case 'store': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FF6363,#D93B3B)' }}><Store size={12} /></span>;
    case 'languages': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#4285F4,#1E40AF)' }}><Languages size={12} /></span>;
    case 'google': return <span className="ray-cmd-badge" style={{ background: '#ffffff', color: '#4285F4' }}><Search size={12} /></span>;
    case 'chrome': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#3B82F6,#1D4ED8)' }}><Globe size={12} /></span>;
    case 'capture': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#38BDF8,#0369A1)' }}><Camera size={12} /></span>;
    case 'crop': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#38BDF8,#0369A1)' }}><Crop size={12} /></span>;
    case 'clipboard': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FF9217,#E06800)' }}><Clipboard size={12} /></span>;
    case 'layers': return <Layers size={15} />;
    case 'rotate-ccw': return <RotateCcw size={15} />;
    case 'scissors': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FF6363,#D93B3B)' }}><Scissors size={12} /></span>;
    case 'link': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#38BDF8,#0284C7)' }}><Link2 size={12} /></span>;
    case 'folder-search': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#4FA3F8,#1B74E4)' }}><FolderSearch size={12} /></span>;
    case 'eye-off': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#64748B,#334155)' }}><EyeOff size={12} /></span>;
    case 'hard-drive': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#34A853,#137333)' }}><HardDrive size={12} /></span>;
    case 'package': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#8B5CF6,#6D28D9)' }}><Package size={12} /></span>;
    case 'book-open': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#3F3F46,#27272A)', border: '1px solid rgba(255,255,255,0.16)' }}><BookOpen size={12} /></span>;
    case 'list-todo': return productivityIcon('tasks');
    case 'sticky-note': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FACC15,#CA8A04)' }}><StickyNote size={12} /></span>;
    case 'layout-grid': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#40A4FF,#1B74E4)' }}><LayoutGrid size={12} /></span>;
    case 'app-window': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#4FA3F8,#1B74E4)' }}><AppWindow size={12} /></span>;
    case 'smile': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FBBF24,#D97706)' }}><Smile size={12} /></span>;
    case 'pipette':
    case 'palette': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#F472B6,#BE185D)' }}><Pipette size={12} /></span>;
    case 'calculator': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#34D399,#059669)' }}><Calculator size={12} /></span>;
    case 'terminal':
    case 'terminal-square': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#52525B,#27272A)' }}><Terminal size={12} /></span>;
    case 'activity': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#34D399,#059669)' }}><Activity size={12} /></span>;
    case 'timer': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#FF6363,#D93B3B)' }}><Timer size={12} /></span>;
    case 'keyboard': return <Keyboard size={15} />;
    case 'sparkles': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#A855F7,#7E22CE)' }}><Sparkles size={12} /></span>;
    case 'gemini': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(135deg,#4285F4,#8B5CF6,#EC4899)' }}><Sparkles size={12} /></span>;
    case 'chatgpt': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#10A37F,#0B7A5F)', fontSize: 8, fontWeight: 800 }}>GPT</span>;
    case 'claude': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#D97757,#B5573A)', fontSize: 13, fontWeight: 700 }}>✳</span>;
    case 'password': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#175DDC,#0E3F9E)' }}><KeyRound size={12} /></span>;
    case 'network': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#10B981,#047857)' }}><Network size={12} /></span>;
    case 'code': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#F59E0B,#B45309)' }}><Code2 size={12} /></span>;
    case 'github': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#3F3F46,#18181B)', border: '1px solid rgba(255,255,255,0.16)' }}><GitBranch size={12} /></span>;
    case 'clock': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#38BDF8,#0284C7)' }}><Clock size={12} /></span>;
    case 'mic': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#F43F5E,#BE123C)' }}><Mic size={12} /></span>;
    case 'server': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#6366F1,#4338CA)' }}><Server size={12} /></span>;
    case 'projects': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#0EA5E9,#0369A1)' }}><FolderGit2 size={12} /></span>;
    case 'play': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#EC4899,#9D174D)' }}><Play size={12} /></span>;
    case 'skip-forward': return <SkipForward size={15} />;
    case 'skip-back': return <SkipBack size={15} />;
    case 'box': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#0284C7,#1E3A8A)' }}><Box size={12} /></span>;
    case 'variable': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#8B5CF6,#5B21B6)' }}><Variable size={12} /></span>;
    case 'wand': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#EC4899,#BE185D)' }}><Wand2 size={12} /></span>;
    case 'settings': return <Settings size={15} />;
    case 'paintbrush': return <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#C084FC,#7C3AED)' }}><Paintbrush size={12} /></span>;
    case 'power': return <Power size={15} style={{ color: 'var(--red)' }} />;
    case 'lock': return <Lock size={15} />;
    case 'moon': return <Moon size={15} />;
    case 'trash-2': return <Trash2 size={15} />;
    case 'sun-moon': return <SunMoon size={15} />;
    case 'volume-2': return <Volume2 size={15} />;
    case 'volume-1': return <Volume1 size={15} />;
    case 'volume-x': return <VolumeX size={15} />;
    case 'camera': return <Camera size={15} />;
    case 'monitor': return <Monitor size={15} />;
    case 'cpu': return <Cpu size={15} />;
    case 'sliders': return <Sliders size={15} />;
    case 'refresh-cw':
    case 'rotate-cw': return <RefreshCw size={15} />;
    default: return <Command size={15} />;
  }
}

export const LauncherApp: React.FC = () => {
  const [query, setQuery] = useState('');
  /** Root search scope chip ("app ", "cmd ", ...) — see lib/searchBar.ts. */
  const [scopeId, setScopeId] = useState<string | null>(null);
  const recordHistoryRef = useRef<() => void>(() => {});
  const [route, setRoute] = useState<BuiltinRoute | 'root'>('root');
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [launchingId, setLaunchingId] = useState<string | null>(null);
  const launchBusyRef = useRef(false);
  const recordUseRef = useRef<(id: string) => void>(() => {});
  /** Runs a root row once: ignores repeat clicks/Enter while it's starting and shows a spinner. */
  const runRow = useCallback(async (row: { id: string; onExecute: () => unknown }) => {
    if (launchBusyRef.current) return;
    launchBusyRef.current = true;
    setLaunchingId(row.id);
    if (GENERIC_USAGE_PREFIXES.some((p) => row.id.startsWith(p))) recordUseRef.current(row.id);
    recordHistoryRef.current();
    try {
      await row.onExecute();
    } catch {
      /* the row reports its own errors */
    } finally {
      window.setTimeout(() => {
        launchBusyRef.current = false;
        setLaunchingId(null);
      }, 350);
    }
  }, []);
  const [actionPanelOpen, setActionPanelOpen] = useState(false);
  const [subviewActions, setSubviewActions] = useState<ActionItem[]>([]);
  const [toast, setToast] = useState<string | null>(null);
  const [confettiKey, setConfettiKey] = useState(0);
  const [launcherVisible, setLauncherVisible] = useState(true);

  // Filter dropdown states for subviews
  const [clipFilter, setClipFilter] = useState('all');
  const [chromeFilter, setChromeFilter] = useState('all');
  const [gdriveFilter, setGdriveFilter] = useState('all');
  const [packageSource, setPackageSource] = useState<'all' | 'winget' | 'choco'>('all');
  const [appControlTab, setAppControlTab] = useState<AppControlTab>('activity');
  const [switcherTrigger, setSwitcherTrigger] = useState<{ seq: number; mode: 'default' | 'next' | 'prev' }>({ seq: 0, mode: 'default' });
  const [emojiCategory, setEmojiCategory] = useState('all');
  const [emojiStatus, setEmojiStatus] = useState('Emoji & Symbols');
  const [activePlugin, setActivePlugin] = useState<ActivePluginSession | null>(null);
  const [quickTimers, setQuickTimers] = useState<QuickTimerItem[]>([]);

  // Inline argument prompt (Tab or Enter on parameterized command/quicklink)
  const [inlinePrompt, setInlinePrompt] = useState<{ title: string; placeholder: string; onSubmit: (val: string) => void; secret?: boolean } | null>(null);
  const [inlineArgVal, setInlineArgVal] = useState('');

  // Data
  const [settings, setSettings] = useState<Record<string, string>>({});
  useEffect(() => setAiSettingsSnapshot(settings), [settings]);
  const [systemAppearance, setSystemAppearance] = useState<'dark' | 'light'>('dark');
  const [customThemes, setCustomThemes] = useState<CustomTheme[]>([]);
  const [frecency, setFrecency] = useState<FrecencyEntry[]>([]);
  const [overrides, setOverrides] = useState<CommandOverride[]>([]);
  const [extensionStates, setExtensionStates] = useState<Record<string, boolean>>({});
  const [localExtensions, setLocalExtensions] = useState<CustomExtension[]>([]);
  const [apps, setApps] = useState<AppInfo[]>([]);
  // App ids currently pinned to the Windows taskbar (drives "Pin to Taskbar" vs "Unpin from Taskbar")
  const [taskbarPinned, setTaskbarPinned] = useState<Set<string>>(() => new Set());
  const refreshTaskbarPins = useCallback(() => {
    callBridge<string[]>('apps.taskbarPinned')
      .then((ids) => { if (Array.isArray(ids)) setTaskbarPinned(new Set(ids)); })
      .catch(() => {});
  }, []);
  const [games, setGames] = useState<AppInfo[]>([]);
  const [quicklinks, setQuicklinks] = useState<QuicklinkItem[]>([]);
  const [snippets, setSnippets] = useState<SnippetItem[]>([]);
  const [scripts, setScripts] = useState<ScriptCommand[]>([]);
  const [notes, setNotes] = useState<NoteItem[]>([]);
  const [conflictBanner, setConflictBanner] = useState<string | null>(null);
  const [updateAvailable, setUpdateAvailable] = useState<UpdateCheckInfo | null>(null);
  const [newAppsBanner, setNewAppsBanner] = useState<AppInfo[]>([]);
  const [fileIndex, setFileIndex] = useState<FileIndexStatus | null>(null);
  const [gdriveIndex, setGdriveIndex] = useState<GoogleDriveIndexStatus | null>(null);
  const [currencyRates, setCurrencyRates] = useState<CurrencyRatesResponse | null>(null);
  const [bootPhase, setBootPhase] = useState<'loading' | 'ready'>('loading');
  const [bootStatus, setBootStatus] = useState('Loading settings & theme...');
  const [tourOpen, setTourOpen] = useState(false);
  const [tourStep, setTourStep] = useState(0);

  const searchRef = useRef<HTMLInputElement>(null);
  const inlineArgRef = useRef<HTMLInputElement>(null);
  const toastTimer = useRef<number>();
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);
  const readySentRef = useRef(false);

  const showToast = useCallback((msg: string) => {
    setToast(msg);
    if (toastTimer.current) window.clearTimeout(toastTimer.current);
    toastTimer.current = window.setTimeout(() => setToast(null), 2200);
  }, []);

  const playChime = useCallback(() => {
    try {
      const Ctx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
      const ctx = new Ctx();
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'sine';
      osc.frequency.setValueAtTime(880, ctx.currentTime);
      osc.frequency.exponentialRampToValueAtTime(1320, ctx.currentTime + 0.18);
      gain.gain.setValueAtTime(0.18, ctx.currentTime);
      gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.65);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start();
      osc.stop(ctx.currentTime + 0.66);
    } catch { }
  }, []);

  const startQuickTimer = useCallback((seconds: number, label: string) => {
    const id = `tm-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`;
    setQuickTimers((prev) => [{ id, label, totalSeconds: seconds, remainingSeconds: seconds, running: true }, ...prev]);
    showToast(`Timer started: ${label} (${formatTimerClock(seconds)})`);
  }, [showToast]);

  const toggleQuickTimer = useCallback((id: string) => {
    setQuickTimers((prev) => prev.map((t) => (t.id === id ? { ...t, running: !t.running } : t)));
  }, []);

  const deleteQuickTimer = useCallback((id: string) => {
    setQuickTimers((prev) => prev.filter((t) => t.id !== id));
  }, []);

  useEffect(() => {
    if (!quickTimers.some((t) => t.running)) return;
    const id = window.setInterval(() => {
      setQuickTimers((prev) => {
        const finished: string[] = [];
        const next = prev
          .map((t) => {
            if (!t.running) return t;
            const rem = t.remainingSeconds - 1;
            if (rem <= 0) {
              finished.push(t.label);
              return null;
            }
            return { ...t, remainingSeconds: rem };
          })
          .filter((x): x is QuickTimerItem => x !== null);
        if (finished.length > 0) {
          playChime();
          showToast(`Timer finished: ${finished.join(', ')}`);
          callBridge('tips.notify', { title: 'Timer finished', body: finished.join(', ') }).catch(() => {});
        }
        return next;
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [quickTimers, playChime, showToast]);

  const refreshData = useCallback(async () => {
    try {
      const boot = await callBridge<BootstrapData>('bootstrap.get');
      setSettings(boot.settings);
      const sysApp = boot.systemAppearance ?? 'dark';
      setSystemAppearance(sysApp);
      setCustomThemes(boot.customThemes);
      setFrecency(boot.frecency);
      setOverrides(boot.overrides);
      setExtensionStates(boot.extensionStates ?? {});
      setLocalExtensions(boot.localExtensions ?? []);
      applyThemeToDocument(
        resolveEffectiveThemeId(boot.settings, sysApp),
        boot.customThemes,
        boot.settings.interfaceSize ?? 'medium'
      );
      if (boot.hotkeyStatus.fallbackUsed && boot.hotkeyStatus.conflictMessage) {
        setConflictBanner(boot.hotkeyStatus.conflictMessage);
      } else {
        setConflictBanner(null);
      }

      setBootStatus('Loading apps, commands & shortcuts...');
      const [a, g, q, s, sc, nts] = await Promise.all([
        callBridge<AppInfo[]>('apps.list'),
        callBridge<AppInfo[]>('games.list'),
        callBridge<QuicklinkItem[]>('quicklinks.list'),
        callBridge<SnippetItem[]>('snippets.list'),
        callBridge<ScriptCommand[]>('scripts.list'),
        callBridge<NoteItem[]>('notes.list'),
      ]);
      setApps(a);
      setGames(g);
      setQuicklinks(q);
      refreshTaskbarPins();
      setSnippets(s);
      setScripts(sc);
      setNotes(nts);
      callBridge<FileIndexStatus>('files.indexStatus').then((st) => {
        if (st) setFileIndex(st);
      }).catch(() => {});
      callBridge<GoogleDriveIndexStatus>('gdrive.status').then((st) => {
        if (st) setGdriveIndex(st);
      }).catch(() => {});
      callBridge<CurrencyRatesResponse>('calc.currencyRates').then((res) => {
        if (res) setCurrencyRates(res);
      }).catch(() => {});

      if (boot.settings.tourDismissed !== 'true') {
        setTourOpen(true);
        setTourStep(0);
      }
    } finally {
      setBootPhase('ready');
      if (!readySentRef.current) {
        readySentRef.current = true;
        callBridge('app.launcherReady').catch(() => {});
      }
      setTimeout(() => searchRef.current?.focus(), 20);
    }
  }, []);

  useEffect(() => {
    refreshData();
    const unsub1 = onBridgeEvent<{ route?: string }>('window:shown', (p) => {
      setLauncherVisible(true);
      refreshTaskbarPins();
      setActionPanelOpen(false);
      setInlinePrompt(null);
      setInlineArgVal('');
      setQuery('');
      setSelectedIndex(0);
      if (p?.route === 'clipboard') {
        setRoute('clipboard');
      } else if (p?.route === 'tour') {
        setRoute('root');
        setTourOpen(true);
        setTourStep(0);
      } else if (p?.route === 'alttab:next') {
        setRoute('switch-windows');
        setSwitcherTrigger((s) => ({ seq: s.seq + 1, mode: 'next' }));
      } else if (p?.route === 'alttab:prev') {
        setRoute('switch-windows');
        setSwitcherTrigger((s) => ({ seq: s.seq + 1, mode: 'prev' }));
      } else if (p?.route?.startsWith('query:')) {
        // Pre-filled search (e.g. "Try it" from the tips assistant)
        setRoute('root');
        setChromeFilter('all');
        setQuery(p.route.slice(6));
      } else if (p?.route?.startsWith('run:')) {
        const cmdId = p.route.slice(4);
        const cmd = PERSONAL_COMMANDS.find((c) => c.id === cmdId);
        if (cmd?.chromeFilter) setChromeFilter(cmd.chromeFilter);
        if (cmd?.appControlTab) setAppControlTab(cmd.appControlTab);
        if (cmd?.packageSource) setPackageSource(cmd.packageSource);
        if (cmd?.route) setRoute(cmd.route);
        if (cmd?.route === 'switch-windows') {
          setSwitcherTrigger((s) => ({ seq: s.seq + 1, mode: 'default' }));
        }
      } else {
        setRoute('root');
        setChromeFilter('all');
      }
      setTimeout(() => {
        window.focus();
        searchRef.current?.focus();
      }, 20);
    });
    const unsub7 = onBridgeEvent('window:hidden', () => {
      setLauncherVisible(false);
      setActionPanelOpen(false);
      setInlinePrompt(null);
      setInlineArgVal('');
      setQuery('');
      setSelectedIndex(0);
    });
    const unsub2 = onBridgeEvent<{ all: Record<string, string>; systemAppearance?: 'dark' | 'light' }>('settings:changed', (p) => {
      if (p?.all) {
        const sysApp = p.systemAppearance ?? systemAppearance;
        if (p.systemAppearance) setSystemAppearance(p.systemAppearance);
        setSettings(p.all);
        applyThemeToDocument(
          resolveEffectiveThemeId(p.all, sysApp),
          customThemes,
          p.all.interfaceSize ?? 'medium'
        );
      }
    });
    const unsub3 = onBridgeEvent<CustomTheme[]>('themes:changed', (list) => {
      setCustomThemes(list);
    });
    const unsub4 = onBridgeEvent<CommandOverride[]>('overrides:changed', (list) => {
      setOverrides(list);
    });
    const unsub5 = onBridgeEvent<{ states?: Record<string, boolean>; local?: CustomExtension[] }>('extensions:changed', (p) => {
      if (p?.states) setExtensionStates(p.states);
      if (p?.local) setLocalExtensions(p.local);
    });
    const unsub6 = onBridgeEvent<AppInfo[]>('apps:changed', (list) => {
      if (Array.isArray(list)) setApps(list);
    });
    const unsub8 = onBridgeEvent<NoteItem[]>('notes:changed', (list) => {
      if (Array.isArray(list)) setNotes(list);
    });
    const unsub9 = onBridgeEvent<UpdateCheckInfo>('update:available', (info) => {
      if (info?.updateAvailable) setUpdateAvailable(info);
    });
    const unsub10 = onBridgeEvent<FileIndexStatus>('files:indexProgress', (st) => {
      if (st) setFileIndex(st);
    });
    const unsub11 = onBridgeEvent<AppInfo[]>('apps:newDetected', (added) => {
      if (Array.isArray(added) && added.length > 0) setNewAppsBanner(added);
    });
    const unsub12 = onBridgeEvent<GoogleDriveIndexStatus>('gdrive:indexProgress', (st) => {
      if (st) setGdriveIndex(st);
    });
    const unsub13 = onBridgeEvent<CurrencyRatesResponse>('currency:ratesUpdated', (res) => {
      if (res) setCurrencyRates(res);
    });
    return () => {
      unsub1();
      unsub2();
      unsub3();
      unsub4();
      unsub5();
      unsub6();
      unsub7();
      unsub8();
      unsub9();
      unsub10();
      unsub11();
      unsub12();
      unsub13();
    };
  }, [refreshData]);

  // Apply theme whenever customThemes or themeId or interfaceSize updates
  useEffect(() => {
    applyThemeToDocument(
      resolveEffectiveThemeId(settings, systemAppearance),
      customThemes,
      settings.interfaceSize ?? 'medium'
    );
  }, [settings, systemAppearance, customThemes]);

  // Compact mode height management
  const isCompact = bootPhase === 'ready' && route === 'root' && settings.compactMode === 'true' && query.trim() === '' && !inlinePrompt;
  const showCompactFavs = isCompact && settings.showFavoritesInCompact !== 'false';

  const recordUse = useCallback((id: string) => {
    callBridge('frecency.record', { itemId: id });
    setFrecency((prev) => {
      const now = Date.now();
      const existing = prev.find((f) => f.itemId === id);
      if (existing) {
        return prev.map((f) => (f.itemId === id
          ? { ...f, count: f.count + 1, lastUsedAt: now, history: [...(f.history ?? []), now].slice(-20) }
          : f));
      }
      return [{ itemId: id, count: 1, lastUsedAt: now, history: [now] }, ...prev];
    });
  }, []);
  recordUseRef.current = recordUse;

  const executeBuiltin = useCallback(
    async (cmd: PersonalCommandDef, inlineArg?: string) => {
      recordUse(cmd.id);
      if (cmd.aiCommand) {
        showToast(await runRootAiCommand(cmd.aiCommand));
        return;
      }
      if (cmd.route) {
        if (cmd.chromeFilter) setChromeFilter(cmd.chromeFilter);
        if (cmd.appControlTab) setAppControlTab(cmd.appControlTab);
        if (cmd.packageSource) setPackageSource(cmd.packageSource);
        setRoute(cmd.route);
        setQuery('');
        setSelectedIndex(0);
        setInlinePrompt(null);
        return;
      }
      if (cmd.topmostAction) {
        const next = await callBridge<boolean>('wm.toggleTopmost');
        await callBridge('window.hide');
        showToast(next ? 'Pinned Always on Top' : 'Unpinned');
        return;
      }
      if (cmd.wmLayout) {
        await callBridge('wm.execute', { layout: cmd.wmLayout });
        return;
      }
      if (cmd.captureAction) {
        if (cmd.captureAction === 'area') await callBridge('capture.area');
        else if (cmd.captureAction === 'ocr') await callBridge('capture.ocrArea');
        else if (cmd.captureAction === 'full') await callBridge('capture.fullScreen');
        else await callBridge('capture.activeWindow');
        return;
      }
      if (cmd.systemAction) {
        if (cmd.hasInlineArg && !inlineArg) {
          setInlinePrompt({
            title: cmd.title,
            placeholder: cmd.inlinePlaceholder || 'Enter argument...',
            onSubmit: async (val) => {
              const res = await callBridge<{ ok: boolean; message: string }>('system.execute', { action: cmd.systemAction, argument: val });
              showToast(res.message);
              setInlinePrompt(null);
              setQuery('');
            },
          });
          setTimeout(() => inlineArgRef.current?.focus(), 20);
          return;
        }
        const res = await callBridge<{ ok: boolean; message: string }>('system.execute', { action: cmd.systemAction, argument: inlineArg ?? cmd.msSettingsUri });
        showToast(res.message);
        return;
      }
      switch (cmd.specialAction) {
        case 'open-notes':
          await callBridge('window.hide');
          await callBridge('window.openNotes');
          break;
        case 'widget-new-note':
          await callBridge('widgets.newNote', { hideLauncher: true });
          break;
        case 'widget-tasks':
          await callBridge('widgets.showTasks', { hideLauncher: true });
          break;
        case 'widget-hide-all': {
          const n = await callBridge<number>('widgets.hideAll');
          showToast(n ? `Hid ${n} widget${n === 1 ? '' : 's'}` : 'No widgets are showing');
          break;
        }
        case 'widget-show-all': {
          const n = await callBridge<number>('widgets.showAll', { hideLauncher: true });
          if (!n) showToast('No widgets yet — try "New Sticky Note Widget"');
          break;
        }
        case 'open-settings':
          await callBridge('window.hide');
          await callBridge('window.openSettings', { tab: 'general' });
          break;
        case 'open-tour':
          setRoute('root');
          setQuery('');
          setSelectedIndex(0);
          setTourOpen(true);
          setTourStep(0);
          break;
        case 'open-themes':
          await callBridge('window.hide');
          await callBridge('window.openSettings', { tab: 'appearance' });
          break;
        case 'confetti':
          setConfettiKey((k) => k + 1);
          showToast('Hooray!');
          break;
        case 'paste-sequential':
          await callBridge('clipboard.pasteSequential');
          break;
        case 'reset-paste-sequence':
          await callBridge('clipboard.resetSequence');
          showToast('Paste sequence reset');
          break;
        case 'pick-color':
          {
            const picked = await callBridge<{ hex: string } | null>('color.pick');
            if (picked) showToast(`Copied ${picked.hex}`);
          }
          break;
        case 'chrome-new-tab':
          await callBridge('chrome.newTab');
          break;
        case 'uuid':
          {
            const id = crypto.randomUUID();
            await callBridge('clipboard.copyText', { text: id });
            showToast(`Copied UUID: ${id}`);
          }
          break;
        case 'password':
          {
            const charset = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_+=';
            const bytes = new Uint32Array(20);
            crypto.getRandomValues(bytes);
            const pw = Array.from(bytes, (b) => charset[b % charset.length]).join('');
            await callBridge('clipboard.copyText', { text: pw });
            showToast('Strong password copied');
          }
          break;
        case 'json-format':
          {
            const rawClip = await callBridge<string>('clipboard.readText');
            if (!rawClip?.trim()) { showToast('Clipboard is empty'); break; }
            try {
              const pretty = JSON.stringify(JSON.parse(rawClip), null, 2);
              await callBridge('clipboard.copyText', { text: pretty });
              showToast('Formatted JSON copied');
            } catch {
              showToast('Clipboard does not contain valid JSON');
            }
          }
          break;
        case 'word-count':
          {
            const rawClip = await callBridge<string>('clipboard.readText');
            const txt = rawClip ?? '';
            const words = txt.trim() ? txt.trim().split(/\s+/).length : 0;
            const lines = txt ? txt.split(/\r?\n/).length : 0;
            showToast(`${words} words · ${txt.length} chars · ${lines} lines`);
          }
          break;
        case 'b64-encode':
        case 'b64-decode':
        case 'url-encode':
        case 'url-decode':
          {
            const runTransform = async (val: string) => {
              try {
                let out = '';
                if (cmd.specialAction === 'b64-encode') out = btoa(unescape(encodeURIComponent(val)));
                else if (cmd.specialAction === 'b64-decode') out = decodeURIComponent(escape(atob(val.trim())));
                else if (cmd.specialAction === 'url-encode') out = encodeURIComponent(val);
                else out = decodeURIComponent(val);
                await callBridge('clipboard.copyText', { text: out });
                showToast(`Copied: ${out.slice(0, 48)}`);
              } catch {
                showToast('Invalid input for conversion');
              }
            };
            if (!inlineArg) {
              setInlinePrompt({
                title: cmd.title,
                placeholder: cmd.inlinePlaceholder || 'Enter text...',
                onSubmit: async (val) => {
                  await runTransform(val);
                  setInlinePrompt(null);
                  setQuery('');
                },
              });
              setTimeout(() => inlineArgRef.current?.focus(), 20);
            } else {
              await runTransform(inlineArg);
            }
          }
          break;
        case 'reload-apps':
          {
            const [a, g] = await Promise.all([
              callBridge<AppInfo[]>('apps.list', { refresh: true }),
              callBridge<AppInfo[]>('games.list'),
            ]);
            setApps(a);
            setGames(g);
            showToast(`Reloaded ${a.length} apps & ${g.length} games`);
          }
          break;
        case 'toggle-compact':
          {
            const next = settings.compactMode === 'true' ? 'false' : 'true';
            setSettings((prev) => ({ ...prev, compactMode: next }));
            await callBridge('settings.set', { key: 'compactMode', value: next });
            showToast(next === 'true' ? 'Compact Mode enabled' : 'Expanded Mode enabled');
          }
          break;
        case 'check-updates':
          {
            showToast('Checking GitHub for updates...');
            const res = await callBridge<UpdateCheckInfo>('update.check');
            if (res?.updateAvailable) {
              setUpdateAvailable(res);
              await callBridge('window.openSettings', { tab: 'about' });
            } else if (res?.error) {
              showToast(`Update check failed: ${res.error}`);
            } else {
              showToast(`nstart77 v${res?.currentVersion ?? '1.2.0'} is up to date`);
            }
          }
          break;
        case 'reindex-files':
          {
            const st = await callBridge<FileIndexStatus>('files.reindex');
            if (st) setFileIndex(st);
            showToast('Indexing Home folder files...');
          }
          break;
        case 'reindex-gdrive':
          {
            const st = await callBridge<GoogleDriveIndexStatus>('gdrive.reindex');
            if (st) setGdriveIndex(st);
            showToast('Indexing Google Drive...');
          }
          break;
        case 'ignore-folder':
          {
            await callBridge('window.hide');
            const picked = await callBridge<string | null>('files.pickFolder', {
              title: 'Select Folder to Ignore from Indexing',
            });
            if (picked) {
              const normPicked = picked.replace(/\//g, '\\').toLowerCase();
              const isGdrive = (gdriveIndex?.detectedDrives ?? []).some((d) => {
                const root = d.rootPath.replace(/\//g, '\\').toLowerCase().replace(/\\+$/, '');
                return normPicked === root || normPicked.startsWith(`${root}\\`);
              });
              if (isGdrive) {
                const res = await callBridge<{ ok: boolean; message: string }>('gdrive.ignoreFolder', { path: picked });
                showToast(res?.message || 'Ignored from Google Drive indexing');
                await callBridge('window.openSettings', { tab: 'google-drive' });
              } else {
                const res = await callBridge<{ ok: boolean; message: string }>('files.ignoreFolder', { path: picked });
                showToast(res?.message || 'Ignored from file indexing');
                await callBridge('window.openSettings', { tab: 'file-search' });
              }
            }
          }
          break;
        case 'manage-ignored-folders':
          await callBridge('window.hide');
          await callBridge('window.openSettings', { tab: 'file-search' });
          break;
        case 'ask-gemini':
          if (!inlineArg) {
            setInlinePrompt({
              title: 'Ask Gemini',
              placeholder: 'Ask Gemini anything...',
              onSubmit: async (val) => {
                setInlinePrompt(null);
                setQuery('');
                const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: val });
                if (res?.message) showToast(res.message);
              },
            });
            setTimeout(() => inlineArgRef.current?.focus(), 20);
            return;
          } else {
            const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: inlineArg });
            if (res?.message) showToast(res.message);
          }
          break;
        case 'gemini-popup':
          {
            const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: '' });
            if (res?.message) showToast(res.message);
          }
          break;
        case 'start-dictation':
          {
            const res = await callBridge<{ ok: boolean; message: string }>('dictation.toggle', { fromLauncher: true });
            if (res && !res.ok && res.message) showToast(res.message);
          }
          break;
        case 'gemini-clipboard':
          {
            const clip = await callBridge<string>('clipboard.readText');
            if (!clip || !clip.trim()) {
              showToast('Clipboard has no text');
              return;
            }
            const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: clip });
            if (res?.message) showToast(res.message);
          }
          break;
        case 'media-play-pause':
          await callBridge('media.control', { action: 'play-pause' });
          showToast('Toggled Media Play / Pause');
          break;
        case 'media-next':
          await callBridge('media.control', { action: 'next' });
          showToast('Next Track');
          break;
        case 'media-prev':
          await callBridge('media.control', { action: 'prev' });
          showToast('Previous Track');
          break;
        case 'toggle-capslock-lang':
          {
            const remaps = parseKeyRemaps(settings.keyRemaps);
            const existing = remaps.find((r) => r.id === 'default-capslock-lang' || (r.trigger?.toLowerCase() === 'capslock' && r.action === 'switch-language'));
            const nextEnabled = !(existing?.enabled ?? false);
            const nextRemaps = existing
              ? remaps.map((r) => (r === existing ? { ...r, enabled: nextEnabled } : r))
              : [{ id: 'default-capslock-lang', trigger: 'CapsLock', action: 'switch-language', target: '', enabled: nextEnabled, description: 'Switch input language (use Shift+CapsLock for real CapsLock)' }, ...remaps];
            const json = JSON.stringify(nextRemaps);
            setSettings((prev) => ({ ...prev, keyRemaps: json, capsLockPrompted: 'true' }));
            await callBridge('settings.set', { key: 'keyRemaps', value: json });
            await callBridge('settings.set', { key: 'capsLockPrompted', value: 'true' });
            showToast(nextEnabled ? 'CapsLock now switches input language (Shift+CapsLock for CapsLock)' : 'CapsLock language switcher disabled');
          }
          break;
        case 'quit':
          await callBridge('app.quit');
          break;
      }
    },
    [gdriveIndex?.detectedDrives, recordUse, showToast, settings.compactMode, settings.keyRemaps]
  );

  const configuredCurrencies = useMemo(
    () => parseCurrenciesSetting(settings.calculatorCurrencies),
    [settings.calculatorCurrencies]
  );

  const evalCalc = useCallback(
    (expr: string) =>
      evaluateCalculator(expr, settings.timeFormat === '12h' ? '12h' : '24h', {
        currencies: configuredCurrencies,
        defaultTarget: settings.defaultCurrency,
        liveRates: currencyRates?.rates,
        ratesUpdatedAt: currencyRates?.updatedAt,
        ratesSource: currencyRates?.source,
      }),
    [settings.timeFormat, configuredCurrencies, settings.defaultCurrency, currencyRates]
  );
  // Smart answers: Hebrew / natural-language phrasing falls back to a normalized calculator query.
  const calcResult = useMemo(
    () => (route === 'root' && !scopeId ? evaluateSmartCalc(query, evalCalc) : null),
    [route, query, evalCalc, scopeId]
  );

  const wslRootDistros = useWslRootDistros(extensionStates['wsl'] !== false);
  const pwRoot = usePasswordRootMatches(route === 'root' ? query : '', extensionStates['passwords'] !== false);
  const { tools: reqTools, install: reqInstall } = useRequiredTools();
  // All-in-one search: SSH hosts, projects, open tasks and Docker containers in root results.
  const rootIndex = useRootIndex({
    ssh: extensionStates['ssh-hosts'] !== false,
    projects: extensionStates['vscode-projects'] !== false,
    tasks: extensionStates['tasks-calendar'] !== false,
    containers: extensionStates['docker-wsl'] !== false,
  });
  // Herdr spaces & agents in root search (lib/herdr.tsx).
  const herdr = useHerdr(settings.herdrEnabled !== 'false');
  // Downloads Stack (companion app): toggle / install / pin from root search (lib/downloadsStack.tsx).
  const downloadsStack = useDownloadsStack();
  // Nova's notification chat: open it and search recent Windows notifications from root (lib/notifChat.tsx).
  const notifItems = useNotifChatItems(notifChatEnabled(settings));
  /** Masked input in the search bar (e.g. master password to unlock a vault from root search). */
  const askSecret = useCallback((title: string, placeholder: string, secret = true) => new Promise<string | null>((resolve) => {
    setInlineArgVal('');
    setInlinePrompt({
      title,
      placeholder,
      secret,
      onSubmit: (val) => {
        setInlinePrompt(null);
        setInlineArgVal('');
        resolve(val || null);
        setTimeout(() => searchRef.current?.focus(), 20);
      },
    });
    setTimeout(() => inlineArgRef.current?.focus(), 20);
  }), []);
  const openPasswords = useCallback((term: string) => {
    setRoute('passwords');
    setQuery(term);
    setSelectedIndex(0);
  }, []);
  const pathProbe = usePathProbe(route === 'root' && !scopeId ? query : '', settingOn(settings, 'searchPathDetect'));
  const rowDetails = useRowDetails(apps, games, frecency, settings.showResultDetails !== 'false');

  const rootItems = useMemo<RootRow[]>(() => {
    if (route !== 'root') return [];
    const q = query.trim();
    const scopeDef = findScope(scopeId);
    const frecMap = new Map(frecency.map((f) => [f.itemId, f]));
    const ovMap = new Map(overrides.map((o) => [o.commandId, o]));

    const all: RootRow[] = [];

    // 1. Personal Commands (filtered by Extension Store install state)
    for (const cmd of PERSONAL_COMMANDS) {
      if (cmd.extensionId && extensionStates[cmd.extensionId] === false) continue;
      const ov = ovMap.get(cmd.id);
      if (ov && !ov.enabled) continue;
      const keywords = [...(cmd.keywords ?? []), cmd.category];
      if (ov?.alias) keywords.push(ov.alias);

      const m = q ? fuzzyMatch(q, cmd.title, keywords) : { score: 0, indices: [] };
      const aliasExact = Boolean(q && ov?.alias && ov.alias.toLowerCase() === q.toLowerCase());
      if (!m && !aliasExact) continue;

      const f = frecMap.get(cmd.id);
      const boost = f ? frecencyBoost(f.count, f.lastUsedAt) : 0;
      const pinBoost = ov?.pinned ? 400 : 0;
      const aliasBoost = aliasExact ? 1200 : 0;

      all.push({
        id: cmd.id,
        title: cmd.title,
        subtitle: cmd.category,
        section: ov?.pinned ? 'Pinned' : f && !q ? 'Suggestions' : q ? 'Results' : cmd.category,
        tag: 'Command',
        alias: ov?.alias,
        hotkey: ov?.hotkey,
        indices: m?.indices,
        score: (m?.score ?? 0) + boost + pinBoost + aliasBoost,
        icon: renderCommandIcon(cmd.icon, cmd.wmLayout),
        primaryLabel: cmd.route ? 'Open Command' : 'Run Command',
        hasInlineArg: cmd.hasInlineArg,
        inlinePlaceholder: cmd.inlinePlaceholder,
        onExecute: (arg) => executeBuiltin(cmd, arg),
        extraActions: [
          {
            id: 'pin',
            title: ov?.pinned ? 'Unpin from Top' : 'Pin to Top',
            shortcut: ['Ctrl', 'P'],
            onSelect: async () => {
              await callBridge('overrides.upsert', {
                commandId: cmd.id,
                alias: ov?.alias ?? null,
                hotkey: ov?.hotkey ?? null,
                enabled: ov?.enabled ?? true,
                pinned: !(ov?.pinned ?? false),
              });
            },
          },
          {
            id: 'shortcut',
            title: 'Configure Alias / Hotkey',
            onSelect: () => callBridge('window.openSettings', { tab: 'shortcuts' }),
          },
        ],
      });
    }

    // 2. Installed Windows Applications
    for (const app of apps) {
      const ov = ovMap.get(app.id);
      if (ov && !ov.enabled) continue;
      const m = q ? fuzzyMatch(q, app.name, [app.source, ov?.alias ?? '']) : { score: 0, indices: [] };
      if (!m) continue;
      const f = frecMap.get(app.id);
      const boost = f ? frecencyBoost(f.count, f.lastUsedAt) : 0;
      all.push({
        id: app.id,
        title: app.name,
        subtitle: app.source === 'uwp' ? 'Windows App' : 'Application',
        section: ov?.pinned ? 'Pinned' : f && !q ? 'Suggestions' : 'Applications',
        tag: 'Application',
        hotkey: ov?.hotkey,
        indices: m.indices,
        score: m.score + boost + (ov?.pinned ? 400 : 0),
        icon: <AppIcon src={app.iconUrl} />,
        primaryLabel: 'Open Application',
        onExecute: async () => {
          recordUse(app.id);
          const ok = await callBridge<boolean>('apps.launch', { path: app.path, arguments: app.arguments, workingDirectory: app.workingDirectory });
          if (!ok) showToast(`Could not launch ${app.name}`);
        },
        extraActions: [
          {
            id: 'pin',
            title: ov?.pinned ? 'Unpin from Top' : 'Pin to Top',
            shortcut: ['Ctrl', 'P'],
            onSelect: async () => {
              await callBridge('overrides.upsert', {
                commandId: app.id,
                alias: ov?.alias ?? null,
                hotkey: ov?.hotkey ?? null,
                enabled: ov?.enabled ?? true,
                pinned: !(ov?.pinned ?? false),
              });
            },
          },
          // Pinnable: exes / shortcuts / Store apps, but not URI launchers such as ms-settings:
          ...(app.path.startsWith('shell:AppsFolder') || !/^[a-z][a-z0-9+.-]+:/i.test(app.path)
            ? [
                {
                  id: 'taskbar-pin',
                  title: taskbarPinned.has(app.id) ? 'Unpin from Taskbar' : 'Pin to Taskbar',
                  icon: taskbarPinned.has(app.id) ? <PinOff size={14} /> : <Pin size={14} />,
                  onSelect: async () => {
                    const unpin = taskbarPinned.has(app.id);
                    try {
                      const res = await callBridge<{ ok: boolean; manual: boolean; pinned: boolean; message: string }>(
                        unpin ? 'apps.taskbarUnpin' : 'apps.taskbarPin',
                        { name: app.name, path: app.path, arguments: app.arguments, workingDirectory: app.workingDirectory },
                      );
                      if (res?.message) showToast(res.message);
                    } catch {
                      showToast(unpin ? `Could not unpin ${app.name}` : `Could not pin ${app.name}`);
                    }
                    refreshTaskbarPins();
                  },
                },
              ]
            : []),
          ...(app.source === 'uwp'
            ? [
                {
                  id: 'copy-path',
                  title: 'Copy App ID',
                  shortcut: ['Ctrl', 'C'],
                  onSelect: async () => {
                    await callBridge('clipboard.copyText', { text: app.path });
                    showToast('App ID Copied');
                  },
                },
                {
                  id: 'uninstall',
                  title: 'Uninstall Application',
                  danger: true,
                  icon: <Trash2 size={14} />,
                  onSelect: async () => {
                    const res = await callBridge<{ ok: boolean; message: string }>('apps.uninstall', { name: app.name, path: app.path, source: app.source });
                    if (res?.message) showToast(res.message);
                  },
                },
              ]
            : [
                {
                  id: 'admin',
                  title: 'Run as Administrator',
                  shortcut: ['Ctrl', 'Shift', '↵'],
                  onSelect: () => callBridge('apps.launch', { path: app.path, arguments: app.arguments, asAdmin: true }),
                },
                {
                  id: 'reveal',
                  title: 'Reveal in Explorer',
                  onSelect: () => callBridge('files.reveal', { path: app.path }),
                },
                {
                  id: 'copy-path',
                  title: 'Copy Path',
                  shortcut: ['Ctrl', 'C'],
                  onSelect: async () => {
                    await callBridge('clipboard.copyText', { text: app.path });
                    showToast('Path Copied');
                  },
                },
                ...(app.source !== 'system'
                  ? [
                      {
                        id: 'uninstall',
                        title: 'Uninstall Application',
                        danger: true,
                        icon: <Trash2 size={14} />,
                        onSelect: async () => {
                          const res = await callBridge<{ ok: boolean; message: string }>('apps.uninstall', { name: app.name, path: app.path, source: app.source });
                          if (res?.message) showToast(res.message);
                        },
                      },
                    ]
                  : []),
              ]),
        ],
      });
    }

    // 2b. Discovered Games (Steam / Epic)
    if (extensionStates['games'] !== false) {
      for (const game of games) {
        const ov = ovMap.get(game.id);
        if (ov && !ov.enabled) continue;
        const m = q ? fuzzyMatch(q, game.name, ['game', 'steam', 'epic', ov?.alias ?? '']) : { score: 0, indices: [] };
        const aliasExact = Boolean(q && ov?.alias && ov.alias.toLowerCase() === q.toLowerCase());
        if (!m && !aliasExact) continue;
        const f = frecMap.get(game.id);
        if (!q && !f && !ov?.pinned) continue;
        const boost = f ? frecencyBoost(f.count, f.lastUsedAt) : 0;
        all.push({
          id: game.id,
          title: game.name,
          subtitle: 'Game',
          section: ov?.pinned ? 'Pinned' : f && !q ? 'Suggestions' : 'Games',
          tag: 'Game',
          alias: ov?.alias,
          hotkey: ov?.hotkey,
          indices: m?.indices,
          score: (m?.score ?? 0) + boost + (ov?.pinned ? 400 : 0) + (aliasExact ? 1200 : 0),
          icon: game.iconUrl ? <AppIcon src={game.iconUrl} /> : <Gamepad2 size={15} style={{ color: 'var(--green)' }} />,
          primaryLabel: 'Launch Game',
          onExecute: async () => {
            recordUse(game.id);
            const ok = await callBridge<boolean>('apps.launch', { path: game.path });
            if (!ok) showToast(`Could not launch ${game.name}`);
          },
          extraActions: [
            {
              id: 'pin',
              title: ov?.pinned ? 'Unpin from Top' : 'Pin to Top',
              shortcut: ['Ctrl', 'P'],
              onSelect: async () => {
                await callBridge('overrides.upsert', {
                  commandId: game.id,
                  alias: ov?.alias ?? null,
                  hotkey: ov?.hotkey ?? null,
                  enabled: ov?.enabled ?? true,
                  pinned: !(ov?.pinned ?? false),
                });
              },
            },
          ],
        });
      }
    }

    // Rows normally reachable only via search. With an empty query they go into `pool`,
    // used solely to resolve Suggested/Recent ids (dropped if no usage history).
    const pool: RootRow[] = [];
    const sink = q || scopeDef ? all : pool;
    const buildPool = !q && frecency.length > 0;

    // 3. Quicklinks (only when searching or pinned)
    if (q || buildPool || scopeDef) {
      for (const ql of quicklinks) {
        const m = fuzzyMatch(q, ql.name, [ql.link, 'quicklink']);
        if (!m) continue;
        sink.push({
          id: `ql:${ql.id}`,
          title: ql.name,
          subtitle: ql.link,
          section: 'Quicklinks',
          tag: 'Quicklink',
          indices: m.indices,
          score: m.score + 30,
          icon: <Link2 size={15} style={{ color: 'var(--blue)' }} />,
          primaryLabel: 'Open Quicklink',
          hasInlineArg: ql.link.includes('{query}'),
          inlinePlaceholder: 'Search query...',
          onExecute: (arg) => {
            if (ql.link.includes('{query}') && !arg) {
              setInlinePrompt({
                title: ql.name,
                placeholder: 'Enter query...',
                onSubmit: (val) => {
                  const url = ql.link.replace('{query}', encodeURIComponent(val));
                  callBridge('quicklinks.open', { url, openWith: ql.openWith });
                  setInlinePrompt(null);
                  setQuery('');
                },
              });
              setTimeout(() => inlineArgRef.current?.focus(), 20);
              return;
            }
            const url = arg ? ql.link.replace('{query}', encodeURIComponent(arg)) : ql.link;
            callBridge('quicklinks.open', { url, openWith: ql.openWith });
          },
        });
      }

      // 3b. WSL distros ("ubuntu" -> "Open Ubuntu (WSL)")
      sink.push(...buildWslRootRows(q || 'wsl', wslRootDistros, showToast));

      // 3c. Password vault matches (when unlocked) and "Install <tool>" suggestions
      if (q && extensionStates['passwords'] !== false) sink.push(...buildPasswordRootRows(pwRoot, showToast, openPasswords, q, askSecret));
      if (q) sink.push(...buildToolRootRows(q, reqTools, reqInstall, showToast));
      sink.push(...buildIndexRootRows(q, rootIndex, showToast, !q));
      sink.push(...buildHerdrRootRows(q, herdr, { settings, showToast, askText: (t, p) => askSecret(t, p, false) }));
      sink.push(...buildDownloadsStackRootRows(q, downloadsStack, { settings, showToast }));
      sink.push(...buildNotifChatRootRows(q, notifItems, { settings, showToast }));

      // 4. Snippets in Root Search
      for (const sn of snippets) {
        const m = fuzzyMatch(q, sn.name, [sn.keyword, sn.category]);
        if (!m) continue;
        sink.push({
          id: `sn:${sn.id}`,
          title: sn.name,
          subtitle: sn.keyword || sn.content.slice(0, 60),
          section: 'Snippets',
          tag: sn.keyword || 'Snippet',
          indices: m.indices,
          score: m.score,
          icon: <Scissors size={15} style={{ color: 'var(--orange)' }} />,
          primaryLabel: 'Paste Snippet',
          onExecute: async () => {
            const resolved = await callBridge<string>('snippets.resolve', { content: sn.content });
            await callBridge('clipboard.pasteText', { text: resolved });
          },
        });
      }

      // 5. Script Commands in Root Search
      for (const sc of scripts) {
        const m = fuzzyMatch(q, sc.title, [sc.packageName, 'script']);
        if (!m) continue;
        sink.push({
          id: sc.id,
          title: sc.title,
          subtitle: sc.description || sc.path,
          section: 'Script Commands',
          tag: sc.extension,
          indices: m.indices,
          score: m.score,
          icon: <Terminal size={15} />,
          primaryLabel: 'Open Script',
          onExecute: () => {
            setRoute('scripts');
            setQuery(sc.title);
          },
        });
      }

      // 5b. Floating Notes in Root Search
      for (const n of notes) {
        const m = fuzzyMatch(q, n.title || 'Untitled Note', [n.content.slice(0, 120), 'note']);
        if (!m) continue;
        sink.push({
          id: `note:${n.id}`,
          title: n.title || 'Untitled Note',
          subtitle: n.content.replace(/\s+/g, ' ').slice(0, 64) || 'Empty note',
          section: 'Notes',
          tag: 'Note',
          indices: m.indices,
          score: m.score + (n.pinned ? 150 : 10),
          icon: <StickyNote size={15} style={{ color: 'var(--red)' }} />,
          primaryLabel: 'Open Note',
          onExecute: async () => {
            await callBridge('window.hide');
            await callBridge('window.openNotes', { noteId: n.id });
          },
        });
      }
    }

    // 6. Local Custom Extensions (from %LOCALAPPDATA%\nstart77\extensions)
    for (const ext of localExtensions) {
      if (extensionStates[ext.id] === false) continue;
      for (const c of ext.commands) {
        const m = q ? fuzzyMatch(q, c.title, [ext.name, ext.category, c.subtitle, ...(c.keywords ?? [])]) : { score: 0, indices: [] };
        if (!m) continue;
        const runPlugin = async (argVal: string) => {
          if (c.mode === 'output' || c.mode === 'list') {
            setActivePlugin({ extension: ext, command: c, argument: argVal });
            setRoute('plugin-runner');
            setQuery('');
            setSelectedIndex(0);
            return;
          }
          const res = await callBridge<ScriptRunResult>('extensions.runCustom', { folderPath: ext.folderPath, command: c, argument: argVal });
          const text = (res.stdout || res.stderr || 'Done').trim();
          if (c.mode === 'copy' && res.stdout?.trim()) {
            await callBridge('clipboard.copyText', { text: res.stdout.trim() });
            showToast(`Copied: ${res.stdout.trim().slice(0, 48)}`);
          } else {
            showToast(text.split('\n')[0] || 'Done');
          }
        };
        all.push({
          id: `ext:${ext.id}:${c.id}`,
          title: c.title,
          subtitle: c.subtitle || ext.name,
          section: q ? 'Results' : ext.name,
          tag: c.mode === 'list' ? 'Plugin List' : 'Extension',
          indices: m.indices,
          score: m.score + 20,
          icon: <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg, #10B981, #047857)' }}><Terminal size={12} /></span>,
          primaryLabel: c.mode === 'list' ? 'Open Plugin List' : c.mode === 'output' ? 'Run & View Output' : 'Run Extension Command',
          hasInlineArg: Boolean(c.placeholder),
          inlinePlaceholder: c.placeholder,
          onExecute: async (arg) => {
            if (c.placeholder && arg === undefined) {
              setInlinePrompt({
                title: c.title,
                placeholder: c.placeholder,
                onSubmit: async (val) => {
                  setInlinePrompt(null);
                  setQuery('');
                  await runPlugin(val);
                },
              });
              setTimeout(() => inlineArgRef.current?.focus(), 20);
              return;
            }
            await runPlugin(arg ?? '');
          },
        });
      }
    }

    // Sort: Pinned -> Suggestions -> Score -> Alphabetical
    all.sort((a, b) => {
      if (a.section === 'Pinned' && b.section !== 'Pinned') return -1;
      if (b.section === 'Pinned' && a.section !== 'Pinned') return 1;
      if (!q) {
        if (a.section === 'Suggestions' && b.section !== 'Suggestions') return -1;
        if (b.section === 'Suggestions' && a.section !== 'Suggestions') return 1;
      }
      if (b.score !== a.score) return b.score - a.score;
      return a.title.localeCompare(b.title);
    });

    // Empty query: usage-based "Suggested" (time-of-day aware) and "Recent" sections
    let ordered = all;
    if (!q && frecency.length > 0) {
      const byId = new Map<string, RootRow>();
      for (const r of pool) byId.set(r.id, r);
      for (const r of all) byId.set(r.id, r);
      const pinned = all.filter((r) => r.section === 'Pinned');
      const taken = new Set(pinned.map((r) => r.id));
      const suggested: RootRow[] = [];
      for (const pick of rankSuggestions(frecency)) {
        if (suggested.length >= SUGGESTED_MAX) break;
        const r = byId.get(pick.id);
        if (!r || taken.has(r.id)) continue;
        taken.add(r.id);
        suggested.push({ ...r, section: 'Suggested', hint: pick.hint, indices: undefined });
      }
      const recent: RootRow[] = [];
      const now = Date.now();
      for (const f of recentUses(frecency)) {
        if (recent.length >= RECENT_MAX) break;
        const r = byId.get(f.itemId);
        if (!r || taken.has(r.id)) continue;
        taken.add(r.id);
        recent.push({ ...r, section: 'Recent', hint: formatUsedAgo(f.lastUsedAt, now), indices: undefined });
      }
      // Former frecency "Suggestions" rows not picked above go back to their natural section
      const naturalSection = (r: RootRow) =>
        r.tag === 'Application' ? 'Applications' : r.tag === 'Game' ? 'Games' : r.subtitle || 'Commands';
      const rest = all
        .filter((r) => r.section !== 'Pinned' && !taken.has(r.id))
        .map((r) => (r.section === 'Suggestions' ? { ...r, section: naturalSection(r) } : r));
      // Compact mode shows the top of the list as a strip, so lead with suggestions there
      ordered = settings.compactMode === 'true'
        ? [...suggested, ...recent, ...pinned, ...rest]
        : [...pinned, ...suggested, ...recent, ...rest];
    }

    if (scopeDef?.match) ordered = ordered.filter(scopeDef.match);
    const trimmed = ordered.slice(0, q || scopeDef ? 45 : 35);
    if (scopeDef && q && trimmed.length === 0) {
      trimmed.push({
        id: 'scope:everywhere',
        title: `Search everywhere for “${q}”`,
        subtitle: `No ${scopeDef.label.toLowerCase()} match — remove the ${scopeDef.label} filter`,
        section: 'Suggestions',
        tag: 'Search',
        score: 0,
        icon: <Search size={15} />,
        primaryLabel: 'Search Everywhere',
        onExecute: () => setScopeId(null),
      });
    }

    // Raycast-style "Use <query> with..." fallback actions when typing
    if (q && !scopeDef) {
      // Instant Shell Runner: prefix with ">" (e.g. "> ipconfig", "> git status")
      if (q.startsWith('>') && q.slice(1).trim().length > 0) {
        const shellCmd = q.slice(1).trim();
        trimmed.unshift({
          id: 'instant:shell',
          title: `Run PowerShell: ${shellCmd}`,
          subtitle: 'Execute command and view output in nstart77',
          section: 'Suggestions',
          tag: 'PowerShell',
          score: 3000,
          icon: renderCommandIcon('terminal'),
          primaryLabel: 'Run Command',
          onExecute: () => {
            setActivePlugin({
              extension: { id: 'quick-shell', name: 'Quick Shell', description: '', author: 'System', category: 'Developer', icon: 'terminal', folderPath: '', commands: [] },
              command: { id: 'run', title: shellCmd, subtitle: 'PowerShell', kind: 'shell', mode: 'output', command: shellCmd },
              argument: '',
            });
            setRoute('plugin-runner');
            setQuery('');
            setSelectedIndex(0);
          },
          extraActions: [
            {
              id: 'shell-copy',
              title: 'Run & Copy Output to Clipboard',
              shortcut: ['Ctrl', 'Enter'],
              onSelect: async () => {
                const res = await callBridge<ScriptRunResult>('shell.run', { command: shellCmd });
                const out = (res.stdout || res.stderr || '').trim();
                if (out) {
                  await callBridge('clipboard.copyText', { text: out });
                  showToast(`Copied: ${out.split('\n')[0].slice(0, 48)}`);
                } else {
                  showToast(`Exit code ${res.exitCode}`);
                }
              },
            },
          ],
        });
      }

      // Instant Quick Timer: e.g. "timer 5m tea" or "timer 90s"
      const timerPrefix = q.match(/^timer\s+(.+)$/i);
      const parsedTimer = timerPrefix ? parseTimerExpression(timerPrefix[1]) : null;
      if (parsedTimer) {
        trimmed.unshift({
          id: 'instant:timer',
          title: `Start Timer: ${parsedTimer.label} (${formatTimerClock(parsedTimer.seconds)})`,
          subtitle: 'Runs in background with chime notification',
          section: 'Suggestions',
          tag: 'Timer',
          score: 2800,
          icon: renderCommandIcon('timer'),
          primaryLabel: 'Start Timer',
          onExecute: () => {
            startQuickTimer(parsedTimer.seconds, parsedTimer.label);
            setQuery('');
          },
        });
      }

      const pwPrefix = q.match(/^(?:pw|pass|password)\s+(.+)$/i);
      if (pwPrefix && extensionStates['passwords'] !== false) {
        const term = pwPrefix[1].trim();
        trimmed.unshift({
          id: 'instant:passwords',
          title: `Search Passwords for "${term}"`,
          subtitle: 'Bitwarden & KeePass',
          section: 'Suggestions',
          tag: 'Passwords',
          score: 2500,
          icon: renderCommandIcon('password'),
          primaryLabel: 'Search Passwords',
          onExecute: () => {
            setRoute('passwords');
            setQuery(term);
            setSelectedIndex(0);
          },
        });
      }
      // Tasks & calendar events: "task buy milk tomorrow", "event lunch with Dana fri 13:00"
      insertProductivityRows<RootRow>(trimmed, buildProductivityRows(q, {
        showToast,
        resetQuery: () => setQuery(''),
        openTasks: () => { setQuery(''); setRoute('tasks'); setSelectedIndex(0); },
      }), q);

      const noLocalMatch = trimmed.length === 0;
      const useSection = `Use "${q}" with...`;
      if (extensionStates['package-manager'] !== false) {
        const pkgFallback: RootRow = {
          id: 'fallback:packages',
          title: `Install "${q}" via Winget / Chocolatey`,
          subtitle: noLocalMatch ? 'Not installed locally — search & install with Winget or Chocolatey' : 'Package Manager',
          section: noLocalMatch ? 'Suggestions' : useSection,
          tag: 'Install Software',
          score: noLocalMatch ? 1500 : -9,
          icon: renderCommandIcon('package'),
          primaryLabel: 'Search Packages',
          onExecute: () => {
            setPackageSource('all');
            setRoute('packages');
            setSelectedIndex(0);
          },
        };
        if (noLocalMatch) trimmed.unshift(pkgFallback);
        else trimmed.push(pkgFallback);
      }
      if (settings.showGeminiInRoot !== 'false') {
        const gPrefix = q.match(/^(?:g|gemini)\s+(.+)$/i);
        const geminiPrompt = gPrefix ? gPrefix[1].trim() : q;
        const geminiRow: RootRow = {
          id: 'fallback:gemini',
          title: `Ask Gemini "${geminiPrompt}"`,
          subtitle: 'Gemini Desktop Popup',
          section: gPrefix ? 'Suggestions' : useSection,
          tag: 'Gemini Popup',
          score: gPrefix ? 2100 : -8,
          icon: renderCommandIcon('gemini'),
          primaryLabel: 'Ask Gemini',
          onExecute: async () => {
            const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: geminiPrompt });
            if (res?.message) showToast(res.message);
          },
          extraActions: [
            {
              id: 'gemini-paste-only',
              title: 'Paste into Gemini Popup Without Sending',
              shortcut: ['Ctrl', 'Enter'],
              onSelect: async () => {
                const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt: geminiPrompt, autoSubmit: false });
                if (res?.message) showToast(res.message);
              },
            },
            {
              id: 'gemini-web',
              title: 'Open Gemini in Browser',
              shortcut: ['Ctrl', 'O'],
              onSelect: () => callBridge('quicklinks.open', { url: 'https://gemini.google.com/app' }),
            },
          ],
        };
        if (gPrefix) trimmed.unshift(geminiRow);
        else trimmed.push(geminiRow);
      }
      const aiChats: { id: string; name: string; icon: string; prefix: RegExp; url: (p: string) => string; home: string }[] = [
        { id: 'chatgpt', name: 'ChatGPT', icon: 'chatgpt', prefix: /^(?:gpt|chatgpt)\s+(.+)$/i, url: (p) => `https://chatgpt.com/?q=${encodeURIComponent(p)}`, home: 'https://chatgpt.com/' },
        { id: 'claude', name: 'Claude', icon: 'claude', prefix: /^(?:cl|claude)\s+(.+)$/i, url: (p) => `https://claude.ai/new?q=${encodeURIComponent(p)}`, home: 'https://claude.ai/new' },
      ];
      for (const ai of aiChats) {
        const m = q.match(ai.prefix);
        const prompt = m ? m[1].trim() : q;
        const row: RootRow = {
          id: `fallback:${ai.id}`,
          title: `Ask ${ai.name} "${prompt}"`,
          subtitle: `${ai.name} in browser`,
          section: m ? 'Suggestions' : useSection,
          tag: ai.name,
          score: m ? 2100 : -8,
          icon: renderCommandIcon(ai.icon),
          primaryLabel: `Ask ${ai.name}`,
          onExecute: () => callBridge('quicklinks.open', { url: ai.url(prompt) }),
          extraActions: [
            {
              id: `${ai.id}-home`,
              title: `Open ${ai.name}`,
              shortcut: ['Ctrl', 'O'],
              onSelect: () => callBridge('quicklinks.open', { url: ai.home }),
            },
          ],
        };
        if (m) trimmed.unshift(row);
        else trimmed.push(row);
      }
      if (extensionStates['ai-commands'] !== false) trimmed.push(...buildAiRootRows(q, settings, useSection, renderCommandIcon('sparkles'), showToast));
      if (extensionStates['passwords'] !== false) trimmed.push(buildPasswordFallbackRow(q, useSection, pwRoot.unlocked, reqTools['bitwarden-cli']?.installed, openPasswords));
      trimmed.push(
        {
          id: 'fallback:files',
          title: 'Search Files',
          subtitle: 'File Search',
          section: useSection,
          tag: 'Command',
          score: -10,
          icon: renderCommandIcon('folder-search'),
          primaryLabel: 'Search Files',
          onExecute: () => {
            setRoute('files');
            setSelectedIndex(0);
          },
        },
        {
          id: 'fallback:define',
          title: 'Define Word',
          subtitle: 'Dictionary',
          section: useSection,
          tag: 'Command',
          score: -11,
          icon: renderCommandIcon('book-open'),
          primaryLabel: 'Define Word',
          onExecute: () => {
            setRoute('dictionary');
            setSelectedIndex(0);
          },
        },
        {
          id: 'fallback:google',
          title: 'Search Google',
          subtitle: 'Web Searches',
          section: useSection,
          tag: 'Quicklink',
          score: -12,
          icon: <span className="ray-cmd-badge" style={{ background: '#ffffff', color: '#4285F4' }}><Globe size={12} /></span>,
          primaryLabel: 'Search Google',
          onExecute: () => callBridge('quicklinks.open', { url: `https://www.google.com/search?q=${encodeURIComponent(q)}` }),
        },
        {
          id: 'fallback:ddg',
          title: 'Search DuckDuckGo',
          subtitle: 'Web Searches',
          section: useSection,
          tag: 'Quicklink',
          score: -13,
          icon: <span className="ray-cmd-badge" style={{ background: '#DE5833' }}><Search size={12} /></span>,
          primaryLabel: 'Search DuckDuckGo',
          onExecute: () => callBridge('quicklinks.open', { url: `https://duckduckgo.com/?q=${encodeURIComponent(q)}` }),
        }
      );
      if (/^https?:\/\/|^[\w-]+\.(com|org|net|io|dev|ai)\b/i.test(q)) {
        const fullUrl = q.startsWith('http') ? q : `https://${q}`;
        trimmed.unshift({
          id: 'fallback:url',
          title: `Open ${fullUrl}`,
          subtitle: 'Open URL in default browser',
          section: 'Suggestions',
          tag: 'URL',
          score: 2000,
          icon: <ExternalLink size={15} style={{ color: 'var(--green)' }} />,
          primaryLabel: 'Open URL',
          onExecute: () => callBridge('quicklinks.open', { url: fullUrl }),
        });
      }

      // Search-bar extras: !bangs, colour preview, path open (top) and extra web fallbacks
      const sbCtx = { settings, showToast, setQueryText: setQuery, pathProbe, useSection };
      trimmed.push(...buildSearchBarFallbackRows(q, sbCtx));
      trimmed.unshift(...buildSearchBarTopRows(query, sbCtx));
    }

    if (q) {
      const fallbackOrder = [...searchBarFallbackLead(settings), 'fallback:google', 'fallback:gemini', 'fallback:chatgpt', 'fallback:claude', 'fallback:ai-clipboard', 'fallback:passwords', 'fallback:packages', 'fallback:files', 'fallback:define', 'fallback:ddg'];
      const rank = (r: RootRow) => { const i = fallbackOrder.indexOf(r.id); return i < 0 ? fallbackOrder.length : i; };
      const useSection = `Use "${q}" with...`;
      const fallbacks = trimmed.filter((r) => r.section === useSection).sort((a, b) => rank(a) - rank(b));
      const rest = trimmed.filter((r) => r.section !== useSection);
      trimmed.splice(0, trimmed.length, ...rest, ...fallbacks);
    }

    return trimmed;
  }, [route, query, frecency, overrides, extensionStates, localExtensions, apps, taskbarPinned, games, quicklinks, snippets, scripts, notes, settings, scopeId, pathProbe, launcherVisible, executeBuiltin, recordUse, showToast, wslRootDistros, pwRoot, reqTools, reqInstall, openPasswords, askSecret, rootIndex, herdr, downloadsStack, notifItems]);

  // Smart answers (weather, time, dates, AI CLI questions) — see lib/smartAnswers.tsx
  const smart = useSmartAnswers({
    query: route === 'root' && !scopeId ? query : '',
    settings,
    calcActive: Boolean(calcResult),
    baseRows: rootItems,
    evalCalc,
    showToast,
  });

  // Group root rows FIRST and derive flatRootRows in exact visual top-to-bottom order
  const { groupedRoot, flatRootRows } = useMemo(() => {
    const groups: { section: string; items: { row: RootRow; flatIdx: number }[] }[] = [];
    for (const row of [...smart.topRows, ...rootItems, ...smart.bottomRows] as RootRow[]) {
      let grp = groups.find((g) => g.section === row.section);
      if (!grp) {
        grp = { section: row.section, items: [] };
        groups.push(grp);
      }
      grp.items.push({ row, flatIdx: 0 });
    }
    const flat: RootRow[] = [];
    let idx = calcResult ? 1 : 0;
    for (const grp of groups) {
      for (const item of grp.items) {
        item.flatIdx = idx++;
        flat.push(item.row);
      }
    }
    return { groupedRoot: groups, flatRootRows: flat };
  }, [rootItems, calcResult, smart.topRows, smart.bottomRows]);

  // Offset index 0 for calculator card when present
  const totalRootCount = flatRootRows.length + (calcResult ? 1 : 0);

  // Compact mode: instead of collapsing to just the bar, show the top usage suggestions as a short strip.
  // They lead flatRootRows in compact mode, so selectedIndex / Enter / Ctrl+N keep working unchanged.
  const compactSuggestRows = useMemo<RootRow[]>(() => {
    if (!isCompact || settings.compactSuggestions === 'false' || calcResult) return [];
    const out: RootRow[] = [];
    for (const r of flatRootRows) {
      if (out.length >= COMPACT_SUGGESTIONS_MAX || (r.section !== 'Suggested' && r.section !== 'Recent')) break;
      out.push(r);
    }
    return out;
  }, [isCompact, settings.compactSuggestions, calcResult, flatRootRows]);
  /** Keyboard navigation bound: in compact mode only the visible strip is navigable. */
  const navRootCount = isCompact ? compactSuggestRows.length : totalRootCount;
  useEffect(() => {
    const m = LAUNCHER_METRICS;
    const d = settings.uiDensity === 'comfortable' ? m.comfortable : m.compact;
    const strip = compactSuggestRows.length ? compactSuggestRows.length * d.stripRow + m.stripChrome : 0;
    const compactHeight = m.shellBorder + d.header + strip + (showCompactFavs ? m.favsDock : 0);
    callBridge('window.setHeight', { height: isCompact ? compactHeight : m.expandedHeight });
  }, [isCompact, showCompactFavs, compactSuggestRows.length, settings.uiDensity]);
  useEffect(() => {
    if (route === 'root' && totalRootCount > 0 && selectedIndex >= totalRootCount) setSelectedIndex(totalRootCount - 1);
  }, [route, totalRootCount, selectedIndex]);

  useEffect(() => {
    setSelectedIndex(0);
  }, [query, route]);

  useEffect(() => {
    if (route !== 'root' || isHoverSelection()) return;
    const el = rowRefs.current[selectedIndex];
    // First row: also reveal the section title / smart panel above it
    if (selectedIndex === 0) el?.closest('.ray-scroll')?.scrollTo({ top: 0 });
    else el?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const currentRootRow = useMemo(() => {
    if (route !== 'root') return null;
    if (calcResult && selectedIndex === 0) return null;
    const idx = calcResult ? selectedIndex - 1 : selectedIndex;
    return flatRootRows[idx] ?? null;
  }, [route, calcResult, selectedIndex, flatRootRows]);

  const activeActions = useMemo<ActionItem[]>(() => {
    if (route !== 'root') return subviewActions;
    if (calcResult && selectedIndex === 0) {
      const calcActs: ActionItem[] = [
        {
          id: 'calc-copy',
          title: `Copy Answer (${calcResult.answer})`,
          shortcut: ['↵'],
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: calcResult.copyValue });
            await callBridge('calc.addHistory', { expression: calcResult.expression, result: calcResult.answer, kind: calcResult.kind });
            showToast(`Copied ${calcResult.answer}`);
          },
        },
        {
          id: 'calc-paste',
          title: 'Paste Answer to Active App',
          shortcut: ['Ctrl', 'Shift', '↵'],
          onSelect: () => callBridge('clipboard.pasteText', { text: calcResult.copyValue }),
        },
      ];
      if (calcResult.kind === 'Currency') {
        calcActs.push(
          {
            id: 'calc-refresh-rates',
            title: 'Refresh Exchange Rates',
            shortcut: ['Ctrl', 'R'],
            onSelect: async () => {
              const res = await callBridge<CurrencyRatesResponse>('calc.currencyRates', { force: true });
              if (res) setCurrencyRates(res);
              showToast(res?.source === 'live' ? 'Live exchange rates updated' : 'Using offline/cached rates');
            },
          },
          {
            id: 'calc-manage-currencies',
            title: 'Manage Currencies in Settings...',
            onSelect: () => {
              callBridge('window.hide');
              callBridge('window.openSettings', { tab: 'calculator' });
            },
          }
        );
      }
      return calcActs;
    }
    if (!currentRootRow) return [];
    return [
      {
        id: 'primary',
        title: currentRootRow.primaryLabel,
        shortcut: ['↵'],
        onSelect: () => runRow(currentRootRow),
      },
      ...(currentRootRow.extraActions ?? []),
    ];
  }, [route, subviewActions, calcResult, selectedIndex, currentRootRow, showToast, runRow]);

  const searchBar = useSearchBarController({
    route, query, setQuery, setRoute, scopeId, setScopeId, selectedIndex, setSelectedIndex,
    navCount: navRootCount, currentRow: currentRootRow, inlinePromptOpen: Boolean(inlinePrompt),
    launcherVisible, settings, searchRef,
  });
  recordHistoryRef.current = searchBar.recordHistory;

  const handleGlobalKeyDown = (e: KeyboardEvent) => {
    if (actionPanelOpen) return;
    if (searchBar.handleKeyDown(e)) return;

    if (e.ctrlKey && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      if (activeActions.length > 0) setActionPanelOpen(true);
      return;
    }
    if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key >= '1' && e.key <= '9' && !inlinePrompt) {
      e.preventDefault();
      const idx = parseInt(e.key, 10) - 1;
      if (route === 'root') {
        if (calcResult && idx === 0) {
          callBridge('clipboard.copyText', { text: calcResult.copyValue });
          callBridge('calc.addHistory', { expression: calcResult.expression, result: calcResult.answer, kind: calcResult.kind });
          showToast(`Copied ${calcResult.answer}`);
        } else {
          const rowIdx = calcResult ? idx - 1 : idx;
          const targetRow = flatRootRows[rowIdx];
          if (targetRow) {
            setSelectedIndex(idx);
            runRow(targetRow);
          }
        }
      } else {
        setSelectedIndex(idx);
      }
      return;
    }
    if (e.ctrlKey && e.key === ',') {
      e.preventDefault();
      callBridge('window.hide');
      callBridge('window.openSettings', { tab: 'general' });
      return;
    }

    if (e.key === 'Escape') {
      e.preventDefault();
      if (inlinePrompt) {
        setInlinePrompt(null);
        setInlineArgVal('');
        searchRef.current?.focus();
      } else if (route !== 'root') {
        setRoute('root');
        setQuery('');
        setSelectedIndex(0);
        searchRef.current?.focus();
      } else if (query) {
        setQuery('');
      } else {
        callBridge('window.hide');
      }
      return;
    }

    if (e.key === 'Backspace' && route !== 'root' && query === '' && document.activeElement === searchRef.current) {
      e.preventDefault();
      setRoute('root');
      setSelectedIndex(0);
      return;
    }

    if (route === 'emoji') {
      if (e.key === 'ArrowRight') { e.preventDefault(); setSelectedIndex((i) => i + 1); return; }
      if (e.key === 'ArrowLeft') { e.preventDefault(); setSelectedIndex((i) => Math.max(0, i - 1)); return; }
      if (e.key === 'ArrowDown') { e.preventDefault(); setSelectedIndex((i) => i + 8); return; }
      if (e.key === 'ArrowUp') { e.preventDefault(); setSelectedIndex((i) => Math.max(0, i - 8)); return; }
    }

    if (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === 'c') {
      e.preventDefault();
      setConfettiKey((k) => k + 1);
      showToast('Hooray!');
      return;
    }

    if (e.key === 'PageDown') {
      e.preventDefault();
      if (route === 'root') setSelectedIndex((i) => (navRootCount ? Math.min(navRootCount - 1, i + 5) : 0));
      else setSelectedIndex((i) => i + 5);
      return;
    }
    if (e.key === 'PageUp') {
      e.preventDefault();
      setSelectedIndex((i) => Math.max(0, i - 5));
      return;
    }

    // Dispatch Action Panel keyboard shortcuts (e.g. Ctrl+Enter, Ctrl+Shift+Enter, Ctrl+P, Ctrl+C, Ctrl+X, Ctrl+O, Ctrl+I, Ctrl+R, Ctrl+W, Ctrl+S, Ctrl+T)
    if (!inlinePrompt && (e.ctrlKey || e.altKey)) {
      const matched = activeActions.find((act, idx) => idx > 0 && matchesActionShortcut(e, act.shortcut));
      if (matched) {
        const ae = document.activeElement as HTMLInputElement | HTMLTextAreaElement | null;
        const hasTextSel = ae && (ae.tagName === 'INPUT' || ae.tagName === 'TEXTAREA') && ae.selectionStart !== ae.selectionEnd;
        const keyLow = e.key.toLowerCase();
        if (!((keyLow === 'c' || keyLow === 'x') && hasTextSel)) {
          e.preventDefault();
          matched.onSelect();
          return;
        }
      }
    }

    if (e.key === 'ArrowDown') {
      e.preventDefault();
      if (route === 'root') setSelectedIndex((i) => (navRootCount ? (i + 1) % navRootCount : 0));
      else setSelectedIndex((i) => i + 1);
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (route === 'root') setSelectedIndex((i) => (navRootCount ? (i - 1 + navRootCount) % navRootCount : 0));
      else setSelectedIndex((i) => Math.max(0, i - 1));
    } else if (e.key === 'Tab' && route === 'root' && (currentRootRow?.onTab || currentRootRow?.hasInlineArg) && !inlinePrompt) {
      e.preventDefault();
      if (currentRootRow.onTab) currentRootRow.onTab();
      else currentRootRow.onExecute();
    } else if (e.key === 'Enter' && !inlinePrompt) {
      const tag = document.activeElement?.tagName;
      if (tag === 'TEXTAREA' || tag === 'INPUT' && document.activeElement !== searchRef.current) return;
      if (activeActions[0]) {
        e.preventDefault();
        activeActions[0].onSelect();
      }
    }
  };

  const keyHandlerRef = useRef(handleGlobalKeyDown);
  keyHandlerRef.current = handleGlobalKeyDown;

  useEffect(() => {
    const onWinKeyDown = (e: KeyboardEvent) => keyHandlerRef.current(e);
    window.addEventListener('keydown', onWinKeyDown);
    return () => window.removeEventListener('keydown', onWinKeyDown);
  }, []);

  const routeTitle: Record<BuiltinRoute, string> = {
    store: 'Extension Store',
    clipboard: 'Clipboard History',
    snippets: 'Snippets',
    quicklinks: 'Quicklinks',
    files: 'File Search',
    'google-drive': 'Google Drive',
    packages: 'Package Manager (Winget & Chocolatey)',
    dictionary: 'Dictionary',
    translate: 'Google Translate',
    'google-search': 'Google Search',
    chrome: 'Google Chrome',
    'screen-capture': 'Screen Capture',
    'window-management': 'Window Management',
    'switch-windows': 'Task Switcher (Alt+Tab)',
    emoji: 'Emoji & Symbols',
    processes: 'Kill Process',
    appcontrol: 'AppControl',
    scripts: 'Script Commands',
    'color-picker': 'Color Picker',
    'calc-history': 'Calculator History',
    'focus-timer': 'Pomodoro Timer',
    'typing-practice': 'Typing Practice',
    'network-ports': 'Network & Ports Inspector',
    'dev-tools': 'Developer Tools',
    github: 'GitHub Search',
    'world-clock': 'World Clock',
    services: 'Windows Services',
    projects: 'VS Code & Git Projects',
    'system-dashboard': 'System Dashboard & Media',
    'quick-timers': 'Quick Timers',
    'docker-wsl': 'Docker & WSL Manager',
    'ssh-hosts': 'SSH Quick Connect',
    passwords: 'Passwords',
    tools: 'Tools & Integrations',
    wsl: 'WSL Distros',
    tasks: 'nstart77 Tasks',
    'env-explorer': 'Environment Variables & PATH',
    'text-transform': 'Smart Text Transform',
    'app-packs': 'Recommended App Packs',
    'ai-commands': 'AI Commands',
    'plugin-runner': activePlugin ? `${activePlugin.extension.name} — ${activePlugin.command.title}` : 'Plugin Output',
  };

  const placeholderText =
    route === 'root'
      ? searchBar.rootPlaceholder
      : route === 'clipboard'
        ? 'Type to filter entries...'
        : `Search ${routeTitle[route]}...`;

  if (bootPhase === 'loading') {
    return (
      <div
        className="ray-shell"
        onMouseDown={(e) => {
          if (e.button === 0) callBridge('window.startDrag');
        }}
      >
        <BootSplash status={bootStatus} />
      </div>
    );
  }

  return (
    <div className={`ray-shell ${isCompact ? 'is-compact' : ''}`}>
      <SnowfallOverlay active={launcherVisible} />
      <BootSplashFade />
      <ConfettiCanvas burstKey={confettiKey} />

      {/* Top Search Bar (drag empty background to reposition launcher) */}
      <div
        className="ray-header"
        onMouseDown={(e) => {
          if (e.button !== 0) return;
          const el = e.target as HTMLElement;
          if (el.closest('input, button, select, option, a')) return;
          callBridge('window.startDrag');
        }}
      >
        {route !== 'root' && (
          <button
            className="ray-back-btn"
            onClick={() => {
              setRoute('root');
              setQuery('');
              setSelectedIndex(0);
              searchRef.current?.focus();
            }}
            title="Back to main search (Esc)"
          >
            <ArrowLeft size={14} />
          </button>
        )}

        {inlinePrompt ? (
          <>
            <span className="ray-view-badge">{inlinePrompt.title}</span>
            <div className="ray-arg-pill" style={{ flex: 1, maxWidth: 'none' }}>
              <input
                ref={inlineArgRef}
                type={inlinePrompt.secret ? 'password' : 'text'}
                autoComplete="off"
                spellCheck={!inlinePrompt.secret}
                value={inlineArgVal}
                onChange={(e) => setInlineArgVal(e.target.value)}
                placeholder={inlinePrompt.placeholder}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    e.preventDefault();
                    inlinePrompt.onSubmit(inlineArgVal);
                  }
                }}
              />
            </div>
          </>
        ) : (
          <SearchBarField
            inputRef={searchRef}
            value={query}
            onChange={searchBar.handleInputChange}
            placeholder={placeholderText}
            title="Search apps, files, Google Drive, Winget/Choco, math/currency ($100), !bangs (!yt, !gh), paths, colours — or 'g <question>' to ask Gemini"
            scope={searchBar.scope}
            onRemoveScope={() => setScopeId(null)}
            ghost={searchBar.ghost}
            onClear={searchBar.clearAll}
          />
        )}

        {route === 'clipboard' && (
          <select className="ray-header-filter" value={clipFilter} onChange={(e) => setClipFilter(e.target.value)}>
            <option value="all">All Types</option>
            <option value="text">Text</option>
            <option value="image">Images Only</option>
            <option value="link">Links</option>
            <option value="color">Colors</option>
            <option value="files">Files</option>
            <option value="pinned">Pinned</option>
          </select>
        )}

        {route === 'chrome' && (
          <select className="ray-header-filter" value={chromeFilter} onChange={(e) => setChromeFilter(e.target.value)}>
            <option value="all">All Browser Data</option>
            <option value="page">Active Page (Inside Info)</option>
            <option value="tab">Open Tabs</option>
            <option value="history">History</option>
            <option value="download">Downloads</option>
            <option value="bookmark">Bookmarks</option>
            <option value="topsite">Top Sites</option>
            <option value="extension">Extensions</option>
          </select>
        )}

        {route === 'google-drive' && (
          <select className="ray-header-filter" value={gdriveFilter} onChange={(e) => setGdriveFilter(e.target.value)}>
            <option value="all">All Types</option>
            <option value="folder">Folders</option>
            <option value="doc">Docs</option>
            <option value="sheet">Sheets</option>
            <option value="slide">Slides</option>
            <option value="pdf">PDFs</option>
            <option value="image">Images</option>
            <option value="video">Videos</option>
            <option value="file">Other Files</option>
          </select>
        )}

        {route === 'packages' && (
          <select className="ray-header-filter" value={packageSource} onChange={(e) => setPackageSource(e.target.value as 'all' | 'winget' | 'choco')}>
            <option value="all">Winget + Chocolatey</option>
            <option value="winget">Winget Only</option>
            <option value="choco">Chocolatey Only</option>
          </select>
        )}

        {route === 'appcontrol' && (
          <select className="ray-header-filter" value={appControlTab} onChange={(e) => setAppControlTab(e.target.value as AppControlTab)}>
            <option value="activity">Activity</option>
            <option value="events">Events</option>
            <option value="rules">Firewall &amp; Rules</option>
            <option value="startup">Startup Apps</option>
          </select>
        )}

        {route === 'emoji' && (
          <select className="ray-header-filter" value={emojiCategory} onChange={(e) => setEmojiCategory(e.target.value)}>
            <option value="all">All Categories</option>
            <option value="Smileys">Smileys</option>
            <option value="Gestures">Gestures</option>
            <option value="Objects">Objects</option>
            <option value="Nature">Nature</option>
            <option value="Food">Food</option>
            <option value="Travel">Travel</option>
            <option value="Symbols">Symbols</option>
          </select>
        )}
      </div>

      {/* Main Content */}
      {!isCompact && (
        <div
          className="ray-body"
          onContextMenu={(e) => {
            const target = e.target as HTMLElement;
            if (target.closest('input, textarea')) return;
            if (activeActions.length > 0) {
              e.preventDefault();
              setActionPanelOpen(true);
            }
          }}
        >
          {conflictBanner && settings.replaceStartMenu === 'false' && route === 'root' && query === '' && (
            <div
              style={{
                margin: '6px 10px 2px',
                padding: '6px 10px',
                borderRadius: 7,
                background: 'rgba(255, 197, 49, 0.12)',
                border: '1px solid rgba(255, 197, 49, 0.3)',
                color: 'var(--yellow)',
                fontSize: 11.5,
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 8,
              }}
            >
              <span>{conflictBanner}</span>
              <button
                className="ray-btn"
                style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                onClick={() => callBridge('window.openSettings', { tab: 'general' })}
              >
                Rebind
              </button>
            </div>
          )}

          {settings.capsLockPrompted !== 'true' && route === 'root' && query === '' && (
            <div
              style={{
                margin: '6px 10px 2px',
                padding: '7px 10px',
                borderRadius: 7,
                background: 'rgba(139, 92, 246, 0.14)',
                border: '1px solid rgba(139, 92, 246, 0.35)',
                color: 'var(--color-text-primary)',
                fontSize: 11.5,
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 8,
              }}
            >
              <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                <Languages size={12} style={{ verticalAlign: -2, marginRight: 5, color: '#A78BFA' }} />
                Use <strong>CapsLock</strong> to switch input language? <span style={{ opacity: 0.72 }}>(Shift+CapsLock for CapsLock)</span>
              </span>
              <div style={{ display: 'flex', gap: 5, flexShrink: 0 }}>
                <button
                  className="ray-btn primary"
                  style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                  onClick={async () => {
                    const remaps = parseKeyRemaps(settings.keyRemaps);
                    const exists = remaps.some((r) => r.id === 'default-capslock-lang' || (r.trigger?.toLowerCase() === 'capslock' && r.action === 'switch-language'));
                    const nextRemaps = exists
                      ? remaps.map((r) =>
                          r.id === 'default-capslock-lang' || (r.trigger?.toLowerCase() === 'capslock' && r.action === 'switch-language')
                            ? { ...r, enabled: true }
                            : r,
                        )
                      : [{ id: 'default-capslock-lang', trigger: 'CapsLock', action: 'switch-language', target: '', enabled: true, description: 'Switch input language (use Shift+CapsLock for real CapsLock)' }, ...remaps];
                    const json = JSON.stringify(nextRemaps);
                    setSettings((prev) => ({ ...prev, keyRemaps: json, capsLockPrompted: 'true' }));
                    await callBridge('settings.set', { key: 'keyRemaps', value: json });
                    await callBridge('settings.set', { key: 'capsLockPrompted', value: 'true' });
                    showToast('CapsLock language switcher enabled!');
                  }}
                >
                  Enable
                </button>
                <button
                  className="ray-btn"
                  style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                  onClick={async () => {
                    setSettings((prev) => ({ ...prev, capsLockPrompted: 'true' }));
                    await callBridge('settings.set', { key: 'capsLockPrompted', value: 'true' });
                    await callBridge('window.hide');
                    await callBridge('window.openSettings', { tab: 'keyboard' });
                  }}
                >
                  Customize
                </button>
                <button
                  className="ray-btn"
                  style={{ height: 22, width: 22, padding: 0, fontSize: 12 }}
                  title="Keep normal CapsLock"
                  onClick={async () => {
                    setSettings((prev) => ({ ...prev, capsLockPrompted: 'true' }));
                    await callBridge('settings.set', { key: 'capsLockPrompted', value: 'true' });
                  }}
                >
                  ×
                </button>
              </div>
            </div>
          )}

          {updateAvailable?.updateAvailable && route === 'root' && query === '' && (
            <div
              style={{
                margin: '6px 10px 2px',
                padding: '6px 10px',
                borderRadius: 7,
                background: 'rgba(59, 130, 246, 0.14)',
                border: '1px solid rgba(59, 130, 246, 0.35)',
                color: 'var(--color-text-primary)',
                fontSize: 11.5,
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 8,
              }}
            >
              <span>Update available: <strong>v{updateAvailable.latestVersion}</strong></span>
              <button
                className="ray-btn primary"
                style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                onClick={() => callBridge('window.openSettings', { tab: 'about' })}
              >
                Install Update
              </button>
            </div>
          )}

          {newAppsBanner.length > 0 && route === 'root' && query === '' && (
            <div
              style={{
                margin: '6px 10px 2px',
                padding: '6px 10px',
                borderRadius: 7,
                background: 'rgba(16, 185, 129, 0.14)',
                border: '1px solid rgba(16, 185, 129, 0.35)',
                color: 'var(--color-text-primary)',
                fontSize: 11.5,
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 8,
              }}
            >
              <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                New software ready:{' '}
                <strong>
                  {newAppsBanner.slice(0, 2).map((a) => a.name).join(', ')}
                  {newAppsBanner.length > 2 ? ` (+${newAppsBanner.length - 2})` : ''}
                </strong>
              </span>
              <div style={{ display: 'flex', gap: 6, flexShrink: 0 }}>
                <button
                  className="ray-btn"
                  style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                  onClick={() => {
                    callBridge('window.openSettings', { tab: 'applications' });
                    setNewAppsBanner([]);
                  }}
                >
                  Set Shortcut
                </button>
                <button
                  className="ray-btn"
                  style={{ height: 22, width: 22, padding: 0, fontSize: 12 }}
                  title="Dismiss"
                  onClick={() => setNewAppsBanner([])}
                >
                  ×
                </button>
              </div>
            </div>
          )}

          {route === 'root' && (
            <div className="ray-scroll">
              {smart.panel}
              {calcResult && (
                <>
                  <div className="ray-section-title">
                    {calcResult.kind === 'Currency' ? 'Currency Converter' : 'Calculator'}
                  </div>
                  <div
                    ref={(el) => { rowRefs.current[0] = el; }}
                    className={`ray-calc-card ${selectedIndex === 0 ? 'is-selected' : ''}`}
                    onMouseMove={(e) => selectOnHover(e, 0, selectedIndex, setSelectedIndex)}
                    onContextMenu={(e) => {
                      e.preventDefault();
                      setSelectedIndex(0);
                      setActionPanelOpen(true);
                    }}
                    onClick={() => {
                      setSelectedIndex(0);
                      searchRef.current?.focus();
                    }}
                    onDoubleClick={() => activeActions[0]?.onSelect()}
                  >
                    <div className="ray-calc-side">
                      <div className="ray-calc-expr">
                        {calcResult.leftSegments
                          ? calcResult.leftSegments.map((seg, i) => (
                              <span key={i} style={seg.muted ? { color: 'var(--color-text-secondary)', fontWeight: 400 } : undefined}>
                                {seg.text}
                              </span>
                            ))
                          : calcResult.expression}
                      </div>
                      <span className="ray-calc-kind">{calcResult.leftMeta || calcResult.kind}</span>
                    </div>
                    <div className="ray-calc-divider">
                      <div className="ray-calc-arrow"><ArrowRight size={14} /></div>
                    </div>
                    <div className="ray-calc-side">
                      <div className="ray-calc-answer">{calcResult.answer}</div>
                      <span className="ray-calc-kind">{calcResult.rightMeta || calcResult.subtext || 'Copy Answer ↵'}</span>
                    </div>
                  </div>
                  {calcResult.alternatives && calcResult.alternatives.length > 0 && (
                    <div className="ray-calc-alts">
                      {calcResult.alternatives.map((alt) => (
                        <button
                          key={alt.code}
                          type="button"
                          className="ray-calc-alt-chip"
                          title={`Click to copy ${alt.label}`}
                          onClick={async () => {
                            await callBridge('clipboard.copyText', { text: alt.copyValue });
                            await callBridge('calc.addHistory', {
                              expression: calcResult.expression,
                              result: alt.label,
                              kind: 'Currency',
                            });
                            showToast(`Copied ${alt.label}`);
                            searchRef.current?.focus();
                          }}
                        >
                          <span>{alt.code}</span>
                          <strong>{alt.label}</strong>
                        </button>
                      ))}
                    </div>
                  )}
                </>
              )}

              {/* Personal greeting above Suggested (only with a name set; never in compact mode) */}
              {query.trim() === '' && !calcResult && !isCompact && settings.compactMode !== 'true' && (groupedRoot[0]?.section === 'Suggested' || groupedRoot[0]?.section === 'Recent') && (() => {
                const g = greetingFor(settings.userName);
                return g ? (
                  <div
                    dir={g.rtl ? 'rtl' : 'ltr'}
                    style={{ padding: '8px 14px 0', fontSize: 12.5, fontWeight: 500, color: 'var(--color-text-secondary)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}
                  >
                    {g.text}
                  </div>
                ) : null;
              })()}
              {groupedRoot.map((grp) => (
                <div key={grp.section}>
                  <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <span>{grp.section}</span>
                    <span style={{ fontWeight: 400, opacity: 0.55 }}>{grp.items.length}</span>
                  </div>
                  {grp.items.map(({ row, flatIdx }) => (
                    <div
                      key={row.id}
                      ref={(el) => { rowRefs.current[flatIdx] = el; }}
                      className={`ray-row ${flatIdx === selectedIndex ? 'is-selected' : ''} ${launchingId === row.id ? 'is-launching' : ''}`}
                      onMouseMove={(e) => selectOnHover(e, flatIdx, selectedIndex, setSelectedIndex)}
                      onContextMenu={(e) => {
                        e.preventDefault();
                        setSelectedIndex(flatIdx);
                        setActionPanelOpen(true);
                      }}
                      onClick={() => {
                        setSelectedIndex(flatIdx);
                        searchRef.current?.focus();
                        runRow(row);
                      }}
                    >
                      <div className="ray-row-icon">{row.icon}</div>
                      <div className="ray-row-main">
                        <span className="ray-row-title" dir="auto">
                          <HighlightText text={row.title} indices={row.indices} />
                        </span>
                        {row.subtitle && <span className="ray-row-subtitle" dir="auto">{row.subtitle}</span>}
                        {row.hint && <span className="ray-row-hint">{row.hint}</span>}
                        <RowDetail info={rowDetails.get(row.id)} />
                      </div>
                      <div className="ray-row-accessories">
                        {!row.hint && <RowUsage info={rowDetails.get(row.id)} />}
                        {launchingId === row.id && <span className="ray-row-spinner" title="Launching..." />}
                        {row.alias && <span className="ray-tag">{row.alias}</span>}
                        {row.hotkey && <span className="ray-tag">{row.hotkey}</span>}
                        {flatIdx < 9 && (
                          <span className="ray-quick-num" title={`Quick launch with Ctrl+${flatIdx + 1}`}>
                            Ctrl+{flatIdx + 1}
                          </span>
                        )}
                        {row.tag && <span className="ray-type-label">{row.tag}</span>}
                      </div>
                    </div>
                  ))}
                </div>
              ))}
            </div>
          )}

          {route === 'store' && (
            <ExtensionStoreView
              query={query}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              extensionStates={extensionStates}
              localExtensions={localExtensions}
              onRefreshExtensions={refreshData}
              onOpenRoute={(r) => {
                setRoute(r);
                setQuery('');
                setSelectedIndex(0);
                searchRef.current?.focus();
              }}
              setActions={setSubviewActions}
              showToast={showToast}
            />
          )}
          {route === 'clipboard' && (
            <ClipboardHistoryView
              query={query}
              filterKind={clipFilter}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
              timeFormat={settings.timeFormat === '12h' ? '12h' : '24h'}
            />
          )}
          {route === 'translate' && (
            <TranslateView
              query={query}
              setActions={setSubviewActions}
              showToast={showToast}
              defaultSource={settings.defaultTranslateSource ?? 'auto'}
              defaultTarget={settings.defaultTranslateTarget ?? 'he'}
            />
          )}
          {route === 'google-search' && (
            <GoogleSearchView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'chrome' && (
            <ChromeView query={query} filterKind={chromeFilter} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'screen-capture' && (
            <ScreenCaptureView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'snippets' && (
            <SnippetsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'quicklinks' && (
            <QuicklinksView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'files' && (
            <FileSearchView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'google-drive' && (
            <GoogleDriveView query={query} filterKind={gdriveFilter} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'packages' && (
            <PackageManagerView
              query={query}
              sourceFilter={packageSource}
              onOpenAppPacks={() => { setRoute('app-packs'); setQuery(''); setSelectedIndex(0); }}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
              onSetQuery={(newQ) => {
                setQuery(newQ);
                setSelectedIndex(0);
                searchRef.current?.focus();
              }}
            />
          )}
          {route === 'dictionary' && (
            <DictionaryView query={query} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'window-management' && (
            <WindowManagementView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} overrides={overrides} showToast={showToast} />
          )}
          {route === 'switch-windows' && (
            <WindowSwitcherView
              query={query}
              trigger={switcherTrigger}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
              onInspectApp={(appQuery) => {
                setAppControlTab('activity');
                setRoute('appcontrol');
                setQuery(appQuery);
                setSelectedIndex(0);
              }}
            />
          )}
          {route === 'appcontrol' && (
            <AppControlView
              query={query}
              tab={appControlTab}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
            />
          )}
          {route === 'emoji' && (
            <EmojiPickerView
              query={query}
              category={emojiCategory}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
              onStatusChange={setEmojiStatus}
              defaultSkinTone={Number(settings.defaultSkinTone ?? 0)}
            />
          )}
          {route === 'processes' && (
            <ProcessManagerView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'scripts' && (
            <ScriptCommandsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'color-picker' && (
            <ColorPickerView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'calc-history' && (
            <CalculatorHistoryView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'focus-timer' && (
            <FocusTimerView setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'typing-practice' && (
            <TypingPracticeView setActions={setSubviewActions} />
          )}
          {route === 'network-ports' && (
            <NetworkPortsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'dev-tools' && (
            <DevToolsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'github' && (
            <GitHubSearchView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'world-clock' && (
            <WorldClockView
              query={query}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
              timeFormat={settings.timeFormat === '12h' ? '12h' : '24h'}
            />
          )}
          {route === 'services' && (
            <WindowsServicesView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'projects' && (
            <ProjectsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'system-dashboard' && (
            <SystemDashboardView setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'quick-timers' && (
            <QuickTimersView
              query={query}
              timers={quickTimers}
              onStartTimer={startQuickTimer}
              onToggleTimer={toggleQuickTimer}
              onDeleteTimer={deleteQuickTimer}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
            />
          )}
          {route === 'docker-wsl' && (
            <DockerWslView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'tools' && (
            <ToolsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'passwords' && (
            <PasswordsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'tasks' && (
            <TasksView query={query} setQuery={setQuery} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'ssh-hosts' && (
            <SshHostsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'wsl' && (
            <WslView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'env-explorer' && (
            <EnvExplorerView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'text-transform' && (
            <TextTransformView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'app-packs' && (
            <AppPacksView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} />
          )}
          {route === 'ai-commands' && (
            <AiCommandsView query={query} selectedIndex={selectedIndex} setSelectedIndex={setSelectedIndex} setActions={setSubviewActions} showToast={showToast} settings={settings} />
          )}
          {route === 'plugin-runner' && (
            <PluginRunnerView
              session={activePlugin}
              query={query}
              selectedIndex={selectedIndex}
              setSelectedIndex={setSelectedIndex}
              setActions={setSubviewActions}
              showToast={showToast}
            />
          )}
        </div>
      )}

      {/* Slim Indexing Progress Strip (Home folder or Google Drive) */}
      {!isCompact && (fileIndex?.isIndexing || gdriveIndex?.isIndexing) && (() => {
        const active = fileIndex?.isIndexing ? fileIndex : gdriveIndex!;
        const label = fileIndex?.isIndexing ? 'Indexing Home folder…' : 'Indexing Google Drive…';
        return (
          <div
            style={{
              padding: '4px 14px 5px',
              borderTop: '1px solid var(--border-subtle)',
              background: 'rgba(255, 255, 255, 0.025)',
              fontSize: 11,
              color: 'var(--color-text-secondary)',
            }}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, marginBottom: 3 }}>
              <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                {label} {active.indexedCount.toLocaleString()} items{active.currentFolder ? ` · ${active.currentFolder}` : ''}
              </span>
              <span style={{ flexShrink: 0, fontVariantNumeric: 'tabular-nums' }}>{active.percent}%</span>
            </div>
            <div style={{ width: '100%', height: 2.5, borderRadius: 99, background: 'rgba(255,255,255,0.08)', overflow: 'hidden' }}>
              <div
                style={{
                  width: `${Math.max(5, active.percent)}%`,
                  height: '100%',
                  background: fileIndex?.isIndexing ? 'var(--accent)' : '#34A853',
                  transition: 'width 160ms ease',
                }}
              />
            </div>
          </div>
        );
      })()}

      {/* Compact Mode Suggestions Strip */}
      {compactSuggestRows.length > 0 && (
        <div className="ray-compact-suggest">
          {compactSuggestRows.map((row, idx) => (
            <div
              key={row.id}
              className={`ray-compact-suggest-row ${idx === selectedIndex ? 'is-selected' : ''} ${launchingId === row.id ? 'is-launching' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => {
                setSelectedIndex(idx);
                searchRef.current?.focus();
                runRow(row);
              }}
            >
              <div className="ray-row-icon">{row.icon}</div>
              <span className="ray-row-title">{row.title}</span>
              {row.hint && <span className="ray-row-hint">{row.hint}</span>}
              <span className="ray-compact-suggest-kind">{row.section === 'Recent' ? 'Recent' : row.tag}</span>
              {idx < 9 && <span className="ray-quick-num">Ctrl+{idx + 1}</span>}
            </div>
          ))}
        </div>
      )}

      {/* Compact Mode Favorites Dock */}
      {showCompactFavs && (
        <div className="ray-compact-favs">
          {(['cmd:clipboard', 'cmd:confetti', 'cmd:emoji', 'cmd:calc-history', 'cmd:window-management', 'cmd:notes', 'cmd:store'] as const).map((cid) => {
            const cmd = PERSONAL_COMMANDS.find((c) => c.id === cid);
            if (!cmd) return null;
            return (
              <button
                key={cmd.id}
                className="ray-compact-fav-btn"
                title={cmd.title}
                onClick={() => executeBuiltin(cmd)}
              >
                {renderCommandIcon(cmd.icon, cmd.wmLayout)}
              </button>
            );
          })}
          {apps
            .filter((a) => overrides.some((o) => o.commandId === a.id && o.pinned))
            .slice(0, 6)
            .map((app) => (
              <button
                key={app.id}
                className="ray-compact-fav-btn"
                title={app.name}
                onClick={() => {
                  recordUse(app.id);
                  callBridge('apps.launch', { path: app.path, arguments: app.arguments, workingDirectory: app.workingDirectory });
                }}
              >
                <AppIcon src={app.iconUrl} />
              </button>
            ))}
        </div>
      )}

      {/* Footer Action Bar */}
      {!isCompact && (
        <div className="ray-footer">
          <div className="ray-footer-left">
            <span className="ray-brand-dot" title="nstart77 is running locally in the background">
              <Sparkles size={10} />
            </span>
            <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
              {route === 'emoji' ? emojiStatus : route === 'root' ? 'nstart77' : routeTitle[route]}
            </span>
            {quickTimers.length > 0 && (
              <button
                type="button"
                className="ray-action-trigger"
                style={{ height: 22, padding: '0 7px', color: 'var(--accent)', fontFamily: 'var(--font-mono)', fontSize: 11 }}
                title="Active Quick Timer — click to manage"
                onClick={() => {
                  setRoute('quick-timers');
                  setQuery('');
                  setSelectedIndex(0);
                }}
              >
                <Timer size={12} />
                <span>{formatTimerClock(quickTimers[0].remainingSeconds)}</span>
              </button>
            )}
            <button
              type="button"
              className="ray-action-trigger"
              style={{ height: 22, padding: '0 6px', color: tourOpen ? 'var(--accent)' : 'var(--color-text-secondary)' }}
              title="Quick Guide: 5-step walkthrough of how to use nstart77"
              onClick={() => {
                setTourOpen((o) => !o);
                setTourStep(0);
              }}
            >
              <HelpCircle size={13} />
              <span style={{ fontSize: 11 }}>Guide</span>
            </button>
            <button
              type="button"
              className="ray-action-trigger"
              style={{ height: 22, padding: '0 6px', color: 'var(--color-text-secondary)' }}
              title="Open Settings (Ctrl+,) — customize hotkeys, currencies, key remaps & ignored folders"
              onClick={() => {
                callBridge('window.hide');
                callBridge('window.openSettings', { tab: 'general' });
              }}
            >
              <Settings size={13} />
            </button>
          </div>

          <div className="ray-footer-right">
            {route === 'root' && (searchBar.ghost || currentRootRow?.hasInlineArg || currentRootRow?.onTab) && (
              <span className="ray-footer-hint">
                <span>{currentRootRow?.onTab ? 'Send Prompt' : searchBar.ghost ? 'Complete' : 'Argument'}</span>
                <Shortcut keys={['Tab']} />
              </span>
            )}
            {activeActions[0] && (
              <button
                className="ray-action-trigger"
                title={`Run "${activeActions[0].title}" (Enter)`}
                onClick={() => activeActions[0].onSelect()}
              >
                <span>{activeActions[0].title}</span>
                <Shortcut keys={activeActions[0].shortcut ?? ['↵']} />
              </button>
            )}
            <div className="ray-footer-divider" />
            <button
              className="ray-action-trigger"
              title="Open Actions Menu (Ctrl+K) — reveal, copy, uninstall, ignore folder & more"
              onClick={() => setActionPanelOpen((o) => !o)}
            >
              <span>Actions</span>
              <Shortcut keys={['Ctrl', 'K']} />
            </button>
          </div>
        </div>
      )}

      {tourOpen && !isCompact && (() => {
        const step = TOUR_STEPS[Math.min(tourStep, TOUR_STEPS.length - 1)];
        const closeTour = () => {
          setTourOpen(false);
          setSettings((prev) => ({ ...prev, tourDismissed: 'true' }));
          callBridge('settings.set', { key: 'tourDismissed', value: 'true' }).catch(() => {});
          searchRef.current?.focus();
        };
        return (
          <div className="ray-tour-card" role="dialog" aria-label="Quick Guide">
            <div className="ray-tour-header">
              <span className="ray-tour-step-badge">Step {tourStep + 1} of {TOUR_STEPS.length}</span>
              <button
                type="button"
                className="ray-btn"
                style={{ height: 22, padding: '0 8px', fontSize: 11 }}
                title="Close Quick Guide"
                onClick={closeTour}
              >
                Skip
              </button>
            </div>
            <div className="ray-tour-title">{step.title}</div>
            <div className="ray-tour-desc">{step.desc}</div>
            <div className="ray-tour-shortcuts">
              {step.keys.map((k) => (
                <span key={k} className="ray-kbd">{k}</span>
              ))}
            </div>
            <div className="ray-tour-footer">
              <div className="ray-tour-dots">
                {TOUR_STEPS.map((_, idx) => (
                  <span
                    key={idx}
                    className={`ray-tour-dot ${idx === tourStep ? 'is-active' : ''}`}
                    style={{ cursor: 'pointer' }}
                    title={`Jump to step ${idx + 1}`}
                    onClick={() => setTourStep(idx)}
                  />
                ))}
              </div>
              <div style={{ display: 'flex', gap: 6 }}>
                <button
                  type="button"
                  className="ray-btn"
                  style={{ height: 26, padding: '0 10px', fontSize: 11.5 }}
                  disabled={tourStep === 0}
                  onClick={() => setTourStep((s) => Math.max(0, s - 1))}
                >
                  Back
                </button>
                <button
                  type="button"
                  className="ray-btn primary"
                  style={{ height: 26, padding: '0 12px', fontSize: 11.5 }}
                  onClick={() => {
                    if (tourStep >= TOUR_STEPS.length - 1) closeTour();
                    else setTourStep((s) => s + 1);
                  }}
                >
                  {tourStep >= TOUR_STEPS.length - 1 ? 'Got it' : 'Next'}
                </button>
              </div>
            </div>
          </div>
        );
      })()}

      <ActionPanel open={actionPanelOpen} actions={activeActions} onClose={() => { setActionPanelOpen(false); searchRef.current?.focus(); }} />

      {toast && (
        <div className="ray-toast">
          <span style={{ width: 7, height: 7, borderRadius: 99, background: 'var(--green)' }} />
          <span>{toast}</span>
        </div>
      )}
    </div>
  );
};
