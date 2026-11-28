import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Copy, FileEdit, RefreshCw, Terminal } from 'lucide-react';
import { callBridge, SshHostInfo } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const SshHostsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [hosts, setHosts] = useState<SshHostInfo[]>([]);
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const list = await callBridge<SshHostInfo[]>('ssh.list');
      setHosts(Array.isArray(list) ? list : []);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return hosts;
    return hosts.filter(
      (h) =>
        h.alias.toLowerCase().includes(q) ||
        h.hostName.toLowerCase().includes(q) ||
        h.user.toLowerCase().includes(q),
    );
  }, [hosts, query]);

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
      {
        id: 'edit-config',
        title: 'Edit ~/.ssh/config',
        shortcut: ['Ctrl', 'E'],
        icon: <FileEdit size={14} />,
        onSelect: () => callBridge('ssh.openConfig'),
      },
      {
        id: 'refresh',
        title: 'Reload SSH Config',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
    ];
    if (!current) {
      const q = query.trim();
      setActions(
        q
          ? [
              {
                id: 'direct-ssh',
                title: `Connect via SSH: ssh ${q}`,
                shortcut: ['↵'],
                icon: <Terminal size={14} />,
                onSelect: () => callBridge('ssh.connect', { alias: q }),
              },
              ...base,
            ]
          : base,
      );
      return;
    }
    setActions([
      {
        id: 'connect',
        title: `Connect to ${current.alias} in Terminal`,
        shortcut: ['↵'],
        icon: <Terminal size={14} />,
        onSelect: () => callBridge('ssh.connect', { alias: current.alias }),
      },
      {
        id: 'copy-ssh',
        title: `Copy "ssh ${current.alias}"`,
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `ssh ${current.alias}` });
          showToast(`Copied: ssh ${current.alias}`);
        },
      },
      ...base,
    ]);
  }, [current, query, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span>SSH Hosts (~/.ssh/config)</span>
        <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => callBridge('ssh.openConfig')}>
          <FileEdit size={11} /> Edit Config
        </button>
      </div>
      {loading && hosts.length === 0 ? (
        <div className="ray-empty">Loading ~/.ssh/config...</div>
      ) : filtered.length === 0 ? (
        <div className="ray-empty">
          <Terminal size={26} opacity={0.45} />
          <div>{query.trim() ? `Press Enter to run "ssh ${query.trim()}"` : 'No hosts in ~/.ssh/config yet — click Edit Config to add servers'}</div>
        </div>
      ) : (
        filtered.map((h, idx) => (
          <div
            key={h.alias}
            ref={(el) => { rowRefs.current[idx] = el; }}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => callBridge('ssh.connect', { alias: h.alias })}
          >
            <div className="ray-row-icon"><Terminal size={15} style={{ color: 'var(--green)' }} /></div>
            <div className="ray-row-main">
              <span className="ray-row-title">{h.alias}</span>
              <span className="ray-row-subtitle">{h.user ? `${h.user}@` : ''}{h.hostName || h.alias}{h.port && h.port !== '22' ? `:${h.port}` : ''}</span>
            </div>
            <span className="ray-tag">SSH</span>
          </div>
        ))
      )}
    </div>
  );
};
