import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Code2, Copy, FolderGit2, FolderOpen, GitBranch, RefreshCw, Terminal } from 'lucide-react';
import { callBridge, ProjectEntry } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';
import { buildAiCliActions, useInstalledAiClis } from '../lib/devLaunch';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const ProjectsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [projects, setProjects] = useState<ProjectEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const aiClis = useInstalledAiClis();
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const list = await callBridge<ProjectEntry[]>('projects.list');
      setProjects(Array.isArray(list) ? list : []);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return projects;
    return projects.filter(
      (p) =>
        p.name.toLowerCase().includes(q) ||
        p.path.toLowerCase().includes(q) ||
        p.source.toLowerCase().includes(q) ||
        (p.branch ?? '').toLowerCase().includes(q),
    );
  }, [projects, query]);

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
        id: 'refresh',
        title: 'Rescan Projects & Workspaces',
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
        id: 'open-vscode',
        title: `Open "${current.name}" in VS Code`,
        shortcut: ['↵'],
        icon: <Code2 size={14} />,
        onSelect: () => callBridge('projects.open', { path: current.path, editor: 'code' }),
      },
      {
        id: 'open-terminal',
        title: 'Open in Windows Terminal',
        shortcut: ['Ctrl', 'T'],
        icon: <Terminal size={14} />,
        onSelect: () => callBridge('projects.open', { path: current.path, editor: 'terminal' }),
      },
      ...buildAiCliActions(current.path, aiClis, showToast),
      {
        id: 'open-explorer',
        title: 'Reveal in File Explorer',
        shortcut: ['Ctrl', 'E'],
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('projects.open', { path: current.path, editor: 'explorer' }),
      },
      {
        id: 'open-cursor',
        title: 'Open in Cursor',
        icon: <Code2 size={14} />,
        onSelect: () => callBridge('projects.open', { path: current.path, editor: 'cursor' }),
      },
      {
        id: 'copy-path',
        title: 'Copy Project Path',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.path });
          showToast(`Copied ${current.path}`);
        },
      },
      ...base,
    ]);
  }, [current, aiClis, load, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
        <span>VS Code Workspaces &amp; Git Repositories</span>
        <span style={{ opacity: 0.6, fontWeight: 400 }}>{filtered.length} projects</span>
      </div>
      {loading && projects.length === 0 ? (
        <div className="ray-empty">
          <FolderGit2 size={26} opacity={0.45} />
          <div>Discovering VS Code workspaces &amp; Git repos...</div>
        </div>
      ) : filtered.length === 0 ? (
        <div className="ray-empty">
          <FolderGit2 size={26} opacity={0.45} />
          <div>No projects match "{query}"</div>
        </div>
      ) : (
        filtered.map((p, idx) => (
          <div
            key={p.path}
            ref={(el) => { rowRefs.current[idx] = el; }}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => callBridge('projects.open', { path: p.path, editor: 'code' })}
          >
            <div className="ray-row-icon">
              <FolderGit2 size={15} style={{ color: p.source === 'VS Code' ? '#38BDF8' : p.source === 'Cursor' ? '#A855F7' : 'var(--orange)' }} />
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title">{p.name}</span>
              <span className="ray-row-subtitle" style={{ fontSize: 11 }}>{p.path}</span>
            </div>
            <div className="ray-row-accessories">
              {p.branch && (
                <span className="ray-tag" style={{ display: 'inline-flex', alignItems: 'center', gap: 3 }}>
                  <GitBranch size={10} /> {p.branch}
                </span>
              )}
              <span className="ray-tag">{p.source}</span>
            </div>
          </div>
        ))
      )}
    </div>
  );
};
