import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Copy, Play, RefreshCw, RotateCcw, Server, Square } from 'lucide-react';
import { callBridge, WindowsServiceInfo } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const WindowsServicesView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [services, setServices] = useState<WindowsServiceInfo[]>([]);
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const list = await callBridge<WindowsServiceInfo[]>('services.list');
      setServices(Array.isArray(list) ? list : []);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return services;
    return services.filter(
      (s) =>
        s.displayName.toLowerCase().includes(q) ||
        s.name.toLowerCase().includes(q) ||
        s.status.toLowerCase().includes(q),
    );
  }, [services, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = filtered[selectedIndex];

  const control = useCallback(
    async (svc: WindowsServiceInfo, action: 'start' | 'stop' | 'restart') => {
      showToast(`${action[0].toUpperCase() + action.slice(1)}ing ${svc.displayName}...`);
      const res = await callBridge<{ ok: boolean; message: string }>('services.control', { name: svc.name, action });
      if (res?.message) showToast(res.message);
      await load();
    },
    [load, showToast],
  );

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'refresh',
        title: 'Refresh Services',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    const isRunning = current.status.toLowerCase() === 'running';
    setActions([
      isRunning
        ? {
            id: 'restart',
            title: `Restart ${current.name}`,
            shortcut: ['↵'],
            icon: <RotateCcw size={14} />,
            onSelect: () => control(current, 'restart'),
          }
        : {
            id: 'start',
            title: `Start ${current.name}`,
            shortcut: ['↵'],
            icon: <Play size={14} />,
            onSelect: () => control(current, 'start'),
          },
      ...(isRunning
        ? [
            {
              id: 'stop',
              title: `Stop ${current.name}`,
              shortcut: ['Ctrl', 'X'],
              danger: true,
              icon: <Square size={14} />,
              onSelect: () => control(current, 'stop'),
            },
          ]
        : []),
      {
        id: 'copy-name',
        title: `Copy Service Name (${current.name})`,
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.name });
          showToast(`Copied ${current.name}`);
        },
      },
      ...base,
    ]);
  }, [current, control, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
        <span>Windows Services</span>
        <span style={{ opacity: 0.6, fontWeight: 400 }}>{filtered.length} services</span>
      </div>
      {loading && services.length === 0 ? (
        <div className="ray-empty">
          <Server size={26} opacity={0.45} />
          <div>Loading Windows Services...</div>
        </div>
      ) : filtered.length === 0 ? (
        <div className="ray-empty">No services match "{query}"</div>
      ) : (
        filtered.slice(0, 120).map((s, idx) => {
          const running = s.status.toLowerCase() === 'running';
          return (
            <div
              key={s.name}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
            >
              <div className="ray-row-icon">
                <Server size={14} style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }} />
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title">{s.displayName}</span>
                <span className="ray-row-subtitle">{s.name} · {s.startType}</span>
              </div>
              <span className="ray-tag" style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }}>
                {s.status}
              </span>
            </div>
          );
        })
      )}
    </div>
  );
};
