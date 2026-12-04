import React, { useMemo } from 'react';
import type { AppInfo, FrecencyEntry } from '../lib/bridge';

/**
 * Extra, low-key information for root result rows ("Show details in results" setting):
 *  - a secondary detail for apps/games (install folder, "Store app", "System", launcher name),
 *    shown inline after the title in place of the generic "Application"/"Game" subtitle;
 *  - a usage hint from frecency data ("2h ago" if used recently, otherwise "used 12×").
 * Both render as muted, truncating inline text, so row height never changes.
 */

export interface RowDetailInfo {
  detail?: string;
  detailTitle?: string;
  usage?: string;
  usageTitle?: string;
}

const GENERIC_DIRS = new Set([
  'bin', 'bin64', 'x64', 'x86', 'app', 'application', 'current', 'program', 'programs', 'release', 'win64', 'win32',
  'windows', 'client', 'launcher', 'exe', 'common7', 'ide', 'build', 'dist', 'resources',
]);
const ROOT_DIRS = new Set(['program files', 'program files (x86)', 'programdata', 'appdata', 'local', 'roaming', 'users']);

function isVersionLike(name: string): boolean {
  return /^(app-)?v?\d+(\.\d+)+([-_.].*)?$/i.test(name) || /^\d+$/.test(name);
}

/** "C:\Program Files\Mozilla Firefox\firefox.exe" -> "Mozilla Firefox" */
export function installFolderLabel(path: string): string | undefined {
  if (!path) return undefined;
  const parts = path.replace(/\//g, '\\').split('\\').filter(Boolean);
  if (parts.length < 2) return undefined;
  for (let i = parts.length - 2; i >= 1; i--) {
    const name = parts[i];
    const lower = name.toLowerCase();
    if (ROOT_DIRS.has(lower)) return undefined;
    if (lower === 'system32' || lower === 'syswow64') return 'Windows';
    if (GENERIC_DIRS.has(lower) || isVersionLike(name)) continue;
    return name;
  }
  return undefined;
}

function appDetail(app: AppInfo): { text?: string; title?: string } {
  const p = app.path || '';
  if (app.source === 'uwp' || p.toLowerCase().startsWith('shell:appsfolder')) return { text: 'Store app', title: 'Microsoft Store / packaged app' };
  if (app.source === 'system') return { text: 'System', title: p };
  if (p.startsWith('steam://')) return { text: 'Steam', title: p };
  if (p.startsWith('com.epicgames.launcher://')) return { text: 'Epic Games', title: p };
  if (/^[a-z][a-z0-9+.-]*:\/\//i.test(p)) return { text: p.split(':')[0], title: p };
  const folder = installFolderLabel(p);
  return folder ? { text: folder, title: p } : { title: p };
}

export function formatAgo(ts: number, now = Date.now()): string {
  const diff = Math.max(0, now - ts);
  const min = Math.floor(diff / 60000);
  if (min < 1) return 'just now';
  if (min < 60) return `${min}m ago`;
  const h = Math.floor(min / 60);
  if (h < 24) return `${h}h ago`;
  const d = Math.floor(h / 24);
  if (d < 30) return `${d}d ago`;
  const mo = Math.floor(d / 30);
  return mo < 12 ? `${mo}mo ago` : `${Math.floor(mo / 12)}y ago`;
}

function usageHint(f: FrecencyEntry, now: number): { text?: string; title: string } {
  const times = `${f.count} ${f.count === 1 ? 'time' : 'times'}`;
  const title = f.lastUsedAt ? `Used ${times} · last ${formatAgo(f.lastUsedAt, now)}` : `Used ${times}`;
  const recent = f.lastUsedAt && now - f.lastUsedAt < 24 * 3600 * 1000;
  if (recent) return { text: formatAgo(f.lastUsedAt, now), title };
  if (f.count >= 3) return { text: `used ${f.count}×`, title };
  return { title };
}

/** Builds a lookup of row id -> details. Cheap: one pass over apps/games/frecency. */
export function useRowDetails(
  apps: AppInfo[],
  games: AppInfo[],
  frecency: FrecencyEntry[],
  enabled: boolean
): Map<string, RowDetailInfo> {
  return useMemo(() => {
    const map = new Map<string, RowDetailInfo>();
    if (!enabled) return map;
    for (const list of [apps, games]) {
      for (const a of list) {
        const d = appDetail(a);
        if (d.text || d.title) map.set(a.id, { detail: d.text, detailTitle: d.title });
      }
    }
    const now = Date.now();
    for (const f of frecency) {
      const u = usageHint(f, now);
      const cur = map.get(f.itemId) ?? {};
      map.set(f.itemId, { ...cur, usage: u.text, usageTitle: u.title });
    }
    return map;
  }, [apps, games, frecency, enabled]);
}

/** Inline secondary detail, placed right after the subtitle in .ray-row-main. */
export const RowDetail: React.FC<{ info?: RowDetailInfo }> = ({ info }) =>
  info?.detail ? (
    <span className="ray-row-detail is-replacing" title={info.detailTitle}>
      {info.detail}
    </span>
  ) : null;

/** Usage hint, placed at the start of .ray-row-accessories. */
export const RowUsage: React.FC<{ info?: RowDetailInfo }> = ({ info }) =>
  info?.usage ? (
    <span className="ray-row-usage" title={info.usageTitle}>
      {info.usage}
    </span>
  ) : null;
