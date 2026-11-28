import React, { useEffect, useMemo, useState } from 'react';
import { Copy, CornerDownLeft, Edit3, Plus, Scissors, Trash2 } from 'lucide-react';
import { callBridge, SnippetItem } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const SnippetsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [snippets, setSnippets] = useState<SnippetItem[]>([]);
  const [editing, setEditing] = useState<SnippetItem | null>(null);

  const load = async () => {
    const res = await callBridge<SnippetItem[]>('snippets.list');
    setSnippets(res);
  };

  useEffect(() => {
    load();
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return snippets;
    return snippets.filter(
      (s) =>
        s.name.toLowerCase().includes(q) ||
        s.keyword.toLowerCase().includes(q) ||
        s.content.toLowerCase().includes(q)
    );
  }, [snippets, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  const pasteSnippet = async (s: SnippetItem) => {
    const resolved = await callBridge<string>('snippets.resolve', { content: s.content });
    await callBridge('clipboard.pasteText', { text: resolved });
  };

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'new',
        title: 'Create New Snippet',
        shortcut: ['Ctrl', 'N'],
        icon: <Plus size={14} />,
        onSelect: () => setEditing({ id: 0, name: '', keyword: '!', content: '', category: 'General', enabled: true }),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'paste',
        title: 'Paste Snippet',
        shortcut: ['↵'],
        icon: <CornerDownLeft size={14} />,
        onSelect: () => pasteSnippet(current),
      },
      {
        id: 'copy',
        title: 'Copy Resolved Snippet',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          const resolved = await callBridge<string>('snippets.resolve', { content: current.content });
          await callBridge('clipboard.copyText', { text: resolved });
          showToast('Snippet Copied');
        },
      },
      {
        id: 'edit',
        title: 'Edit Snippet',
        shortcut: ['Ctrl', 'E'],
        icon: <Edit3 size={14} />,
        onSelect: () => setEditing({ ...current }),
      },
      ...base,
      {
        id: 'delete',
        title: 'Delete Snippet',
        danger: true,
        icon: <Trash2 size={14} />,
        onSelect: async () => {
          await callBridge('snippets.delete', { id: current.id });
          await load();
          showToast('Snippet Deleted');
        },
      },
    ]);
  }, [current, setActions, showToast]);

  if (editing) {
    return (
      <div className="ray-form">
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <strong style={{ fontSize: 15 }}>{editing.id ? 'Edit Snippet' : 'Create Snippet'}</strong>
          <button className="ray-btn" onClick={() => setEditing(null)}>Cancel</button>
        </div>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 160px', gap: 10 }}>
          <div className="ray-field">
            <label>Name</label>
            <input className="ray-input" value={editing.name} onChange={(e) => setEditing({ ...editing, name: e.target.value })} placeholder="e.g. Standup Update" autoFocus />
          </div>
          <div className="ray-field">
            <label>Auto-Expand Keyword</label>
            <input className="ray-input" value={editing.keyword} onChange={(e) => setEditing({ ...editing, keyword: e.target.value })} placeholder="e.g. !standup" />
          </div>
        </div>
        <div className="ray-field">
          <label>Content (Placeholders: {'{date}'}, {'{time}'}, {'{datetime}'}, {'{clipboard}'}, {'{uuid}'}, {'{cursor}'})</label>
          <textarea className="ray-textarea" rows={6} value={editing.content} onChange={(e) => setEditing({ ...editing, content: e.target.value })} />
        </div>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5, color: 'var(--color-text-secondary)' }}>
            <input type="checkbox" checked={editing.enabled} onChange={(e) => setEditing({ ...editing, enabled: e.target.checked })} />
            Enable global auto-expansion
          </label>
          <button
            className="ray-btn primary"
            onClick={async () => {
              if (!editing.name.trim()) return;
              await callBridge('snippets.upsert', editing);
              setEditing(null);
              await load();
              showToast('Snippet Saved');
            }}
          >
            Save Snippet
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="ray-split">
      <div className="ray-split-left">
        <div style={{ padding: '4px 8px 6px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>Auto-expansion active</span>
          <button
            className="ray-btn"
            style={{ height: 24, padding: '0 8px', fontSize: 11.5 }}
            onClick={() => setEditing({ id: 0, name: '', keyword: '!', content: '', category: 'General', enabled: true })}
          >
            <Plus size={12} /> New
          </button>
        </div>
        {filtered.map((s, idx) => (
          <div
            key={s.id}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => pasteSnippet(s)}
          >
            <div className="ray-row-icon"><Scissors size={14} /></div>
            <div className="ray-row-main">
              <span className="ray-row-title">{s.name}</span>
            </div>
            {s.keyword && <span className="ray-tag accent">{s.keyword}</span>}
          </div>
        ))}
      </div>
      <div className="ray-split-right">
        {current ? (
          <>
            <div className="ray-preview-body">
              <pre style={{ margin: 0, whiteSpace: 'pre-wrap', fontFamily: 'var(--font-mono)', fontSize: 13, lineHeight: 1.55 }}>
                {current.content}
              </pre>
            </div>
            <div className="ray-preview-meta">
              <div className="ray-meta-row"><span className="ray-meta-label">Keyword</span><span>{current.keyword || 'None'}</span></div>
              <div className="ray-meta-row"><span className="ray-meta-label">Auto-Expand</span><span>{current.enabled ? 'Enabled' : 'Disabled'}</span></div>
              <div className="ray-meta-row"><span className="ray-meta-label">Category</span><span>{current.category}</span></div>
            </div>
          </>
        ) : (
          <div className="ray-empty">No snippets found</div>
        )}
      </div>
    </div>
  );
};
