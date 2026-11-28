import React, { useEffect, useMemo, useRef, useState } from 'react';
import { selectOnHover } from '../lib/hoverSelect';
import { Shortcut } from './Keycap';

export interface ActionItem {
  id: string;
  title: string;
  shortcut?: string[];
  danger?: boolean;
  icon?: React.ReactNode;
  onSelect: () => void;
}

interface Props {
  open: boolean;
  actions: ActionItem[];
  onClose: () => void;
}

export const ActionPanel: React.FC<Props> = ({ open, actions, onClose }) => {
  const [filter, setFilter] = useState('');
  const [selected, setSelected] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);

  const filtered = useMemo(() => {
    const q = filter.trim().toLowerCase();
    if (!q) return actions;
    return actions.filter((a) => a.title.toLowerCase().includes(q));
  }, [actions, filter]);

  useEffect(() => {
    if (open) {
      setFilter('');
      setSelected(0);
      setTimeout(() => inputRef.current?.focus(), 10);
    }
  }, [open]);

  useEffect(() => {
    if (selected >= filtered.length) setSelected(Math.max(0, filtered.length - 1));
  }, [filtered.length, selected]);

  if (!open) return null;

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      onClose();
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      setSelected((s) => (filtered.length ? (s + 1) % filtered.length : 0));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setSelected((s) => (filtered.length ? (s - 1 + filtered.length) % filtered.length : 0));
    } else if (e.key === 'Enter') {
      e.preventDefault();
      e.stopPropagation();
      const item = filtered[selected];
      if (item) {
        onClose();
        item.onSelect();
      }
    }
  };

  return (
    <div className="ray-action-popover-backdrop" onMouseDown={onClose}>
      <div className="ray-action-popover" onMouseDown={(e) => e.stopPropagation()} onKeyDown={handleKeyDown}>
        <div className="ray-action-list">
          {filtered.length === 0 ? (
            <div style={{ padding: 14, color: 'var(--color-text-tertiary)', fontSize: 12, textAlign: 'center' }}>
              No matching actions
            </div>
          ) : (
            filtered.map((a, idx) => (
              <div
                key={a.id}
                className={`ray-action-item ${idx === selected ? 'is-selected' : ''} ${a.danger ? 'is-danger' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selected, setSelected)}
                onClick={() => {
                  onClose();
                  a.onSelect();
                }}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: 8, minWidth: 0 }}>
                  {a.icon}
                  <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{a.title}</span>
                </div>
                {a.shortcut && <Shortcut keys={a.shortcut} />}
              </div>
            ))
          )}
        </div>
        <div className="ray-action-filter">
          <input
            ref={inputRef}
            value={filter}
            onChange={(e) => {
              setFilter(e.target.value);
              setSelected(0);
            }}
            placeholder="Search for actions..."
          />
        </div>
      </div>
    </div>
  );
};
