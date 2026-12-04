import React, { useEffect, useState } from 'react';
import { Download, ExternalLink, Loader2 } from 'lucide-react';
import { callBridge, onBridgeEvent } from './bridge';

/**
 * Shared "this feature needs tool X" support: detection, one-click install from
 * inside nstart77 (winget / npm on the host, see RequiredToolsService.cs), live
 * progress, and a banner component any view can drop in.
 */

export type ToolId =
  | 'bitwarden-cli'
  | 'keepassxc'
  | 'claude-code'
  | 'codex'
  | 'nodejs'
  | 'gemini-cli'
  | 'wsl'
  | 'vscode'
  | 'windows-terminal'
  | 'git'
  | 'herdr';

export interface ToolInfo {
  id: ToolId;
  name: string;
  purpose: string;
  installed: boolean;
  path: string;
  installer: 'winget' | 'npm' | 'script' | 'manual';
  requires: string;
  homepage: string;
}

export interface ToolInstallState {
  installing: boolean;
  line?: string;
  result?: { ok: boolean; message: string };
}

type Snapshot = { tools: Record<string, ToolInfo>; install: Record<string, ToolInstallState> };

let snapshot: Snapshot = { tools: {}, install: {} };
const subscribers = new Set<(s: Snapshot) => void>();
const installedListeners = new Set<(id: ToolId) => void>();
let progressHooked = false;
let loadPromise: Promise<void> | null = null;

function emit(next: Partial<Snapshot>) {
  snapshot = { ...snapshot, ...next };
  for (const s of subscribers) s(snapshot);
}

function hookProgress() {
  if (progressHooked) return;
  progressHooked = true;
  onBridgeEvent<{ id: string; line: string }>('tools:progress', ({ id, line }) => {
    const cur = snapshot.install[id];
    if (!cur?.installing) return;
    emit({ install: { ...snapshot.install, [id]: { ...cur, line: line || cur.line } } });
  });
}

export function refreshTools(): Promise<void> {
  if (!loadPromise) {
    loadPromise = callBridge<ToolInfo[]>('tools.list')
      .then((list) => {
        const tools: Record<string, ToolInfo> = {};
        for (const t of Array.isArray(list) ? list : []) tools[t.id] = t;
        emit({ tools });
      })
      .catch(() => undefined)
      .finally(() => {
        loadPromise = null;
      });
  }
  return loadPromise;
}

/** Called after a tool finishes installing (e.g. so AI CLI detection can refresh). */
export function onToolInstalled(cb: (id: ToolId) => void): () => void {
  installedListeners.add(cb);
  return () => installedListeners.delete(cb);
}

export async function installTool(id: ToolId, showToast?: (msg: string) => void): Promise<boolean> {
  hookProgress();
  if (snapshot.install[id]?.installing) return false;
  const name = snapshot.tools[id]?.name ?? id;
  emit({ install: { ...snapshot.install, [id]: { installing: true, line: `Installing ${name}...` } } });
  showToast?.(`Installing ${name}... you can keep working`);
  let res: { ok: boolean; message: string } | null = null;
  try {
    res = await callBridge<{ ok: boolean; message: string }>('tools.install', { id });
  } catch (err) {
    res = { ok: false, message: err instanceof Error ? err.message : 'Install failed' };
  }
  const result = res ?? { ok: false, message: 'Install failed' };
  emit({ install: { ...snapshot.install, [id]: { installing: false, result } } });
  showToast?.(result.message || (result.ok ? `${name} installed` : `${name} install failed`));
  await refreshTools();
  if (result.ok) for (const cb of installedListeners) cb(id);
  return result.ok;
}

/** Live tool info + install state. Loads detection on first use. */
export function useRequiredTools(): Snapshot {
  const [state, setState] = useState(snapshot);
  useEffect(() => {
    hookProgress();
    subscribers.add(setState);
    // Pick up anything emitted between the first render and this subscription.
    setState(snapshot);
    if (Object.keys(snapshot.tools).length === 0) refreshTools();
    return () => {
      subscribers.delete(setState);
    };
  }, []);
  return state;
}

export function toolStatusText(tool: ToolInfo | undefined, st: ToolInstallState | undefined): string {
  if (!tool) return '';
  if (st?.installing) return st.line || `Installing ${tool.name}...`;
  if (st?.result && !st.result.ok) return `Install failed: ${st.result.message}`;
  if (tool.installed) return `Installed · ${tool.path}`;
  const via = tool.installer === 'npm' ? 'npm (installs Node.js first if needed)' : tool.installer === 'winget' ? 'winget' : tool.installer === 'script' ? 'its official installer' : 'the official site';
  return `${tool.purpose} — not installed. Install with ${via}.`;
}

/**
 * Banner listing missing tools for a feature, each with an Install button and
 * live progress. Renders nothing when everything is installed.
 */
export const ToolSetupBanner: React.FC<{ ids: ToolId[]; showToast?: (msg: string) => void; title?: string }> = ({ ids, showToast, title }) => {
  const { tools, install } = useRequiredTools();
  const missing = ids.map((id) => tools[id]).filter((t): t is ToolInfo => !!t && !t.installed);
  if (missing.length === 0) return null;
  return (
    <div className="ray-settings-group" style={{ margin: '6px 6px 4px', padding: '8px 10px' }}>
      <div style={{ fontSize: 11, fontWeight: 600, opacity: 0.7, marginBottom: 6 }}>{title ?? 'Setup needed'}</div>
      {missing.map((t) => {
        const st = install[t.id];
        return (
          <div key={t.id} style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '3px 0' }}>
            {st?.installing ? <Loader2 size={14} className="ray-spin-icon" /> : <Download size={14} style={{ opacity: 0.7 }} />}
            <div style={{ flex: 1, minWidth: 0 }}>
              <div style={{ fontSize: 12.5, fontWeight: 500 }}>{t.name}</div>
              <div style={{ fontSize: 11, opacity: 0.6, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{toolStatusText(t, st)}</div>
            </div>
            {t.homepage && (
              <button className="ray-btn" style={{ height: 24, padding: '0 8px', fontSize: 11 }} onClick={() => callBridge('quicklinks.open', { url: t.homepage })} title="Learn more">
                <ExternalLink size={11} />
              </button>
            )}
            <button className="ray-btn" style={{ height: 24, padding: '0 10px', fontSize: 11 }} disabled={!!st?.installing || t.installer === 'manual'} onClick={() => installTool(t.id, showToast)}>
              {st?.installing ? 'Installing...' : 'Install'}
            </button>
          </div>
        );
      })}
    </div>
  );
};
