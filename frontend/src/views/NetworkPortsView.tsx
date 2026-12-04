import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Copy, ExternalLink, Globe, Network, RefreshCw, Skull, Wifi } from 'lucide-react';
import { callBridge, NetworkInterfaceInfo, NetworkPortInfo } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const NetworkPortsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [ports, setPorts] = useState<NetworkPortInfo[]>([]);
  const [interfaces, setInterfaces] = useState<NetworkInterfaceInfo[]>([]);
  const [publicIp, setPublicIp] = useState<string>('');
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const ov = await callBridge<{ ports: NetworkPortInfo[]; interfaces: NetworkInterfaceInfo[] }>('network.overview');
      setPorts(ov?.ports ?? []);
      setInterfaces(ov?.interfaces ?? []);
    } finally {
      setLoading(false);
    }
    callBridge<string>('network.publicIp').then((ip) => {
      if (ip) setPublicIp(ip);
    }).catch(() => {});
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return ports;
    return ports.filter(
      (p) =>
        String(p.localPort).includes(q) ||
        p.processName.toLowerCase().includes(q) ||
        p.protocol.toLowerCase().includes(q) ||
        p.localAddress.toLowerCase().includes(q) ||
        String(p.pid).includes(q),
    );
  }, [ports, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = filtered[selectedIndex];
  const primaryLocalIp = interfaces.find((i) => i.status === 'Up' && i.ipv4)?.ipv4 ?? '';

  useEffect(() => {
    const base: ActionItem[] = [
      ...(primaryLocalIp
        ? [
            {
              id: 'copy-local-ip',
              title: `Copy Local IP (${primaryLocalIp})`,
              shortcut: ['Ctrl', 'L'],
              icon: <Wifi size={14} />,
              onSelect: async () => {
                await callBridge('clipboard.copyText', { text: primaryLocalIp });
                showToast(`Copied Local IP ${primaryLocalIp}`);
              },
            },
          ]
        : []),
      ...(publicIp
        ? [
            {
              id: 'copy-pub-ip',
              title: `Copy Public IP (${publicIp})`,
              shortcut: ['Ctrl', 'I'],
              icon: <Globe size={14} />,
              onSelect: async () => {
                await callBridge('clipboard.copyText', { text: publicIp });
                showToast(`Copied Public IP ${publicIp}`);
              },
            },
          ]
        : []),
      {
        id: 'refresh',
        title: 'Refresh Ports & Network',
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
        id: 'open-localhost',
        title: `Open http://localhost:${current.localPort}`,
        shortcut: ['↵'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: `http://localhost:${current.localPort}` }),
      },
      {
        id: 'kill-port-proc',
        title: `Kill ${current.processName} (PID ${current.pid})`,
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Skull size={14} />,
        onSelect: async () => {
          const ok = await callBridge<boolean>('system.killProcess', { pid: current.pid });
          showToast(ok ? `Terminated ${current.processName} on port ${current.localPort}` : 'Could not terminate process');
          await load();
        },
      },
      {
        id: 'copy-endpoint',
        title: `Copy localhost:${current.localPort}`,
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `http://localhost:${current.localPort}` });
          showToast(`Copied http://localhost:${current.localPort}`);
        },
      },
      ...base,
    ]);
  }, [current, primaryLocalIp, publicIp, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {/* Network Strip */}
      <div
        style={{
          display: 'flex',
          flexWrap: 'wrap',
          gap: 6,
          padding: '8px 14px',
          borderBottom: '1px solid var(--border-subtle)',
          alignItems: 'center',
        }}
      >
        {primaryLocalIp && (
          <button
            className="ray-btn"
            style={{ height: 24, padding: '0 8px', fontSize: 11 }}
            onClick={async () => {
              await callBridge('clipboard.copyText', { text: primaryLocalIp });
              showToast(`Copied ${primaryLocalIp}`);
            }}
          >
            <Wifi size={11} /> Local: <strong>{primaryLocalIp}</strong>
          </button>
        )}
        {publicIp && (
          <button
            className="ray-btn"
            style={{ height: 24, padding: '0 8px', fontSize: 11 }}
            onClick={async () => {
              await callBridge('clipboard.copyText', { text: publicIp });
              showToast(`Copied ${publicIp}`);
            }}
          >
            <Globe size={11} /> Public: <strong>{publicIp}</strong>
          </button>
        )}
        <span style={{ marginLeft: 'auto', fontSize: 11, color: 'var(--color-text-tertiary)' }}>
          {filtered.length} listening ports
        </span>
      </div>

      {loading && ports.length === 0 ? (
        <div className="ray-empty">
          <Network size={26} opacity={0.45} />
          <div>Scanning listening ports...</div>
        </div>
      ) : filtered.length === 0 ? (
        <div className="ray-empty">
          <Network size={26} opacity={0.45} />
          <div>No listening ports match "{query}"</div>
        </div>
      ) : (
        filtered.map((p, idx) => (
          <div
            key={`${p.protocol}-${p.localPort}-${p.pid}-${idx}`}
            ref={(el) => { rowRefs.current[idx] = el; }}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => callBridge('quicklinks.open', { url: `http://localhost:${p.localPort}` })}
          >
            <div className="ray-row-icon">
              <Network size={14} style={{ color: p.protocol === 'TCP' ? 'var(--green)' : 'var(--blue)' }} />
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title" style={{ fontFamily: 'var(--font-mono)' }}>
                :{p.localPort} <span style={{ fontFamily: 'inherit', fontWeight: 500 }}>— {p.processName}</span>
              </span>
              <span className="ray-row-subtitle">{p.localAddress}:{p.localPort} · PID {p.pid}</span>
            </div>
            <div className="ray-row-accessories">
              <span className="ray-tag">{p.protocol}</span>
            </div>
          </div>
        ))
      )}
    </div>
  );
};
