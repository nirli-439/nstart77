import React, { useEffect, useState } from 'react';
import { Download, ExternalLink, Pin, Settings as SettingsIcon } from 'lucide-react';
import { callBridge, onBridgeEvent } from './bridge';
import { fuzzyMatch } from './fuzzy';
import type { ExtraRootRow } from './rootExtras';

/**
 * Downloads Stack (github.com/nirli-439/DownloadsStack): nstart77's default companion app, a Mac-style
 * Downloads stack (Ctrl+Alt+D). The host side is DownloadsStackService.cs (downloadsStack.* bridge calls):
 * it installs / adopts / updates the app; root search toggles it, installs it, and pins it.
 */

export interface DownloadsStackStatus {
  enabled: boolean;
  installed: boolean;
  path: string;
  defaultPath: string;
  running: boolean;
  version: string;
  /** Installed by nstart77 (auto-updates); false = adopted install. */
  managed: boolean;
  latestVersion: string;
  updateAvailable: boolean;
  autostart: boolean;
  pinned: boolean;
  pinHintShown: boolean;
  hotkey: string;
  hotkeyConflicts: string[];
  busy: string;
  lastError: string;
  repoUrl: string;
}

const str = (v: unknown, d = '') => (typeof v === 'string' ? v : d);
const bool = (v: unknown, d = false) => (typeof v === 'boolean' ? v : d);

/** Defensive parse: the host may be an older build or return partial data. */
export function parseDownloadsStackStatus(raw: unknown): DownloadsStackStatus | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  return {
    enabled: bool(r.enabled, true),
    installed: bool(r.installed),
    path: str(r.path),
    defaultPath: str(r.defaultPath),
    running: bool(r.running),
    version: str(r.version),
    managed: bool(r.managed),
    latestVersion: str(r.latestVersion),
    updateAvailable: bool(r.updateAvailable),
    autostart: bool(r.autostart),
    pinned: bool(r.pinned),
    pinHintShown: bool(r.pinHintShown),
    hotkey: str(r.hotkey, 'Ctrl+Alt+D') || 'Ctrl+Alt+D',
    hotkeyConflicts: Array.isArray(r.hotkeyConflicts) ? r.hotkeyConflicts.filter((x): x is string => typeof x === 'string') : [],
    busy: str(r.busy),
    lastError: str(r.lastError),
    repoUrl: str(r.repoUrl, 'https://github.com/nirli-439/DownloadsStack') || 'https://github.com/nirli-439/DownloadsStack',
  };
}

/** Setting `downloadsStackEnabled` defaults to on; anything but "false" counts as on. */
export const downloadsStackEnabled = (s: Record<string, string>) => (s.downloadsStackEnabled ?? '').trim().toLowerCase() !== 'false';

export async function fetchDownloadsStackStatus(checkUpdate = false): Promise<DownloadsStackStatus | null> {
  const raw = await callBridge<unknown>('downloadsStack.status', { checkUpdate }).catch(() => null);
  return parseDownloadsStackStatus(raw);
}

type Res = { ok: boolean; message: string };
export async function downloadsStackCall(method: 'install' | 'uninstall' | 'open' | 'pin' | 'checkUpdate'): Promise<Res> {
  const raw = await callBridge<unknown>(`downloadsStack.${method}`).catch((e) => ({ ok: false, message: e instanceof Error ? e.message : 'Downloads Stack call failed' }));
  const r = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;
  return { ok: bool(r.ok), message: str(r.message) };
}

// ---------- Root search data ----------

let cache: DownloadsStackStatus | null = null;
let loadedAt = 0;
let inflight: Promise<void> | null = null;
const subs = new Set<(s: DownloadsStackStatus | null) => void>();

export function refreshDownloadsStack(force = false): Promise<void> {
  if (!force && Date.now() - loadedAt < 15000) return Promise.resolve();
  if (inflight) return inflight;
  loadedAt = Date.now();
  inflight = fetchDownloadsStackStatus()
    .then((s) => {
      if (s) cache = s;
      for (const f of subs) f(cache);
    })
    .finally(() => {
      inflight = null;
    });
  return inflight;
}

export function useDownloadsStack(): DownloadsStackStatus | null {
  const [data, setData] = useState<DownloadsStackStatus | null>(cache);
  useEffect(() => {
    subs.add(setData);
    const refresh = () => { refreshDownloadsStack(); };
    const t = window.setTimeout(refresh, 3000);
    window.addEventListener('focus', refresh);
    const off = onBridgeEvent('downloadsStack:changed', () => { refreshDownloadsStack(true); });
    return () => {
      subs.delete(setData);
      window.clearTimeout(t);
      window.removeEventListener('focus', refresh);
      off();
    };
  }, []);
  return data;
}

// ---------- Root search rows ----------

const DS_BG = 'linear-gradient(180deg,#38BDF8,#0369A1)';
const badge = (icon: React.ReactNode) => <span className="ray-cmd-badge" style={{ background: DS_BG }}>{icon}</span>;
const KW = ['downloads', 'download', 'stack', 'downloads stack', 'recent downloads', 'downloads folder', 'ds'];

export interface DownloadsStackRootCtx {
  settings: Record<string, string>;
  showToast: (msg: string) => void;
}

async function install(showToast: (m: string) => void) {
  await callBridge('settings.set', { key: 'downloadsStackEnabled', value: 'true' }).catch(() => {});
  showToast('Installing Downloads Stack...');
  const res = await downloadsStackCall('install');
  showToast(res.message || (res.ok ? 'Installed Downloads Stack' : 'Install failed'));
  refreshDownloadsStack(true);
}

async function pin(showToast: (m: string) => void) {
  const res = await downloadsStackCall('pin');
  if (res.message) showToast(res.message);
  refreshDownloadsStack(true);
}

export function buildDownloadsStackRootRows(q: string, st: DownloadsStackStatus | null, ctx: DownloadsStackRootCtx): ExtraRootRow[] {
  const raw = q.trim();
  if (raw.length < 2 || !st) return [];
  const { showToast } = ctx;
  const rows: ExtraRootRow[] = [];
  const settingsAction = {
    id: 'ds-settings',
    title: 'Downloads Stack Settings',
    shortcut: ['Ctrl', ','],
    icon: <SettingsIcon size={14} />,
    onSelect: () => { callBridge('window.openSettings', { tab: 'downloads-stack' }); },
  };

  if (!st.installed) {
    const m = fuzzyMatch(raw, 'Install Downloads Stack', KW);
    if (m) {
      rows.push({
        id: 'downloads-stack:install',
        title: 'Install Downloads Stack',
        subtitle: st.busy ? `${st.busy}...` : 'Mac-style Downloads stack for Windows (Ctrl+Alt+D) · from GitHub',
        section: 'Downloads Stack',
        tag: 'Install',
        score: m.score,
        icon: badge(<Download size={12} color="#fff" />),
        primaryLabel: 'Install',
        onExecute: () => { install(showToast); },
        extraActions: [
          { id: 'ds-repo', title: 'Open on GitHub', icon: <ExternalLink size={14} />, onSelect: () => { callBridge('quicklinks.open', { url: st.repoUrl }); } },
          settingsAction,
        ],
      });
    }
    return rows;
  }

  const mOpen = fuzzyMatch(raw, 'Downloads Stack', KW);
  if (mOpen) {
    rows.push({
      id: 'downloads-stack:open',
      title: 'Downloads Stack',
      subtitle: `Show / hide your recent downloads · ${st.hotkey}${st.running ? '' : ' · starts the app'}`,
      section: 'Downloads Stack',
      tag: 'App',
      score: mOpen.score,
      icon: badge(<Download size={12} color="#fff" />),
      primaryLabel: 'Toggle Stack',
      onExecute: async () => {
        const res = await downloadsStackCall('open');
        if (!res.ok && res.message) showToast(res.message);
      },
      extraActions: [
        ...(!st.pinned ? [{ id: 'ds-pin', title: 'Pin to Taskbar', shortcut: ['Ctrl', 'P'], icon: <Pin size={14} />, onSelect: () => { pin(showToast); } }] : []),
        settingsAction,
      ],
    });
  }

  if (!st.pinned) {
    const mPin = fuzzyMatch(raw, 'Pin Downloads Stack to Taskbar', [...KW, 'pin', 'taskbar']);
    if (mPin) {
      rows.push({
        id: 'downloads-stack:pin',
        title: 'Pin Downloads Stack to Taskbar',
        subtitle: 'Click the pinned icon to toggle the stack',
        section: 'Downloads Stack',
        tag: 'Command',
        score: mPin.score - 1,
        icon: badge(<Pin size={12} color="#fff" />),
        primaryLabel: 'Pin to Taskbar',
        onExecute: () => { pin(showToast); },
        extraActions: [settingsAction],
      });
    }
  }
  return rows;
}
