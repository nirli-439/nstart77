import React, { useEffect, useState } from 'react';
import { Activity, Clipboard, Coffee, Download, ExternalLink, Power, Puzzle, RotateCcw, Settings as SettingsIcon, Trash2, Zap } from 'lucide-react';
import { callBridge, onBridgeEvent } from './bridge';
import { fuzzyMatch } from './fuzzy';
import type { ExtraRootRow } from './rootExtras';

/**
 * Add-ons (host: AddonService.cs, KeepAwakeService.cs, TaskManagerService.cs): optional apps you switch on in
 * Settings → Add-ons, in Setup, or from root search. Task Manager / Clipboard Manager open in their own windows and
 * can take over Ctrl+Shift+Esc / Win+V; Keep Awake stops sleep; Downloads Stack and Mister Download Manager install.
 */

export type AddonId = 'task-manager' | 'clipboard-manager' | 'keep-awake' | 'downloads-stack' | 'mister-dm';

export interface AddonStatus {
  id: AddonId | string;
  name: string;
  description: string;
  kind: 'window' | 'service' | 'companion' | 'external';
  builtIn: boolean;
  enabled: boolean;
  installed: boolean;
  running: boolean;
  path: string;
  canReplace: boolean;
  replaces: string;
  replaceHotkey: string;
  replaced: boolean;
  homepage: string;
  settingsTab: string;
  keywords: string[];
  busy: string;
  lastError: string;
}

export interface KeepAwakeStatus {
  active: boolean;
  mode: 'off' | 'on' | 'until' | 'app';
  until: number;
  app: string;
  appRunning: boolean;
  keepDisplay: boolean;
  description: string;
}

const str = (v: unknown, d = '') => (typeof v === 'string' ? v : d);
const bool = (v: unknown, d = false) => (typeof v === 'boolean' ? v : d);
const num = (v: unknown, d = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : d);

function parseAddon(raw: unknown): AddonStatus | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  const kind = str(r.kind);
  if (!str(r.id) || !['window', 'service', 'companion', 'external'].includes(kind)) return null;
  return {
    id: str(r.id),
    name: str(r.name),
    description: str(r.description),
    kind: kind as AddonStatus['kind'],
    builtIn: bool(r.builtIn),
    enabled: bool(r.enabled),
    installed: bool(r.installed),
    running: bool(r.running),
    path: str(r.path),
    canReplace: bool(r.canReplace),
    replaces: str(r.replaces),
    replaceHotkey: str(r.replaceHotkey),
    replaced: bool(r.replaced),
    homepage: str(r.homepage),
    settingsTab: str(r.settingsTab),
    keywords: Array.isArray(r.keywords) ? r.keywords.filter((x): x is string => typeof x === 'string') : [],
    busy: str(r.busy),
    lastError: str(r.lastError),
  };
}

export function parseKeepAwake(raw: unknown): KeepAwakeStatus {
  const r = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;
  const mode = str(r.mode, 'off');
  return {
    active: bool(r.active),
    mode: (['off', 'on', 'until', 'app'].includes(mode) ? mode : 'off') as KeepAwakeStatus['mode'],
    until: num(r.until),
    app: str(r.app),
    appRunning: bool(r.appRunning),
    keepDisplay: bool(r.keepDisplay),
    description: str(r.description, 'Keep Awake is off'),
  };
}

export async function fetchAddons(): Promise<AddonStatus[]> {
  const raw = await callBridge<unknown>('addons.list').catch(() => null);
  return Array.isArray(raw) ? raw.map(parseAddon).filter((a): a is AddonStatus => !!a) : [];
}

export async function fetchKeepAwake(): Promise<KeepAwakeStatus> {
  return parseKeepAwake(await callBridge<unknown>('keepAwake.status').catch(() => null));
}

export type AddonResult = { ok: boolean; message: string };

export async function addonCall(method: string, params?: Record<string, unknown>): Promise<AddonResult> {
  const raw = await callBridge<unknown>(method, params).catch((e) => ({ ok: false, message: e instanceof Error ? e.message : 'Add-on call failed' }));
  const r = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;
  return { ok: bool(r.ok, raw === true), message: str(r.message) };
}

// ---------- Shared cache for root search / settings ----------

interface AddonState { addons: AddonStatus[]; keepAwake: KeepAwakeStatus | null }

let cache: AddonState = { addons: [], keepAwake: null };
let loadedAt = 0;
let inflight: Promise<void> | null = null;
const subs = new Set<(s: AddonState) => void>();

export function refreshAddons(force = false): Promise<void> {
  if (!force && Date.now() - loadedAt < 10000) return Promise.resolve();
  if (inflight) return inflight;
  loadedAt = Date.now();
  inflight = Promise.all([fetchAddons(), fetchKeepAwake()])
    .then(([addons, keepAwake]) => {
      cache = { addons: addons.length ? addons : cache.addons, keepAwake };
      for (const f of subs) f(cache);
    })
    .finally(() => { inflight = null; });
  return inflight;
}

export function useAddons(): AddonState {
  const [data, setData] = useState<AddonState>(cache);
  useEffect(() => {
    subs.add(setData);
    const refresh = () => { refreshAddons(); };
    const t = window.setTimeout(refresh, 1500);
    window.addEventListener('focus', refresh);
    const off1 = onBridgeEvent('addons:changed', () => { refreshAddons(true); });
    const off2 = onBridgeEvent('keepAwake:changed', (p) => {
      cache = { ...cache, keepAwake: parseKeepAwake(p) };
      for (const f of subs) f(cache);
    });
    const off3 = onBridgeEvent('downloadsStack:changed', () => { refreshAddons(true); });
    return () => {
      subs.delete(setData);
      window.clearTimeout(t);
      window.removeEventListener('focus', refresh);
      off1(); off2(); off3();
    };
  }, []);
  return data;
}

// ---------- Keep Awake query parsing ----------

const AWAKE_WORDS = ['keep awake', 'stay awake', 'awake', 'caffeine', 'caffeinate', 'amphetamine', 'no sleep', 'nosleep', 'prevent sleep', 'dont sleep', "don't sleep", 'insomnia'];

export type AwakeIntent =
  | { kind: 'start'; minutes: number; app?: string; label: string }
  | { kind: 'stop' }
  | { kind: 'generic' };

function fmtMinutes(m: number): string {
  if (m % 60 === 0) {
    const h = m / 60;
    return `${h} hour${h === 1 ? '' : 's'}`;
  }
  if (m > 60) return `${Math.floor(m / 60)}h ${m % 60}m`;
  return `${m} minute${m === 1 ? '' : 's'}`;
}

/** "awake", "caffeine 2h", "keep awake 45m", "no sleep until 18:30", "awake while chrome", "awake off". */
export function parseAwakeQuery(q: string): AwakeIntent | null {
  const s = q.trim().toLowerCase().replace(/\s+/g, ' ');
  if (s.length < 3) return null;
  const word = AWAKE_WORDS.find((w) => s.startsWith(w) || (s.length >= 4 && w.startsWith(s)));
  if (!word) return null;
  const rest = s.startsWith(word) ? s.slice(word.length).trim() : '';
  if (!rest) return { kind: 'generic' };
  if (/^(off|stop|disable|end|cancel|no)$/.test(rest)) return { kind: 'stop' };
  if (/^(on|forever|indefinitely|always|start)$/.test(rest)) return { kind: 'start', minutes: 0, label: 'until you turn it off' };

  let m = rest.match(/^(?:for\s+)?(\d+(?:\.\d+)?)\s*(h|hr|hrs|hour|hours|m|min|mins|minute|minutes)?$/);
  if (m) {
    const n = parseFloat(m[1]);
    const unit = m[2] ?? (n <= 12 ? 'h' : 'm');
    const minutes = Math.round(unit.startsWith('h') ? n * 60 : n);
    if (minutes > 0) return { kind: 'start', minutes, label: `for ${fmtMinutes(minutes)}` };
  }
  m = rest.match(/^(?:for\s+)?(\d+)\s*h(?:ours?)?\s*(\d+)\s*m(?:in(?:utes?)?)?$/);
  if (m) {
    const minutes = parseInt(m[1], 10) * 60 + parseInt(m[2], 10);
    if (minutes > 0) return { kind: 'start', minutes, label: `for ${fmtMinutes(minutes)}` };
  }
  m = rest.match(/^(?:until|till|til)\s+(\d{1,2})(?::(\d{2}))?\s*(am|pm)?$/);
  if (m) {
    let h = parseInt(m[1], 10);
    const min = m[2] ? parseInt(m[2], 10) : 0;
    if (m[3] === 'pm' && h < 12) h += 12;
    if (m[3] === 'am' && h === 12) h = 0;
    if (h < 24 && min < 60) {
      const now = new Date();
      const target = new Date(now.getFullYear(), now.getMonth(), now.getDate(), h, min);
      if (target.getTime() <= now.getTime()) target.setDate(target.getDate() + 1);
      const minutes = Math.max(1, Math.round((target.getTime() - now.getTime()) / 60000));
      const hh = String(h).padStart(2, '0');
      const mm = String(min).padStart(2, '0');
      return { kind: 'start', minutes, label: `until ${hh}:${mm}` };
    }
  }
  m = rest.match(/^(?:while|during|when)\s+(.+)$/);
  if (m) {
    const app = m[1].replace(/\s+(is\s+)?(running|open|runs)$/, '').trim();
    if (app) return { kind: 'start', minutes: 0, app, label: `while ${app} is running` };
  }
  return { kind: 'generic' };
}

// ---------- Root search rows ----------

const BG: Record<string, string> = {
  'task-manager': 'linear-gradient(180deg,#34D399,#047857)',
  'clipboard-manager': 'linear-gradient(180deg,#A78BFA,#6D28D9)',
  'keep-awake': 'linear-gradient(180deg,#FBBF24,#B45309)',
  'mister-dm': 'linear-gradient(180deg,#F472B6,#BE185D)',
  'downloads-stack': 'linear-gradient(180deg,#38BDF8,#0369A1)',
  addons: 'linear-gradient(180deg,#94A3B8,#475569)',
};

export function addonIcon(id: string, size = 12): React.ReactNode {
  switch (id) {
    case 'task-manager': return <Activity size={size} color="#fff" />;
    case 'clipboard-manager': return <Clipboard size={size} color="#fff" />;
    case 'keep-awake': return <Coffee size={size} color="#fff" />;
    case 'mister-dm':
    case 'downloads-stack': return <Download size={size} color="#fff" />;
    default: return <Puzzle size={size} color="#fff" />;
  }
}

export const addonBadge = (id: string, size = 12) => (
  <span className="ray-cmd-badge" style={{ background: BG[id] ?? BG.addons }}>{addonIcon(id, size)}</span>
);

export interface AddonRootCtx {
  showToast: (msg: string) => void;
}

const settingsAction = (id: string) => ({
  id: `addon-settings-${id}`,
  title: 'Add-on Settings',
  shortcut: ['Ctrl', ','],
  icon: <SettingsIcon size={14} />,
  onSelect: () => { callBridge('window.openSettings', { tab: 'addons' }); },
});

async function run(showToast: (m: string) => void, method: string, params: Record<string, unknown>, pending?: string) {
  if (pending) showToast(pending);
  const res = await addonCall(method, params);
  if (res.message) showToast(res.message);
  else if (!res.ok) showToast('Something went wrong');
  refreshAddons(true);
  return res;
}

function keepAwakeRows(q: string, st: KeepAwakeStatus | null, enabled: boolean, ctx: AddonRootCtx): ExtraRootRow[] {
  const intent = parseAwakeQuery(q);
  if (!intent) return [];
  const { showToast } = ctx;
  const rows: ExtraRootRow[] = [];
  const section = 'Keep Awake';
  const base = 900;
  const start = (minutes: number, app?: string) => run(showToast, 'keepAwake.start', { minutes, ...(app ? { app } : {}) });
  const extra = [
    { id: 'ka-display', title: st?.keepDisplay ? 'Let the Screen Turn Off' : 'Keep the Screen On Too', icon: <Zap size={14} />, onSelect: () => { callBridge('keepAwake.setDisplay', { on: !st?.keepDisplay }).then(() => showToast(st?.keepDisplay ? 'The screen can turn off again' : 'The screen will stay on too')); } },
    settingsAction('keep-awake'),
  ];

  if (st?.active) {
    rows.push({
      id: 'keep-awake:status',
      title: 'Turn Off Keep Awake',
      subtitle: st.description,
      section,
      tag: 'On',
      score: intent.kind === 'stop' ? base + 50 : base + 10,
      icon: addonBadge('keep-awake'),
      primaryLabel: 'Turn Off',
      onExecute: () => { run(showToast, 'keepAwake.stop', {}); },
      extraActions: extra,
    });
  }
  if (intent.kind === 'stop') return rows;

  const disabledNote = enabled ? '' : ' · turns the Keep Awake add-on on';
  if (intent.kind === 'start') {
    rows.push({
      id: 'keep-awake:start-parsed',
      title: `Keep Awake ${intent.label}`,
      subtitle: `Your PC won't sleep ${intent.app ? 'until that app closes' : intent.minutes ? `(ends at ${new Date(Date.now() + intent.minutes * 60000).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })})` : 'until you turn it off'}${disabledNote}`,
      section,
      tag: 'Keep Awake',
      score: base + 40,
      icon: addonBadge('keep-awake'),
      primaryLabel: 'Start',
      onExecute: () => { start(intent.minutes, intent.app); },
      extraActions: extra,
    });
    return rows;
  }

  // Generic "awake" / "caffeine": the common choices.
  const options: { id: string; title: string; minutes: number; sub: string }[] = [
    { id: 'on', title: 'Keep Awake', minutes: 0, sub: 'Until you turn it off (or type "awake 2h", "awake until 18:00", "awake while chrome")' },
    { id: '1h', title: 'Keep Awake for 1 Hour', minutes: 60, sub: 'Then your PC can sleep normally again' },
    { id: '2h', title: 'Keep Awake for 2 Hours', minutes: 120, sub: 'Then your PC can sleep normally again' },
  ];
  options.forEach((o, i) => {
    rows.push({
      id: `keep-awake:start-${o.id}`,
      title: o.title,
      subtitle: o.sub + disabledNote,
      section,
      tag: 'Keep Awake',
      score: base - i,
      icon: addonBadge('keep-awake'),
      primaryLabel: 'Start',
      onExecute: () => { start(o.minutes); },
      extraActions: extra,
    });
  });
  return rows;
}

export function buildAddonRootRows(q: string, state: AddonState, ctx: AddonRootCtx): ExtraRootRow[] {
  const raw = q.trim();
  if (raw.length < 2) return [];
  const { showToast } = ctx;
  const rows: ExtraRootRow[] = [];
  const byId = new Map(state.addons.map((a) => [a.id, a]));

  const ka = byId.get('keep-awake');
  rows.push(...keepAwakeRows(raw, state.keepAwake, ka?.enabled ?? true, ctx));

  for (const a of state.addons) {
    if (a.kind === 'service' || a.kind === 'companion') continue; // Keep Awake above; Downloads Stack has its own rows
    const m = fuzzyMatch(raw, a.name, a.keywords);
    if (!m) continue;
    const section = 'Add-ons';

    if (a.kind === 'window') {
      rows.push({
        id: `addon:${a.id}:open`,
        title: a.name,
        subtitle: a.enabled
          ? `${a.description}${a.replaced ? ` · opens with ${a.replaceHotkey}` : ''}`
          : `${a.description} · turns the add-on on`,
        section,
        tag: 'App',
        score: m.score + 5,
        icon: addonBadge(a.id),
        primaryLabel: 'Open Window',
        onExecute: () => { run(showToast, 'addons.open', { id: a.id }); },
        extraActions: [
          ...(a.id === 'task-manager' ? [{ id: 'tm-windows', title: 'Open Windows Task Manager', icon: <ExternalLink size={14} />, onSelect: () => { callBridge('taskmgr.openWindows'); } }] : []),
          settingsAction(a.id),
        ],
      });
      if (a.canReplace) {
        rows.push(a.replaced
          ? {
            id: `addon:${a.id}:restore`,
            title: `Restore ${a.replaces}`,
            subtitle: `${a.replaceHotkey} opens ${a.replaces} again instead of nstart77's ${a.name}`,
            section,
            tag: 'Replace',
            score: m.score - 20,
            icon: addonBadge(a.id),
            primaryLabel: 'Restore',
            onExecute: () => { run(showToast, 'addons.setReplace', { id: a.id, on: false }); },
            extraActions: [settingsAction(a.id)],
          }
          : {
            id: `addon:${a.id}:replace`,
            title: `Replace ${a.replaces} with nstart77`,
            subtitle: `${a.replaceHotkey} opens nstart77's ${a.name} · undo anytime (search "restore ${a.replaces.toLowerCase()}")`,
            section,
            tag: 'Replace',
            score: m.score - 2,
            icon: addonBadge(a.id),
            primaryLabel: 'Replace',
            onExecute: () => { run(showToast, 'addons.setReplace', { id: a.id, on: true }); },
            extraActions: [settingsAction(a.id)],
          });
      }
      continue;
    }

    // external (winget) app
    if (a.installed) {
      rows.push({
        id: `addon:${a.id}:open`,
        title: a.name,
        subtitle: `${a.description}${a.running ? ' · running' : ''}`,
        section,
        tag: 'App',
        score: m.score,
        icon: addonBadge(a.id),
        primaryLabel: 'Open',
        onExecute: () => { run(showToast, 'addons.open', { id: a.id }); },
        extraActions: [
          { id: `${a.id}-uninstall`, title: `Uninstall ${a.name}`, danger: true, icon: <Trash2 size={14} />, onSelect: () => { run(showToast, 'addons.uninstall', { id: a.id }, `Uninstalling ${a.name}...`); } },
          ...(a.homepage ? [{ id: `${a.id}-home`, title: 'Open Website', icon: <ExternalLink size={14} />, onSelect: () => { callBridge('quicklinks.open', { url: a.homepage }); } }] : []),
          settingsAction(a.id),
        ],
      });
    } else {
      rows.push({
        id: `addon:${a.id}:install`,
        title: `Install ${a.name}`,
        subtitle: a.busy ? `${a.busy}...` : `${a.description} · one click`,
        section,
        tag: 'Install',
        score: m.score,
        icon: addonBadge(a.id),
        primaryLabel: 'Install',
        onExecute: () => { run(showToast, 'addons.install', { id: a.id }, `Installing ${a.name}... (winget)`); },
        extraActions: [
          ...(a.homepage ? [{ id: `${a.id}-home`, title: 'Open Website', icon: <ExternalLink size={14} />, onSelect: () => { callBridge('quicklinks.open', { url: a.homepage }); } }] : []),
          settingsAction(a.id),
        ],
      });
    }
  }

  // "restore windows task manager" style queries even when the add-on keywords don't match
  for (const a of state.addons) {
    if (!a.canReplace || !a.replaced) continue;
    if (rows.some((r) => r.id === `addon:${a.id}:restore`)) continue;
    const m = fuzzyMatch(raw, `Restore ${a.replaces}`, [`restore ${a.replaceHotkey}`, `undo ${a.replaceHotkey}`]);
    if (!m || m.score < 300) continue;
    rows.push({
      id: `addon:${a.id}:restore`,
      title: `Restore ${a.replaces}`,
      subtitle: `${a.replaceHotkey} opens ${a.replaces} again`,
      section: 'Add-ons',
      tag: 'Replace',
      score: m.score,
      icon: addonBadge(a.id),
      primaryLabel: 'Restore',
      onExecute: () => { run(showToast, 'addons.setReplace', { id: a.id, on: false }); },
      extraActions: [{ id: 'restore-icon', title: 'Add-on Settings', icon: <RotateCcw size={14} />, onSelect: () => { callBridge('window.openSettings', { tab: 'addons' }); } }],
    });
  }

  const mManage = fuzzyMatch(raw, 'Manage Add-ons', ['add-ons', 'addons', 'add ons', 'addon', 'companion apps', 'extras']);
  if (mManage && mManage.score >= 300) {
    rows.push({
      id: 'addons:manage',
      title: 'Manage Add-ons',
      subtitle: 'Task Manager, Clipboard Manager, Keep Awake, Downloads Stack, Mister Download Manager',
      section: 'Add-ons',
      tag: 'Settings',
      score: mManage.score,
      icon: <span className="ray-cmd-badge" style={{ background: BG.addons }}><Power size={12} color="#fff" /></span>,
      primaryLabel: 'Open Add-ons',
      onExecute: () => { callBridge('window.openSettings', { tab: 'addons' }); },
    });
  }
  return rows;
}
