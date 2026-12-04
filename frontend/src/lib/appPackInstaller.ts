// Module-level install queue for Recommended App Packs, so progress survives
// leaving and re-entering the view while installs keep running in the host.
import { useEffect, useState } from 'react';
import { callBridge, onBridgeEvent } from './bridge';
import type { AppPackApp } from '../data/appPacks';

export type AppInstallStatus = 'queued' | 'installing' | 'installed' | 'already' | 'failed' | 'skipped';

export interface AppInstallState {
  status: AppInstallStatus;
  message?: string;
  line?: string;
  manager?: string;
}

interface InstallerSnapshot {
  states: Record<string, AppInstallState>;
  running: boolean;
  installed: Set<string> | null;
  scanning: boolean;
}

let snapshot: InstallerSnapshot = { states: {}, running: false, installed: null, scanning: false };
const subscribers = new Set<() => void>();
let cancelRequested = false;
let progressHooked = false;

function emit(next: Partial<InstallerSnapshot>) {
  snapshot = { ...snapshot, ...next };
  subscribers.forEach((s) => s());
}

function setAppState(key: string, patch: Partial<AppInstallState>) {
  const prev = snapshot.states[key];
  const base: AppInstallState = prev ?? { status: 'queued' };
  emit({ states: { ...snapshot.states, [key]: { ...base, ...patch } } });
}

function hookProgress() {
  if (progressHooked) return;
  progressHooked = true;
  onBridgeEvent<{ key: string; line: string }>('apppacks:progress', (p) => {
    if (p?.key && snapshot.states[p.key]?.status === 'installing') setAppState(p.key, { line: p.line });
  });
}

export async function refreshInstalled(force = false): Promise<void> {
  if (snapshot.scanning) return;
  emit({ scanning: true });
  try {
    const list = await callBridge<string[]>('apppacks.installed', { force });
    emit({ installed: new Set((Array.isArray(list) ? list : []).map((s) => s.toLowerCase())) });
  } catch {
    if (!snapshot.installed) emit({ installed: new Set() });
  } finally {
    emit({ scanning: false });
  }
}

export function isAppInstalled(app: AppPackApp): boolean {
  const st = snapshot.states[app.key]?.status;
  if (st === 'installed' || st === 'already') return true;
  const set = snapshot.installed;
  if (!set) return false;
  return Boolean(
    (app.wingetId && set.has(`winget:${app.wingetId}`.toLowerCase())) ||
    (app.chocoId && set.has(`choco:${app.chocoId}`.toLowerCase())),
  );
}

export function cancelInstallQueue() {
  cancelRequested = true;
}

/** Installs the given apps one after another. Resolves with counts when the queue finishes. */
export async function installApps(apps: AppPackApp[]): Promise<{ ok: number; failed: number }> {
  hookProgress();
  if (snapshot.running) return { ok: 0, failed: 0 };
  const installable = apps.filter((a) => a.wingetId || a.chocoId);
  if (installable.length === 0) return { ok: 0, failed: 0 };

  cancelRequested = false;
  const states = { ...snapshot.states };
  for (const a of installable) states[a.key] = { status: 'queued' };
  emit({ states, running: true });

  let ok = 0;
  let failed = 0;
  for (const app of installable) {
    if (cancelRequested) {
      setAppState(app.key, { status: 'skipped', message: 'Cancelled', line: undefined });
      continue;
    }
    setAppState(app.key, { status: 'installing', line: 'Starting...' });
    try {
      const res = await callBridge<{ ok: boolean; status: string; manager: string; message: string }>('apppacks.install', {
        key: app.key,
        name: app.name,
        wingetId: app.wingetId ?? '',
        chocoId: app.chocoId ?? '',
      });
      if (res?.ok) {
        ok++;
        setAppState(app.key, { status: res.status === 'already' ? 'already' : 'installed', message: res.message, manager: res.manager, line: undefined });
      } else {
        failed++;
        setAppState(app.key, { status: 'failed', message: res?.message || 'Install failed', manager: res?.manager, line: undefined });
      }
    } catch (err) {
      failed++;
      setAppState(app.key, { status: 'failed', message: err instanceof Error ? err.message : 'Install failed', line: undefined });
    }
  }
  emit({ running: false });
  return { ok, failed };
}

export function useAppPackInstaller(): InstallerSnapshot {
  const [, force] = useState(0);
  useEffect(() => {
    hookProgress();
    const sub = () => force((n) => n + 1);
    subscribers.add(sub);
    return () => {
      subscribers.delete(sub);
    };
  }, []);
  return snapshot;
}
