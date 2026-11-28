import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Copy, FolderOpen, RefreshCw, Variable } from 'lucide-react';
import { callBridge, EnvVarInfo } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const EnvExplorerView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [vars, setVars] = useState<EnvVarInfo[]>([]);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    const list = await callBridge<EnvVarInfo[]>('env.list');
    setVars(Array.isArray(list) ? list : []);
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return vars;
    return vars.filter(
      (v) =>
        v.name.toLowerCase().includes(q) ||
        v.value.toLowerCase().includes(q) ||
        v.scope.toLowerCase().includes(q) ||
        (q === 'missing' && v.isPathEntry && v.pathExists === false),
    );
  }, [vars, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = filtered[selectedIndex];

  useEffect(() => {
    const base: ActionItem[] = [
      { id: 'refresh', title: 'Reload Environment Variables', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => load() },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'copy-val',
        title: 'Copy Value',
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.value });
          showToast(`Copied ${current.name}`);
        },
      },
      ...(current.isPathEntry && current.pathExists
        ? [
            {
              id: 'open-dir',
              title: 'Open Folder in Explorer',
              shortcut: ['Ctrl', 'E'],
              icon: <FolderOpen size={14} />,
              onSelect: () => callBridge('files.open', { path: current.value }),
            },
          ]
        : []),
      ...base,
    ]);
  }, [current, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
        <span>Environment Variables &amp; PATH Entries</span>
        <span style={{ opacity: 0.6, fontWeight: 400 }}>{filtered.length} entries</span>
      </div>
      {filtered.map((v, idx) => (
        <div
          key={`${v.scope}-${v.name}-${v.value}-${idx}`}
          ref={(el) => { rowRefs.current[idx] = el; }}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
          onDoubleClick={async () => {
            await callBridge('clipboard.copyText', { text: v.value });
            showToast(`Copied ${v.name}`);
          }}
        >
          <div className="ray-row-icon">
            {v.isPathEntry && v.pathExists === false ? (
              <AlertTriangle size={14} style={{ color: 'var(--red)' }} />
            ) : (
              <Variable size={14} style={{ color: v.isPathEntry ? 'var(--blue)' : 'var(--accent)' }} />
            )}
          </div>
          <div className="ray-row-main">
            <span className="ray-row-title" style={{ fontFamily: 'var(--font-mono)', fontSize: 12.5 }}>
              {v.isPathEntry ? v.value : v.name}
            </span>
            <span className="ray-row-subtitle" style={{ fontSize: 11 }}>
              {v.isPathEntry ? (v.pathExists ? v.name : `${v.name} — Missing Directory!`) : v.value}
            </span>
          </div>
          <span className="ray-tag" style={v.pathExists === false ? { color: 'var(--red)' } : undefined}>
            {v.pathExists === false ? 'Broken PATH' : v.scope}
          </span>
        </div>
      ))}
    </div>
  );
};
