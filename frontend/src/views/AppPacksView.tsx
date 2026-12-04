import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Brain, CheckCircle2, CheckSquare, Code2, Copy, Download, ExternalLink, Film, Loader2,
  Package, RefreshCw, Shield, Sparkles, Square, Star, XCircle,
} from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';
import { APP_PACKS, AppPack, AppPackApp, installCommandFor } from '../data/appPacks';
import {
  cancelInstallQueue, installApps, isAppInstalled, refreshInstalled, useAppPackInstaller,
} from '../lib/appPackInstaller';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

const DEFAULT_SELECTION = new Set(APP_PACKS.flatMap((p) => p.apps.filter((a) => !a.optional).map((a) => a.key)));
let persistedSelection: Set<string> | null = null;
let persistedPackId = APP_PACKS[0].id;

function packIcon(pack: AppPack, size = 13) {
  const style = { color: pack.color };
  switch (pack.icon) {
    case 'code': return <Code2 size={size} style={style} />;
    case 'brain': return <Brain size={size} style={style} />;
    case 'check-square': return <CheckSquare size={size} style={style} />;
    case 'film': return <Film size={size} style={style} />;
    case 'shield': return <Shield size={size} style={style} />;
    default: return <Sparkles size={size} style={style} />;
  }
}

interface Row {
  app: AppPackApp;
  pack: AppPack;
}

export const AppPacksView: React.FC<Props> = ({ query, selectedIndex, setSelectedIndex, setActions, showToast }) => {
  const installer = useAppPackInstaller();
  const [packId, setPackIdState] = useState(persistedPackId);
  const [selection, setSelectionState] = useState<Set<string>>(() => persistedSelection ?? new Set(DEFAULT_SELECTION));
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const setPackId = useCallback((id: string) => {
    persistedPackId = id;
    setPackIdState(id);
    setSelectedIndex(0);
  }, [setSelectedIndex]);

  const setSelection = useCallback((next: Set<string>) => {
    persistedSelection = next;
    setSelectionState(next);
  }, []);

  useEffect(() => {
    if (!installer.installed && !installer.scanning) refreshInstalled(false);
  }, [installer.installed, installer.scanning]);

  const pack = APP_PACKS.find((p) => p.id === packId) ?? APP_PACKS[0];
  const q = query.trim().toLowerCase();

  const rows = useMemo<Row[]>(() => {
    if (!q) return pack.apps.map((app) => ({ app, pack }));
    const out: Row[] = [];
    for (const p of APP_PACKS) {
      const packHit = p.name.toLowerCase().includes(q);
      for (const app of p.apps) {
        if (packHit || app.name.toLowerCase().includes(q) || app.description.toLowerCase().includes(q) || (app.wingetId ?? '').toLowerCase().includes(q)) {
          out.push({ app, pack: p });
        }
      }
    }
    return out;
  }, [pack, q]);

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  // Tab / Shift+Tab cycles packs
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Tab' || e.ctrlKey || e.altKey) return;
      e.preventDefault();
      const idx = APP_PACKS.findIndex((p) => p.id === persistedPackId);
      const next = (idx + (e.shiftKey ? -1 : 1) + APP_PACKS.length) % APP_PACKS.length;
      setPackId(APP_PACKS[next].id);
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [setPackId]);

  // `installer` changes identity on every queue/scan update, so this recomputes installed state
  const pendingSelected = useMemo(
    () => rows.filter((r) => selection.has(r.app.key) && !isAppInstalled(r.app) && (r.app.wingetId || r.app.chocoId)).map((r) => r.app),
    [rows, selection, installer],
  );

  const toggle = useCallback((key: string) => {
    const next = new Set(selection);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    setSelection(next);
  }, [selection, setSelection]);

  const setAllVisible = useCallback((checked: boolean) => {
    const next = new Set(selection);
    for (const r of rows) {
      if (checked) next.add(r.app.key);
      else next.delete(r.app.key);
    }
    setSelection(next);
  }, [rows, selection, setSelection]);

  const runInstall = useCallback(async (apps: AppPackApp[]) => {
    if (installer.running) {
      showToast('An install queue is already running');
      return;
    }
    if (apps.length === 0) {
      showToast('Nothing to install: selected apps are already installed');
      return;
    }
    showToast(`Installing ${apps.length} app${apps.length === 1 ? '' : 's'}...`);
    const { ok, failed } = await installApps(apps);
    showToast(failed ? `Installed ${ok}, ${failed} failed` : `Installed ${ok} app${ok === 1 ? '' : 's'}`);
  }, [installer.running, showToast]);

  const current = rows[selectedIndex];

  useEffect(() => {
    const acts: ActionItem[] = [];
    if (current) {
      acts.push({
        id: 'toggle',
        title: selection.has(current.app.key) ? `Unselect ${current.app.name}` : `Select ${current.app.name}`,
        shortcut: ['↵'],
        icon: <CheckSquare size={14} />,
        onSelect: () => toggle(current.app.key),
      });
    }
    acts.push({
      id: 'install-selected',
      title: installer.running ? 'Installing...' : `Install ${pendingSelected.length} Selected App${pendingSelected.length === 1 ? '' : 's'}`,
      shortcut: ['Ctrl', '↵'],
      icon: <Download size={14} />,
      onSelect: () => runInstall(pendingSelected),
    });
    if (current && (current.app.wingetId || current.app.chocoId)) {
      acts.push({
        id: 'install-one',
        title: `Install Only ${current.app.name}`,
        shortcut: ['Ctrl', 'I'],
        icon: <Package size={14} />,
        onSelect: () => runInstall([current.app]),
      });
    }
    if (current?.app.homepage) {
      acts.push({
        id: 'homepage',
        title: 'Download from Official Site',
        shortcut: ['Ctrl', 'O'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: current.app.homepage }),
      });
    }
    if (current) {
      acts.push({
        id: 'copy-cmd',
        title: 'Copy Install Command',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: installCommandFor(current.app) });
          showToast('Install command copied');
        },
      });
    }
    acts.push(
      { id: 'select-all', title: 'Select All in List', shortcut: ['Ctrl', 'Shift', 'A'], icon: <CheckSquare size={14} />, onSelect: () => setAllVisible(true) },
      { id: 'select-none', title: 'Unselect All in List', shortcut: ['Ctrl', 'Shift', 'D'], icon: <Square size={14} />, onSelect: () => setAllVisible(false) },
      { id: 'rescan', title: 'Re-check Installed Apps', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => refreshInstalled(true) },
    );
    if (installer.running) {
      acts.push({ id: 'cancel', title: 'Cancel Remaining Installs', danger: true, icon: <XCircle size={14} />, onSelect: () => { cancelInstallQueue(); showToast('Will stop after the current app'); } });
    }
    setActions(acts);
  }, [current, selection, pendingSelected, installer.running, runInstall, setActions, setAllVisible, showToast, toggle]);

  const statusBadge = (app: AppPackApp) => {
    const st = installer.states[app.key];
    if (st?.status === 'installing') return <span className="ray-tag" style={{ background: 'rgba(59,130,246,0.2)', color: '#93C5FD', display: 'inline-flex', alignItems: 'center', gap: 4 }}><Loader2 size={10} style={{ animation: 'ray-spin 0.8s linear infinite' }} /> Installing</span>;
    if (st?.status === 'queued') return <span className="ray-tag">Queued</span>;
    if (st?.status === 'failed') return <span className="ray-tag" style={{ background: 'rgba(239,68,68,0.18)', color: '#FCA5A5' }}>Failed</span>;
    if (st?.status === 'skipped') return <span className="ray-tag">Skipped</span>;
    if (st?.status === 'installed') return <span className="ray-tag" style={{ background: 'rgba(16,185,129,0.18)', color: '#6EE7B7' }}>Just installed</span>;
    if (isAppInstalled(app)) return <span className="ray-tag" style={{ background: 'rgba(16,185,129,0.18)', color: '#6EE7B7' }}>Installed</span>;
    if (!installer.installed) return <span className="ray-tag" style={{ opacity: 0.6 }}>Checking...</span>;
    return null;
  };

  const doneCount = rows.filter((r) => isAppInstalled(r.app)).length;

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      <div style={{ display: 'flex', gap: 5, padding: '6px 12px', borderBottom: '1px solid var(--border-subtle)', flexWrap: 'wrap', alignItems: 'center', flexShrink: 0 }}>
        {APP_PACKS.map((p) => (
          <button
            key={p.id}
            className={`ray-btn ${!q && p.id === pack.id ? 'primary' : ''}`}
            style={{ height: 22, padding: '0 8px', fontSize: 11, display: 'inline-flex', alignItems: 'center', gap: 5 }}
            onClick={() => setPackId(p.id)}
            title={p.description}
          >
            {packIcon(p, 11)} {p.name}
          </button>
        ))}
        <span style={{ marginLeft: 'auto', fontSize: 10.5, color: 'var(--color-text-tertiary)' }}>Tab: next pack</span>
      </div>

      <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
        <div className="ray-split-left">
          <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <span>{q ? `Apps matching "${query.trim()}"` : `${pack.name}: ${pack.description}`}</span>
            <span style={{ fontWeight: 400 }}>{doneCount}/{rows.length} installed</span>
          </div>
          {rows.length === 0 && <div className="ray-empty"><Package size={26} opacity={0.45} /><div>No apps match "{query.trim()}"</div></div>}
          {rows.map((r, idx) => {
            const checked = selection.has(r.app.key);
            const inst = isAppInstalled(r.app);
            return (
              <div
                key={`${r.pack.id}:${r.app.key}`}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => { setSelectedIndex(idx); toggle(r.app.key); }}
              >
                <div className="ray-row-icon" style={{ opacity: inst ? 0.55 : 1 }}>
                  {inst ? <CheckCircle2 size={15} style={{ color: 'var(--green)' }} /> : checked ? <CheckSquare size={15} style={{ color: r.pack.color }} /> : <Square size={15} style={{ opacity: 0.6 }} />}
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{r.app.name}</span>
                  <span className="ray-row-subtitle">{r.app.description}</span>
                </div>
                <div className="ray-row-accessories">
                  {r.app.recommended && (
                    <span className="ray-tag" style={{ background: 'rgba(245,158,11,0.2)', color: '#FCD34D', display: 'inline-flex', alignItems: 'center', gap: 3 }}>
                      <Star size={9} /> Recommended
                    </span>
                  )}
                  {q && <span className="ray-tag">{r.pack.name}</span>}
                  {statusBadge(r.app)}
                </div>
              </div>
            );
          })}
        </div>

        <div className="ray-split-right">
          {current ? (
            <>
              <div className="ray-preview-body" style={{ overflowY: 'auto' }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 10 }}>
                  <span className="ray-cmd-badge" style={{ background: current.pack.color, width: 28, height: 28 }}>
                    <Package size={15} />
                  </span>
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontSize: 14, fontWeight: 600 }}>{current.app.name}</div>
                    <div style={{ fontSize: 11.5, color: 'var(--color-text-secondary)' }}>{current.app.description}</div>
                  </div>
                </div>
                {current.app.recommended && (
                  <div style={{ fontSize: 12, color: '#FCD34D', marginBottom: 10 }}>
                    Recommended download manager. Installs from winget; you can also grab it from the official site.
                  </div>
                )}
                {(() => {
                  const st = installer.states[current.app.key];
                  if (!st) return null;
                  return (
                    <div style={{ fontSize: 12, marginBottom: 10, color: st.status === 'failed' ? '#FCA5A5' : 'var(--color-text-secondary)' }}>
                      {st.message || (st.status === 'queued' ? 'Waiting in queue...' : '')}
                      {st.status === 'installing' && st.line && (
                        <pre style={{ margin: '6px 0 0', padding: '6px 8px', borderRadius: 6, background: 'rgba(255,255,255,0.05)', fontFamily: 'var(--font-mono)', fontSize: 10.5, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>{st.line}</pre>
                      )}
                    </div>
                  );
                })()}
                <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', marginBottom: 4 }}>Install Command</div>
                <pre style={{ margin: 0, padding: '8px 10px', borderRadius: 6, background: 'rgba(255,255,255,0.05)', fontFamily: 'var(--font-mono)', fontSize: 11, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                  {installCommandFor(current.app)}
                </pre>
                <div style={{ display: 'flex', gap: 6, marginTop: 12, flexWrap: 'wrap' }}>
                  <button
                    className="ray-btn primary"
                    style={{ height: 26, padding: '0 10px', fontSize: 11.5 }}
                    disabled={installer.running || pendingSelected.length === 0}
                    onClick={() => runInstall(pendingSelected)}
                  >
                    <Download size={11} /> {installer.running ? 'Installing...' : `Install ${pendingSelected.length} Selected`}
                  </button>
                  {current.app.homepage && (
                    <button className="ray-btn" style={{ height: 26, padding: '0 10px', fontSize: 11.5 }} onClick={() => callBridge('quicklinks.open', { url: current.app.homepage })}>
                      <ExternalLink size={11} /> Official Site
                    </button>
                  )}
                </div>
              </div>
              <div className="ray-preview-meta">
                <div className="ray-meta-row"><span className="ray-meta-label">Pack</span><span>{current.pack.name}</span></div>
                {current.app.wingetId && <div className="ray-meta-row"><span className="ray-meta-label">Winget ID</span><span>{current.app.wingetId}</span></div>}
                {current.app.chocoId && <div className="ray-meta-row"><span className="ray-meta-label">Choco fallback</span><span>{current.app.chocoId}</span></div>}
                <div className="ray-meta-row"><span className="ray-meta-label">Keys</span><span>Enter toggle · Ctrl+Enter install</span></div>
              </div>
            </>
          ) : (
            <div className="ray-empty">Select an app</div>
          )}
        </div>
      </div>
    </div>
  );
};
