import React, { useEffect, useMemo, useState } from 'react';
import { Activity, Copy, RefreshCw, Skull } from 'lucide-react';
import { callBridge, ProcessInfo } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const ProcessManagerView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [procs, setProcs] = useState<ProcessInfo[]>([]);

  const load = async () => {
    setProcs(await callBridge<ProcessInfo[]>('system.processes'));
  };

  useEffect(() => {
    load();
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return procs;
    return procs.filter(
      (p) =>
        p.name.toLowerCase().includes(q) ||
        String(p.pid).includes(q) ||
        (p.windowTitle ?? '').toLowerCase().includes(q)
    );
  }, [procs, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'refresh',
        title: 'Refresh Process List',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'kill',
        title: `Kill ${current.name} (PID ${current.pid})`,
        shortcut: ['↵'],
        danger: true,
        icon: <Skull size={14} />,
        onSelect: async () => {
          const ok = await callBridge<boolean>('system.killProcess', { pid: current.pid });
          showToast(ok ? `Killed ${current.name}` : `Could not kill ${current.name} (Access Denied)`);
          await load();
        },
      },
      {
        id: 'copy-pid',
        title: 'Copy PID',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: String(current.pid) });
          showToast(`Copied PID ${current.pid}`);
        },
      },
      ...base,
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {filtered.map((p, idx) => (
        <div
          key={p.pid}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
        >
          <div className="ray-row-icon"><Activity size={14} /></div>
          <div className="ray-row-main">
            <span className="ray-row-title">{p.name}</span>
            {p.windowTitle && <span className="ray-row-subtitle">{p.windowTitle}</span>}
          </div>
          <div className="ray-row-accessories">
            <span className="ray-tag">PID {p.pid}</span>
            <span className="ray-tag accent">{p.memoryMb.toFixed(0)} MB</span>
          </div>
        </div>
      ))}
    </div>
  );
};
