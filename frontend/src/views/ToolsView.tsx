import React, { useEffect, useMemo, useRef } from 'react';
import { CheckCircle2, Download, ExternalLink, FolderOpen, RefreshCw, Wrench } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { installTool, refreshTools, toolStatusText, useRequiredTools, type ToolInfo } from '../lib/requiredTools';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

/** Every external tool nstart77 integrations use, with install status and one-click install. */
export const ToolsView: React.FC<Props> = ({ query, selectedIndex, setSelectedIndex, setActions, showToast }) => {
  const { tools, install } = useRequiredTools();
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  useEffect(() => { refreshTools(); }, []);

  const list = useMemo(() => {
    const q = query.trim().toLowerCase();
    const all = Object.values(tools).sort((a, b) => Number(a.installed) - Number(b.installed) || a.name.localeCompare(b.name));
    return q ? all.filter((t) => t.name.toLowerCase().includes(q) || t.purpose.toLowerCase().includes(q) || t.id.includes(q)) : all;
  }, [tools, query]);

  useEffect(() => {
    if (selectedIndex >= list.length) setSelectedIndex(Math.max(0, list.length - 1));
  }, [list.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current: ToolInfo | undefined = list[selectedIndex];

  useEffect(() => {
    const refresh: ActionItem = { id: 'refresh', title: 'Re-check Installed Tools', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => { refreshTools(); showToast('Re-checking tools...'); } };
    if (!current) { setActions([refresh]); return; }
    const acts: ActionItem[] = [];
    if (!current.installed && current.installer !== 'manual') {
      acts.push({ id: 'install', title: `Install ${current.name}`, shortcut: ['↵'], icon: <Download size={14} />, onSelect: () => installTool(current.id, showToast) });
    } else if (current.installed && current.path) {
      acts.push({ id: 'reveal', title: 'Show in Explorer', shortcut: ['↵'], icon: <FolderOpen size={14} />, onSelect: () => callBridge('files.reveal', { path: current.path }) });
    }
    if (current.homepage) acts.push({ id: 'home', title: 'Open Website', shortcut: ['Ctrl', 'O'], icon: <ExternalLink size={14} />, onSelect: () => callBridge('quicklinks.open', { url: current.homepage }) });
    acts.push(refresh);
    setActions(acts);
  }, [current, setActions, showToast]);

  const missing = list.filter((t) => !t.installed).length;

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
        <span>Tools used by nstart77 integrations</span>
        <span style={{ fontWeight: 400, opacity: 0.6 }}>{missing ? `${missing} not installed` : 'All installed'}</span>
      </div>
      {list.length === 0 ? (
        <div className="ray-empty"><Wrench size={26} opacity={0.45} /><div>Checking installed tools...</div></div>
      ) : (
        list.map((t, idx) => {
          const st = install[t.id];
          return (
            <div
              key={t.id}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => { setSelectedIndex(idx); if (!t.installed && t.installer !== 'manual') installTool(t.id, showToast); }}
            >
              <div className="ray-row-icon">
                {t.installed ? <CheckCircle2 size={16} style={{ color: 'var(--green)' }} /> : <Download size={15} style={{ opacity: 0.7 }} />}
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title">{t.name}</span>
                <span className="ray-row-subtitle">{t.installed ? t.purpose : toolStatusText(t, st)}</span>
              </div>
              <div className="ray-row-accessories">
                {st?.installing && <span className="ray-row-spinner" title="Installing..." />}
                <span className={`ray-tag ${t.installed ? '' : 'accent'}`}>{t.installed ? 'Installed' : st?.installing ? 'Installing' : 'Install'}</span>
              </div>
            </div>
          );
        })
      )}
    </div>
  );
};
