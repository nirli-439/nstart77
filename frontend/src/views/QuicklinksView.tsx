import React, { useEffect, useMemo, useState } from 'react';
import { ExternalLink, Link2, Plus, Trash2, Edit3, Copy } from 'lucide-react';
import { callBridge, QuicklinkItem } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const QuicklinksView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [links, setLinks] = useState<QuicklinkItem[]>([]);
  const [editing, setEditing] = useState<QuicklinkItem | null>(null);
  const [argPrompt, setArgPrompt] = useState<{ item: QuicklinkItem; val: string } | null>(null);

  const load = async () => {
    setLinks(await callBridge<QuicklinkItem[]>('quicklinks.list'));
  };

  useEffect(() => {
    load();
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return links;
    return links.filter((l) => l.name.toLowerCase().includes(q) || l.link.toLowerCase().includes(q));
  }, [links, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  const openLink = (item: QuicklinkItem) => {
    if (item.link.includes('{query}')) {
      setArgPrompt({ item, val: '' });
      return;
    }
    callBridge('quicklinks.open', { url: item.link, openWith: item.openWith });
  };

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'new',
        title: 'Create Quicklink',
        shortcut: ['Ctrl', 'N'],
        icon: <Plus size={14} />,
        onSelect: () => setEditing({ id: 0, name: '', link: 'https://', icon: 'link' }),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'open',
        title: 'Open Quicklink',
        shortcut: ['↵'],
        icon: <ExternalLink size={14} />,
        onSelect: () => openLink(current),
      },
      {
        id: 'copy',
        title: 'Copy URL Template',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.link });
          showToast('URL Copied');
        },
      },
      {
        id: 'edit',
        title: 'Edit Quicklink',
        shortcut: ['Ctrl', 'E'],
        icon: <Edit3 size={14} />,
        onSelect: () => setEditing({ ...current }),
      },
      ...base,
      {
        id: 'delete',
        title: 'Delete Quicklink',
        danger: true,
        icon: <Trash2 size={14} />,
        onSelect: async () => {
          await callBridge('quicklinks.delete', { id: current.id });
          await load();
          showToast('Quicklink Deleted');
        },
      },
    ]);
  }, [current, setActions, showToast]);

  if (argPrompt) {
    return (
      <div className="ray-form">
        <strong style={{ fontSize: 15 }}>{argPrompt.item.name}</strong>
        <div className="ray-field">
          <label>Query Argument</label>
          <input
            className="ray-input"
            autoFocus
            value={argPrompt.val}
            onChange={(e) => setArgPrompt({ ...argPrompt, val: e.target.value })}
            placeholder="Type search query and press Enter..."
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                const url = argPrompt.item.link.replace('{query}', encodeURIComponent(argPrompt.val));
                callBridge('quicklinks.open', { url, openWith: argPrompt.item.openWith });
                setArgPrompt(null);
              } else if (e.key === 'Escape') {
                setArgPrompt(null);
              }
            }}
          />
        </div>
        <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
          <button className="ray-btn" onClick={() => setArgPrompt(null)}>Cancel</button>
          <button
            className="ray-btn primary"
            onClick={() => {
              const url = argPrompt.item.link.replace('{query}', encodeURIComponent(argPrompt.val));
              callBridge('quicklinks.open', { url, openWith: argPrompt.item.openWith });
              setArgPrompt(null);
            }}
          >
            Open
          </button>
        </div>
      </div>
    );
  }

  if (editing) {
    return (
      <div className="ray-form">
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <strong style={{ fontSize: 15 }}>{editing.id ? 'Edit Quicklink' : 'Create Quicklink'}</strong>
          <button className="ray-btn" onClick={() => setEditing(null)}>Cancel</button>
        </div>
        <div className="ray-field">
          <label>Name</label>
          <input className="ray-input" autoFocus value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} placeholder="e.g. GitHub Issues" />
        </div>
        <div className="ray-field">
          <label>Link (supports {'{query}'} and {'{clipboard}'})</label>
          <input className="ray-input" value={editing.link} onChange={(e) => setEditing({ ...editing, link: e.target.value })} placeholder="https://example.com/search?q={query}" />
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <button
            className="ray-btn primary"
            onClick={async () => {
              if (!editing.name.trim() || !editing.link.trim()) return;
              await callBridge('quicklinks.upsert', editing);
              setEditing(null);
              await load();
              showToast('Quicklink Saved');
            }}
          >
            Save Quicklink
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="ray-scroll">
      <div style={{ padding: '4px 10px 6px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>{filtered.length} Quicklinks</span>
        <button className="ray-btn" style={{ height: 24, padding: '0 8px', fontSize: 11.5 }} onClick={() => setEditing({ id: 0, name: '', link: 'https://', icon: 'link' })}>
          <Plus size={12} /> Create Quicklink
        </button>
      </div>
      {filtered.map((q, idx) => (
        <div
          key={q.id}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
          onDoubleClick={() => openLink(q)}
        >
          <div className="ray-row-icon"><Link2 size={15} /></div>
          <div className="ray-row-main">
            <span className="ray-row-title">{q.name}</span>
            <span className="ray-row-subtitle">{q.link}</span>
          </div>
          {q.link.includes('{query}') && <span className="ray-tag">Query</span>}
        </div>
      ))}
    </div>
  );
};
