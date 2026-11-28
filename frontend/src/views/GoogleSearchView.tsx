import React, { useEffect, useState } from 'react';
import { Copy, ExternalLink, Search } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const GoogleSearchView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [suggestions, setSuggestions] = useState<string[]>([]);

  useEffect(() => {
    const q = query.trim();
    if (!q) {
      setSuggestions([]);
      return;
    }
    let cancelled = false;
    const t = setTimeout(async () => {
      const res = await callBridge<string[]>('google.suggest', { query: q });
      if (!cancelled) {
        const list = res.length > 0 ? res : [q];
        setSuggestions(list);
        setSelectedIndex(0);
      }
    }, 150);
    return () => {
      cancelled = true;
      clearTimeout(t);
    };
  }, [query, setSelectedIndex]);

  useEffect(() => {
    if (selectedIndex >= suggestions.length) setSelectedIndex(Math.max(0, suggestions.length - 1));
  }, [suggestions.length, selectedIndex, setSelectedIndex]);

  const current = suggestions[selectedIndex] || query.trim();

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    const url = `https://www.google.com/search?q=${encodeURIComponent(current)}`;
    setActions([
      {
        id: 'search',
        title: `Search Google for "${current}"`,
        shortcut: ['↵'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url }),
      },
      {
        id: 'copy-url',
        title: 'Copy Search URL',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: url });
          showToast('Search URL Copied');
        },
      },
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {!query.trim() ? (
        <div className="ray-empty">
          <Search size={28} opacity={0.45} />
          <div>Type anything to see live Google search suggestions</div>
        </div>
      ) : (
        <>
          <div className="ray-section-title">Results &nbsp; {suggestions.length}</div>
          {suggestions.map((s, idx) => (
            <div
              key={`${s}-${idx}`}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={() => callBridge('quicklinks.open', { url: `https://www.google.com/search?q=${encodeURIComponent(s)}` })}
            >
              <div className="ray-row-icon"><Search size={15} style={{ color: 'var(--color-text-secondary)' }} /></div>
              <div className="ray-row-main">
                <span className="ray-row-title">{s}</span>
                <span className="ray-row-subtitle">Search Google for '{s}'</span>
              </div>
              <span className="ray-type-label">Google</span>
            </div>
          ))}
        </>
      )}
    </div>
  );
};
