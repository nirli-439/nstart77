import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Box, Play, RefreshCw, RotateCcw, Square, Terminal, Trash2 } from 'lucide-react';
import { callBridge, DockerContainerInfo, WslDistroInfo } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

type RowItem =
  | { kind: 'docker'; data: DockerContainerInfo }
  | { kind: 'wsl'; data: WslDistroInfo };

export const DockerWslView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [containers, setContainers] = useState<DockerContainerInfo[]>([]);
  const [distros, setDistros] = useState<WslDistroInfo[]>([]);
  const [dockerError, setDockerError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const res = await callBridge<{ containers: DockerContainerInfo[]; error?: string | null; distros: WslDistroInfo[] }>('docker.list');
      setContainers(res?.containers ?? []);
      setDockerError(res?.error ?? null);
      setDistros(res?.distros ?? []);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const rows = useMemo<RowItem[]>(() => {
    const q = query.trim().toLowerCase();
    const out: RowItem[] = [];
    for (const c of containers) {
      if (!q || c.name.toLowerCase().includes(q) || c.image.toLowerCase().includes(q) || c.state.toLowerCase().includes(q) || 'docker'.includes(q)) {
        out.push({ kind: 'docker', data: c });
      }
    }
    for (const d of distros) {
      if (!q || d.name.toLowerCase().includes(q) || d.state.toLowerCase().includes(q) || 'wsl'.includes(q)) {
        out.push({ kind: 'wsl', data: d });
      }
    }
    return out;
  }, [containers, distros, query]);

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = rows[selectedIndex];

  const dockerAction = useCallback(async (id: string, action: string) => {
    const res = await callBridge<{ ok: boolean; message: string }>('docker.control', { id, action });
    if (res?.message) showToast(res.message);
    await load();
  }, [load, showToast]);

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'refresh',
        title: 'Refresh Docker & WSL',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
      {
        id: 'wsl-shutdown',
        title: 'WSL: Shutdown All Distros',
        danger: true,
        icon: <Square size={14} />,
        onSelect: async () => {
          await callBridge('wsl.control', { name: '', action: 'shutdown' });
          showToast('WSL shutdown complete');
          await load();
        },
      },
    ];

    if (!current) {
      setActions(base);
      return;
    }

    if (current.kind === 'docker') {
      const c = current.data;
      const running = c.state.toLowerCase() === 'running';
      setActions([
        running
          ? { id: 'stop', title: `Stop ${c.name}`, shortcut: ['↵'], icon: <Square size={14} />, onSelect: () => dockerAction(c.id, 'stop') }
          : { id: 'start', title: `Start ${c.name}`, shortcut: ['↵'], icon: <Play size={14} />, onSelect: () => dockerAction(c.id, 'start') },
        ...(running
          ? [{ id: 'shell', title: `Open Shell in ${c.name}`, shortcut: ['Ctrl', 'T'], icon: <Terminal size={14} />, onSelect: () => dockerAction(c.id, 'shell') }]
          : []),
        { id: 'restart', title: `Restart ${c.name}`, shortcut: ['Ctrl', 'Shift', 'R'], icon: <RotateCcw size={14} />, onSelect: () => dockerAction(c.id, 'restart') },
        { id: 'rm', title: `Remove ${c.name}`, shortcut: ['Ctrl', 'X'], danger: true, icon: <Trash2 size={14} />, onSelect: () => dockerAction(c.id, 'rm') },
        ...base,
      ]);
      return;
    }

    const d = current.data;
    setActions([
      {
        id: 'wsl-open',
        title: `Open ${d.name} in Windows Terminal`,
        shortcut: ['↵'],
        icon: <Terminal size={14} />,
        onSelect: () => callBridge('wsl.control', { name: d.name, action: 'open' }),
      },
      {
        id: 'wsl-term',
        title: `Terminate ${d.name}`,
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Square size={14} />,
        onSelect: async () => {
          await callBridge('wsl.control', { name: d.name, action: 'terminate' });
          showToast(`Terminated WSL distro ${d.name}`);
          await load();
        },
      },
      ...base,
    ]);
  }, [current, dockerAction, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
        <span>Docker Containers &amp; WSL Distros</span>
        <span style={{ opacity: 0.6, fontWeight: 400 }}>{containers.length} containers · {distros.length} WSL</span>
      </div>
      {dockerError && containers.length === 0 && (
        <div style={{ margin: '6px 12px', padding: '6px 10px', borderRadius: 7, fontSize: 11.5, background: 'rgba(255,255,255,0.04)', color: 'var(--color-text-secondary)' }}>
          Docker: {dockerError}
        </div>
      )}
      {loading && rows.length === 0 ? (
        <div className="ray-empty">
          <Box size={26} opacity={0.45} />
          <div>Inspecting Docker &amp; WSL...</div>
        </div>
      ) : rows.length === 0 ? (
        <div className="ray-empty">No Docker containers or WSL distros found</div>
      ) : (
        rows.map((r, idx) => {
          if (r.kind === 'docker') {
            const c = r.data;
            const running = c.state.toLowerCase() === 'running';
            return (
              <div
                key={`docker-${c.id}`}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
                onDoubleClick={() => dockerAction(c.id, running ? 'shell' : 'start')}
              >
                <div className="ray-row-icon"><Box size={15} style={{ color: running ? '#38BDF8' : 'var(--color-text-tertiary)' }} /></div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{c.name}</span>
                  <span className="ray-row-subtitle">{c.image} · {c.status}</span>
                </div>
                <div className="ray-row-accessories">
                  <span className="ray-tag" style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }}>{c.state}</span>
                  <span className="ray-tag">Docker</span>
                </div>
              </div>
            );
          }
          const d = r.data;
          const running = d.state.toLowerCase() === 'running';
          return (
            <div
              key={`wsl-${d.name}`}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={() => callBridge('wsl.control', { name: d.name, action: 'open' })}
            >
              <div className="ray-row-icon"><Terminal size={15} style={{ color: running ? 'var(--green)' : 'var(--orange)' }} /></div>
              <div className="ray-row-main">
                <span className="ray-row-title">{d.name} {d.isDefault ? '(Default)' : ''}</span>
                <span className="ray-row-subtitle">{d.version}</span>
              </div>
              <div className="ray-row-accessories">
                <span className="ray-tag" style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }}>{d.state}</span>
                <span className="ray-tag">WSL</span>
              </div>
            </div>
          );
        })
      )}
    </div>
  );
};
