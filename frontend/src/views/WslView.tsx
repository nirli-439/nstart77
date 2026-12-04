import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Code2, Copy, FolderOpen, Power, RefreshCw, Square, Star, Terminal } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { WslOverview, wslAction } from '../lib/devLaunch';
import type { ActionItem } from '../components/ActionPanel';
import { ToolSetupBanner } from '../lib/requiredTools';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const WslView: React.FC<Props> = ({ query, selectedIndex, setSelectedIndex, setActions, showToast }) => {
  const [overview, setOverview] = useState<WslOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setOverview(await callBridge<WslOverview>('wsl.overview'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const distros = overview?.distros ?? [];
  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return distros;
    return distros.filter(
      (d) => d.name.toLowerCase().includes(q) || d.osRelease.toLowerCase().includes(q) || d.state.toLowerCase().includes(q),
    );
  }, [distros, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = filtered[selectedIndex];

  const run = useCallback(
    async (name: string, action: Parameters<typeof wslAction>[1], reload = false) => {
      const res = await wslAction(name, action);
      if (res?.message && (reload || !res.ok)) showToast(res.message);
      if (reload) await load();
    },
    [load, showToast],
  );

  useEffect(() => {
    const base: ActionItem[] = [
      { id: 'refresh', title: 'Refresh WSL Distros', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => load() },
      {
        id: 'shutdown',
        title: 'Shutdown All WSL Distros',
        shortcut: ['Ctrl', 'Shift', 'X'],
        danger: true,
        icon: <Power size={14} />,
        onSelect: () => run('', 'shutdown', true),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    const d = current;
    const running = d.state.toLowerCase() === 'running';
    setActions([
      { id: 'open', title: `Open ${d.name} Shell in Windows Terminal`, shortcut: ['↵'], icon: <Terminal size={14} />, onSelect: () => run(d.name, 'open') },
      { id: 'explorer', title: 'Open Home Folder in Explorer', shortcut: ['Ctrl', 'E'], icon: <FolderOpen size={14} />, onSelect: () => run(d.name, 'explorer') },
      { id: 'vscode', title: 'Open in VS Code (Remote - WSL)', shortcut: ['Ctrl', 'O'], icon: <Code2 size={14} />, onSelect: () => run(d.name, 'vscode') },
      ...(!d.isDefault
        ? [{ id: 'default', title: `Set ${d.name} as Default`, shortcut: ['Ctrl', 'D'], icon: <Star size={14} />, onSelect: () => run(d.name, 'setDefault', true) }]
        : []),
      ...(running
        ? [{ id: 'terminate', title: `Terminate ${d.name}`, shortcut: ['Ctrl', 'X'], danger: true, icon: <Square size={14} />, onSelect: () => run(d.name, 'terminate', true) }]
        : []),
      {
        id: 'copy',
        title: 'Copy Distro Name',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: d.name });
          showToast(`Copied ${d.name}`);
        },
      },
      ...base,
    ]);
  }, [current, load, run, setActions, showToast]);

  const info = overview?.versionInfo ?? [];
  const kernel = info.find((l) => /kernel/i.test(l.label))?.value;
  const wslg = info.find((l) => /wslg/i.test(l.label))?.value;

  return (
    <div className="ray-scroll">
      <ToolSetupBanner ids={['wsl', 'windows-terminal', 'vscode']} showToast={showToast} title="Recommended tools for WSL" />
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', gap: 10 }}>
        <span>WSL Distros</span>
        <span style={{ opacity: 0.6, fontWeight: 400, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
          {overview?.wslVersion ? `WSL ${overview.wslVersion}` : 'WSL'}
          {kernel ? ` · Kernel ${kernel}` : ''}
          {wslg ? ` · WSLg ${wslg}` : ''}
          {` · ${distros.length} distro${distros.length === 1 ? '' : 's'}`}
        </span>
      </div>
      {loading && distros.length === 0 ? (
        <div className="ray-empty">
          <Terminal size={26} opacity={0.45} />
          <div>Reading WSL distros...</div>
        </div>
      ) : filtered.length === 0 ? (
        <div className="ray-empty">
          <Terminal size={26} opacity={0.45} />
          <div>{distros.length === 0 ? overview?.error || 'No WSL distros installed (try: wsl --install)' : `No distros match "${query}"`}</div>
        </div>
      ) : (
        filtered.map((d, idx) => {
          const running = d.state.toLowerCase() === 'running';
          return (
            <div
              key={d.name}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={() => run(d.name, 'open')}
            >
              <div className="ray-row-icon">
                <Terminal size={15} style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }} />
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title">{d.name}</span>
                <span className="ray-row-subtitle">{d.osRelease || (running ? 'Linux' : 'OS info appears once the distro has run')}</span>
              </div>
              <div className="ray-row-accessories">
                {d.isDefault && (
                  <span className="ray-tag" style={{ display: 'inline-flex', alignItems: 'center', gap: 3, color: 'var(--orange)' }}>
                    <Star size={10} /> Default
                  </span>
                )}
                <span className="ray-tag" style={{ color: running ? 'var(--green)' : 'var(--color-text-tertiary)' }}>{d.state}</span>
                <span className="ray-tag">WSL {d.version}</span>
              </div>
            </div>
          );
        })
      )}
    </div>
  );
};
