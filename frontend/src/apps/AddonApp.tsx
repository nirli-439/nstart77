import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Activity, ArrowDown, ArrowUp, Clipboard, Cpu, ExternalLink, FolderOpen, Layers, MemoryStick, RefreshCw, Search, Skull } from 'lucide-react';
import { BootstrapData, callBridge, onBridgeEvent } from '../lib/bridge';
import { applyThemeToDocument, resolveEffectiveThemeId } from '../lib/themes';
import { ActionItem, ActionPanel } from '../components/ActionPanel';
import { Shortcut } from '../components/Keycap';
import { ClipboardHistoryView } from '../views/ClipboardHistoryView';
import { addonCall } from '../lib/addons';

/** Standalone add-on windows (host: AddonWindow.cs) at #/addon/<id>. */

function useWindowSettings(): Record<string, string> {
  const [settings, setSettings] = useState<Record<string, string>>({});
  useEffect(() => {
    callBridge<BootstrapData>('bootstrap.get').then((b) => {
      setSettings(b.settings);
      applyThemeToDocument(resolveEffectiveThemeId(b.settings, b.systemAppearance ?? 'dark'), b.customThemes, b.settings.interfaceSize ?? 'medium');
      const off = onBridgeEvent<{ all: Record<string, string>; systemAppearance?: 'dark' | 'light' }>('settings:changed', (p) => {
        if (!p?.all) return;
        setSettings(p.all);
        applyThemeToDocument(resolveEffectiveThemeId(p.all, p.systemAppearance ?? b.systemAppearance ?? 'dark'), b.customThemes, p.all.interfaceSize ?? 'medium');
      });
      return off;
    }).catch(() => {});
  }, []);
  return settings;
}

function matchesShortcut(e: KeyboardEvent | React.KeyboardEvent, shortcut?: string[]): boolean {
  if (!shortcut || shortcut.length === 0) return false;
  const needCtrl = shortcut.includes('Ctrl');
  const needShift = shortcut.includes('Shift');
  const needAlt = shortcut.includes('Alt');
  if (e.ctrlKey !== needCtrl || e.shiftKey !== needShift || e.altKey !== needAlt || e.metaKey) return false;
  const k = shortcut[shortcut.length - 1];
  const target = k === '↵' || k === 'Enter' ? 'enter' : k === 'Del' ? 'delete' : k.toLowerCase();
  return e.key.toLowerCase() === target;
}

const hideSelf = (id: string) => { callBridge('addons.hide', { id }); };

function Toast({ msg }: { msg: string }) {
  if (!msg) return null;
  return (
    <div style={{ position: 'absolute', left: '50%', bottom: 52, transform: 'translateX(-50%)', background: 'var(--window-bg-secondary, #2a2a30)', border: '1px solid var(--fg-10)', padding: '7px 14px', borderRadius: 8, fontSize: 12, boxShadow: '0 6px 24px rgba(0,0,0,0.35)', zIndex: 50, maxWidth: '80%' }}>
      {msg}
    </div>
  );
}

function useToast(): [string, (m: string) => void] {
  const [msg, setMsg] = useState('');
  const t = useRef<number>();
  const show = useCallback((m: string) => {
    setMsg(m);
    window.clearTimeout(t.current);
    t.current = window.setTimeout(() => setMsg(''), 2600);
  }, []);
  return [msg, show];
}

function Footer({ title, icon, actions, onOpenActions }: { title: string; icon: React.ReactNode; actions: ActionItem[]; onOpenActions: () => void }) {
  const primary = actions[0];
  return (
    <div className="ray-footer">
      <div className="ray-footer-left">
        <span className="ray-brand-dot">{icon}</span>
        <span>{title}</span>
      </div>
      <div className="ray-footer-right">
        {primary && (
          <button className="ray-action-trigger" onClick={() => primary.onSelect()}>
            {primary.title} {primary.shortcut && <Shortcut keys={primary.shortcut} />}
          </button>
        )}
        {actions.length > 1 && (
          <>
            <span className="ray-footer-divider" />
            <button className="ray-action-trigger" onClick={onOpenActions}>
              Actions <Shortcut keys={['Ctrl', 'K']} />
            </button>
          </>
        )}
      </div>
    </div>
  );
}

// ======================================================================= Clipboard Manager

function ClipboardWindow() {
  const settings = useWindowSettings();
  const [query, setQuery] = useState('');
  const [filter, setFilter] = useState('all');
  const [selected, setSelected] = useState(0);
  const [actions, setActions] = useState<ActionItem[]>([]);
  const [panel, setPanel] = useState(false);
  const [toast, showToast] = useToast();
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    document.title = 'Clipboard Manager';
    const focus = () => window.setTimeout(() => inputRef.current?.focus(), 30);
    focus();
    const off = onBridgeEvent('addon:shown', () => { setQuery(''); setSelected(0); setPanel(false); focus(); });
    window.addEventListener('focus', focus);
    return () => { off(); window.removeEventListener('focus', focus); };
  }, []);

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (panel) return;
    if (e.key === 'Escape') {
      e.preventDefault();
      if (query) setQuery('');
      else hideSelf('clipboard-manager');
      return;
    }
    if (e.key === 'ArrowDown') { e.preventDefault(); setSelected((s) => s + 1); return; }
    if (e.key === 'ArrowUp') { e.preventDefault(); setSelected((s) => Math.max(0, s - 1)); return; }
    if (e.ctrlKey && e.key.toLowerCase() === 'k') { e.preventDefault(); if (actions.length) setPanel(true); return; }
    for (const a of actions) {
      if (matchesShortcut(e, a.shortcut)) { e.preventDefault(); a.onSelect(); return; }
    }
  };

  return (
    <div className="ray-shell addon-shell" onKeyDown={onKeyDown}>
      <div className="ray-header">
        <Search size={16} style={{ color: 'var(--color-text-tertiary)', flexShrink: 0 }} />
        <input
          ref={inputRef}
          className="ray-search-input"
          placeholder="Search your clipboard history..."
          value={query}
          onChange={(e) => { setQuery(e.target.value); setSelected(0); }}
          spellCheck={false}
        />
        <select className="ray-header-filter" value={filter} onChange={(e) => { setFilter(e.target.value); setSelected(0); }}>
          <option value="all">All Types</option>
          <option value="text">Text</option>
          <option value="image">Images Only</option>
          <option value="link">Links</option>
          <option value="color">Colors</option>
          <option value="files">Files</option>
          <option value="pinned">Pinned</option>
        </select>
      </div>
      <ClipboardHistoryView
        query={query}
        filterKind={filter}
        selectedIndex={selected}
        setSelectedIndex={setSelected}
        setActions={setActions}
        showToast={showToast}
        timeFormat={settings.timeFormat === '12h' ? '12h' : '24h'}
        surface="addon"
      />
      <Footer title="Clipboard Manager" icon={<Clipboard size={10} />} actions={actions} onOpenActions={() => setPanel(true)} />
      <ActionPanel open={panel} actions={actions} onClose={() => { setPanel(false); inputRef.current?.focus(); }} />
      <Toast msg={toast} />
    </div>
  );
}

// ======================================================================= Task Manager

interface Proc {
  pid: number;
  name: string;
  title: string;
  cpu: number;
  memoryMb: number;
  threads: number;
  path: string;
  isApp: boolean;
  accessDenied: boolean;
}

interface Snapshot {
  processes: Proc[];
  cpuTotal: number;
  cores: number;
  memTotalGb: number;
  memUsedGb: number;
  memPercent: number;
  processCount: number;
  threadCount: number;
  uptime: string;
  machine: string;
}

interface Row {
  key: string;
  name: string;
  title: string;
  pids: number[];
  cpu: number;
  memoryMb: number;
  threads: number;
  path: string;
  isApp: boolean;
  count: number;
}

type SortKey = 'name' | 'cpu' | 'memoryMb' | 'pid' | 'threads';

const fmtMem = (mb: number) => (mb >= 1024 ? `${(mb / 1024).toFixed(1)} GB` : `${mb.toFixed(mb >= 100 ? 0 : 1)} MB`);

function heat(value: number, max: number): string {
  const t = Math.min(1, value / max);
  if (t < 0.02) return 'transparent';
  return `rgba(245, 158, 11, ${0.08 + t * 0.32})`;
}

function Sparkline({ values, color, max = 100 }: { values: number[]; color: string; max?: number }) {
  const w = 300;
  const h = 70;
  if (values.length < 2) return <svg width="100%" height={h} viewBox={`0 0 ${w} ${h}`} preserveAspectRatio="none" />;
  const step = w / (60 - 1);
  const offset = (60 - values.length) * step;
  const pts = values.map((v, i) => `${(offset + i * step).toFixed(1)},${(h - (Math.min(v, max) / max) * (h - 4) - 2).toFixed(1)}`);
  return (
    <svg width="100%" height={h} viewBox={`0 0 ${w} ${h}`} preserveAspectRatio="none" style={{ display: 'block' }}>
      <polygon points={`${offset.toFixed(1)},${h} ${pts.join(' ')} ${w},${h}`} fill={color} opacity={0.16} />
      <polyline points={pts.join(' ')} fill="none" stroke={color} strokeWidth={1.6} vectorEffect="non-scaling-stroke" />
    </svg>
  );
}

function TaskManagerWindow() {
  useWindowSettings();
  const [snap, setSnap] = useState<Snapshot | null>(null);
  const [tab, setTab] = useState<'processes' | 'performance'>('processes');
  const [query, setQuery] = useState('');
  const [group, setGroup] = useState(true);
  const [sort, setSort] = useState<{ key: SortKey; desc: boolean }>({ key: 'cpu', desc: true });
  const [selectedKey, setSelectedKey] = useState<string>('');
  const [panel, setPanel] = useState(false);
  const [paused, setPaused] = useState(false);
  const [cpuHist, setCpuHist] = useState<number[]>([]);
  const [memHist, setMemHist] = useState<number[]>([]);
  const [toast, showToast] = useToast();
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  const load = useCallback(async () => {
    const s = await callBridge<Snapshot>('taskmgr.snapshot').catch(() => null);
    if (!s || !Array.isArray(s.processes)) return;
    setSnap(s);
    setCpuHist((h) => [...h.slice(-59), s.cpuTotal]);
    setMemHist((h) => [...h.slice(-59), s.memPercent]);
  }, []);

  useEffect(() => {
    document.title = 'Task Manager';
    load();
    const off = onBridgeEvent('addon:shown', () => { load(); window.setTimeout(() => inputRef.current?.focus(), 30); });
    window.setTimeout(() => inputRef.current?.focus(), 50);
    return off;
  }, [load]);

  useEffect(() => {
    if (paused) return;
    const t = window.setInterval(() => { if (!document.hidden) load(); }, 2000);
    return () => window.clearInterval(t);
  }, [paused, load]);

  const rows: Row[] = useMemo(() => {
    if (!snap) return [];
    const q = query.trim().toLowerCase();
    const procs = snap.processes.filter((p) => !q || p.name.toLowerCase().includes(q) || p.title.toLowerCase().includes(q) || String(p.pid).includes(q));
    let list: Row[];
    if (group) {
      const map = new Map<string, Row>();
      for (const p of procs) {
        const key = p.name.toLowerCase();
        const r = map.get(key);
        if (r) {
          r.pids.push(p.pid); r.cpu += p.cpu; r.memoryMb += p.memoryMb; r.threads += p.threads; r.count++;
          if (!r.title && p.title) r.title = p.title;
          if (!r.path && p.path) r.path = p.path;
          r.isApp = r.isApp || p.isApp;
        } else {
          map.set(key, { key, name: p.name, title: p.title, pids: [p.pid], cpu: p.cpu, memoryMb: p.memoryMb, threads: p.threads, path: p.path, isApp: p.isApp, count: 1 });
        }
      }
      list = [...map.values()];
    } else {
      list = procs.map((p) => ({ key: String(p.pid), name: p.name, title: p.title, pids: [p.pid], cpu: p.cpu, memoryMb: p.memoryMb, threads: p.threads, path: p.path, isApp: p.isApp, count: 1 }));
    }
    const dir = sort.desc ? -1 : 1;
    list.sort((a, b) => {
      const av = sort.key === 'name' ? a.name.toLowerCase() : sort.key === 'pid' ? a.pids[0] : a[sort.key];
      const bv = sort.key === 'name' ? b.name.toLowerCase() : sort.key === 'pid' ? b.pids[0] : b[sort.key];
      if (av < bv) return -1 * dir;
      if (av > bv) return 1 * dir;
      return a.name.localeCompare(b.name);
    });
    return list;
  }, [snap, query, group, sort]);

  const selIndex = Math.max(0, rows.findIndex((r) => r.key === selectedKey));
  const current = rows.length ? rows[Math.min(selIndex, rows.length - 1)] : undefined;

  useEffect(() => {
    if (!current) return;
    listRef.current?.querySelector(`[data-key="${CSS.escape(current.key)}"]`)?.scrollIntoView({ block: 'nearest' });
  }, [current?.key]); // eslint-disable-line react-hooks/exhaustive-deps

  const endTask = useCallback(async (r: Row, tree: boolean) => {
    let ok = 0;
    let lastMsg = '';
    for (const pid of r.pids) {
      const res = await addonCall('taskmgr.endTask', { pid, tree });
      if (res.ok) ok++;
      lastMsg = res.message;
    }
    showToast(r.pids.length > 1 ? `Ended ${ok} of ${r.pids.length} ${r.name} processes${ok < r.pids.length ? ` (${lastMsg})` : ''}` : lastMsg);
    load();
  }, [load, showToast]);

  const actions: ActionItem[] = useMemo(() => {
    const base: ActionItem[] = [];
    if (current) {
      base.push(
        { id: 'end', title: current.count > 1 ? `End Task (${current.count} processes)` : 'End Task', shortcut: ['Del'], danger: true, icon: <Skull size={14} />, onSelect: () => { endTask(current, false); } },
        { id: 'end-tree', title: 'End Process Tree', shortcut: ['Shift', 'Del'], danger: true, icon: <Layers size={14} />, onSelect: () => { endTask(current, true); } },
        { id: 'open-loc', title: 'Open File Location', shortcut: ['Ctrl', 'O'], icon: <FolderOpen size={14} />, onSelect: async () => { const r = await addonCall('taskmgr.openLocation', { pid: current.pids[0] }); if (!r.ok && r.message) showToast(r.message); } },
        { id: 'copy-name', title: 'Copy Process Name', shortcut: ['Ctrl', 'C'], icon: <Activity size={14} />, onSelect: () => { callBridge('clipboard.copyText', { text: current.name }); showToast(`Copied ${current.name}`); } },
      );
    }
    base.push(
      { id: 'refresh', title: 'Refresh Now', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => { load(); } },
      { id: 'group', title: group ? 'Show Every Process' : 'Group by App', shortcut: ['Ctrl', 'G'], icon: <Layers size={14} />, onSelect: () => setGroup((g) => !g) },
      { id: 'pause', title: paused ? 'Resume Live Updates' : 'Pause Live Updates', shortcut: ['Ctrl', 'P'], icon: <RefreshCw size={14} />, onSelect: () => setPaused((p) => !p) },
      { id: 'windows-tm', title: 'Open Windows Task Manager', shortcut: ['Ctrl', 'Shift', 'T'], icon: <ExternalLink size={14} />, onSelect: () => { callBridge('taskmgr.openWindows'); } },
    );
    return base;
  }, [current, group, paused, endTask, load, showToast]);

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (panel) return;
    if (e.key === 'Escape') {
      e.preventDefault();
      if (query) setQuery('');
      else hideSelf('task-manager');
      return;
    }
    if (e.ctrlKey && e.key === 'Tab') { e.preventDefault(); setTab((t) => (t === 'processes' ? 'performance' : 'processes')); return; }
    if (tab === 'processes' && rows.length) {
      const move = (d: number) => { const i = Math.min(rows.length - 1, Math.max(0, selIndex + d)); setSelectedKey(rows[i].key); };
      if (e.key === 'ArrowDown') { e.preventDefault(); move(1); return; }
      if (e.key === 'ArrowUp') { e.preventDefault(); move(-1); return; }
      if (e.key === 'PageDown') { e.preventDefault(); move(12); return; }
      if (e.key === 'PageUp') { e.preventDefault(); move(-12); return; }
      if (e.key === 'Enter') { e.preventDefault(); setPanel(true); return; }
    }
    if (e.ctrlKey && e.key.toLowerCase() === 'k') { e.preventDefault(); setPanel(true); return; }
    // Ctrl+C copies text normally when there's a selection in the search box.
    if (e.ctrlKey && e.key.toLowerCase() === 'c' && (window.getSelection()?.toString() ?? '')) return;
    // Delete edits the search text while there is some; it only ends a task when the box is empty.
    if (e.key === 'Delete' && query && e.target instanceof HTMLInputElement) return;
    for (const a of actions) {
      if (matchesShortcut(e, a.shortcut)) { e.preventDefault(); a.onSelect(); return; }
    }
  };

  const header = (key: SortKey, label: string, align: 'left' | 'right' = 'right', width?: number) => (
    <div
      className="tm-th"
      style={{ textAlign: align, width, flex: width ? undefined : 1, justifyContent: align === 'right' ? 'flex-end' : 'flex-start' }}
      onClick={() => setSort((s) => ({ key, desc: s.key === key ? !s.desc : key !== 'name' }))}
    >
      {label}
      {sort.key === key && (sort.desc ? <ArrowDown size={11} /> : <ArrowUp size={11} />)}
    </div>
  );

  const maxMem = snap ? Math.max(512, ...rows.slice(0, 50).map((r) => r.memoryMb)) : 1;

  return (
    <div className="ray-shell addon-shell" onKeyDown={onKeyDown}>
      <div className="ray-header">
        <Search size={16} style={{ color: 'var(--color-text-tertiary)', flexShrink: 0 }} />
        <input
          ref={inputRef}
          className="ray-search-input"
          placeholder={tab === 'processes' ? 'Search processes by name, window title or PID...' : 'Performance'}
          value={query}
          onChange={(e) => { setQuery(e.target.value); setTab('processes'); }}
          spellCheck={false}
        />
        <div className="tm-tabs">
          <button className={`tm-tab ${tab === 'processes' ? 'is-active' : ''}`} onClick={() => setTab('processes')}>Processes</button>
          <button className={`tm-tab ${tab === 'performance' ? 'is-active' : ''}`} onClick={() => setTab('performance')}>Performance</button>
        </div>
      </div>

      {snap && (
        <div className="tm-summary">
          <span><Cpu size={12} /> CPU <b>{snap.cpuTotal.toFixed(0)}%</b></span>
          <span><MemoryStick size={12} /> Memory <b>{snap.memPercent}%</b> <span className="tm-dim">({snap.memUsedGb} / {snap.memTotalGb} GB)</span></span>
          <span className="tm-dim">{snap.processCount} processes · {snap.threadCount.toLocaleString()} threads · up {snap.uptime}</span>
          {paused && <span style={{ color: '#F59E0B' }}>Paused</span>}
        </div>
      )}

      {tab === 'processes' ? (
        <div className="tm-table">
          <div className="tm-thead">
            {header('name', group ? 'Name' : 'Name', 'left')}
            {!group && header('pid', 'PID', 'right', 70)}
            {header('cpu', 'CPU', 'right', 80)}
            {header('memoryMb', 'Memory', 'right', 100)}
            {header('threads', 'Threads', 'right', 80)}
          </div>
          <div className="tm-tbody" ref={listRef}>
            {!snap && <div className="ray-empty"><Activity size={24} opacity={0.4} /><div>Loading processes...</div></div>}
            {rows.map((r) => (
              <div
                key={r.key}
                data-key={r.key}
                className={`tm-tr ${current?.key === r.key ? 'is-selected' : ''}`}
                onClick={() => setSelectedKey(r.key)}
                onDoubleClick={() => { setSelectedKey(r.key); setPanel(true); }}
                onContextMenu={(e) => { e.preventDefault(); setSelectedKey(r.key); setPanel(true); }}
              >
                <div className="tm-td tm-name" style={{ flex: 1 }}>
                  <span className={`tm-dot ${r.isApp ? 'is-app' : ''}`} />
                  <span className="tm-proc">{r.name}{r.count > 1 ? <span className="tm-dim"> ({r.count})</span> : null}</span>
                  {r.title && <span className="tm-title">{r.title}</span>}
                </div>
                {!group && <div className="tm-td" style={{ width: 70 }}>{r.pids[0]}</div>}
                <div className="tm-td" style={{ width: 80, background: heat(r.cpu, 50) }}>{r.cpu.toFixed(1)}%</div>
                <div className="tm-td" style={{ width: 100, background: heat(r.memoryMb, maxMem) }}>{fmtMem(r.memoryMb)}</div>
                <div className="tm-td tm-dim" style={{ width: 80 }}>{r.threads}</div>
              </div>
            ))}
            {snap && rows.length === 0 && <div className="ray-empty"><Search size={22} opacity={0.4} /><div>No process matches "{query}"</div></div>}
          </div>
        </div>
      ) : (
        <div className="tm-perf">
          <div className="tm-card">
            <div className="tm-card-head"><Cpu size={14} /> CPU <b>{snap?.cpuTotal.toFixed(0) ?? 0}%</b><span className="tm-dim">{snap?.cores} logical processors</span></div>
            <Sparkline values={cpuHist} color="#38BDF8" />
          </div>
          <div className="tm-card">
            <div className="tm-card-head"><MemoryStick size={14} /> Memory <b>{snap?.memPercent ?? 0}%</b><span className="tm-dim">{snap?.memUsedGb} of {snap?.memTotalGb} GB in use</span></div>
            <Sparkline values={memHist} color="#A78BFA" />
          </div>
          <div className="tm-card tm-top">
            <div className="tm-card-head">Top CPU right now</div>
            {[...(snap?.processes ?? [])].sort((a, b) => b.cpu - a.cpu).slice(0, 5).map((p) => (
              <div key={p.pid} className="tm-top-row"><span>{p.name}</span><span className="tm-dim">{p.cpu.toFixed(1)}%</span></div>
            ))}
          </div>
          <div className="tm-card tm-top">
            <div className="tm-card-head">Top memory</div>
            {[...(snap?.processes ?? [])].sort((a, b) => b.memoryMb - a.memoryMb).slice(0, 5).map((p) => (
              <div key={p.pid} className="tm-top-row"><span>{p.name}</span><span className="tm-dim">{fmtMem(p.memoryMb)}</span></div>
            ))}
          </div>
        </div>
      )}

      <Footer title={snap ? `Task Manager · ${snap.machine}` : 'Task Manager'} icon={<Activity size={10} />} actions={actions} onOpenActions={() => setPanel(true)} />
      <ActionPanel open={panel} actions={actions} onClose={() => { setPanel(false); inputRef.current?.focus(); }} />
      <Toast msg={toast} />
    </div>
  );
}

export const AddonApp: React.FC = () => {
  const id = (window.location.hash.split('/')[2] || '').split('?')[0];
  if (id === 'clipboard-manager') return <ClipboardWindow />;
  if (id === 'task-manager') return <TaskManagerWindow />;
  return <div style={{ padding: 24 }}>Unknown add-on: {id}</div>;
};
