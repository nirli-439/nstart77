import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { Copy, CornerDownLeft } from 'lucide-react';
import { EMOJI_DATA, EmojiEntry, SKIN_TONES } from '../data/emojis';
import { callBridge } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  category: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  onStatusChange: (label: string) => void;
  defaultSkinTone?: number;
}

const RECENT_EMOJIS_KEY = 'rcp_recent_emojis';

function loadRecentEmojiNames(): string[] {
  try {
    const raw = localStorage.getItem(RECENT_EMOJIS_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
}

export const EmojiPickerView: React.FC<Props> = ({
  query,
  category,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
  onStatusChange,
  defaultSkinTone = 0,
}) => {
  const [skinToneIdx, setSkinToneIdx] = useState(defaultSkinTone);
  const [recentNames, setRecentNames] = useState<string[]>(() => loadRecentEmojiNames());
  const cellRefs = useRef<(HTMLButtonElement | null)[]>([]);

  useEffect(() => {
    setSkinToneIdx(defaultSkinTone);
  }, [defaultSkinTone]);

  const recordRecent = useCallback((name: string) => {
    setRecentNames((prev) => {
      const next = [name, ...prev.filter((n) => n !== name)].slice(0, 16);
      try { localStorage.setItem(RECENT_EMOJIS_KEY, JSON.stringify(next)); } catch { }
      return next;
    });
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return EMOJI_DATA.filter((e) => {
      if (category !== 'all' && e.category !== category) return false;
      if (!q) return true;
      return e.name.toLowerCase().includes(q) || e.keywords.some((k) => k.includes(q));
    });
  }, [query, category]);

  const showRecent = !query.trim() && category === 'all';
  const recentEntries = useMemo(() => {
    if (!showRecent) return [];
    const byName = new Map(EMOJI_DATA.map((e) => [e.name, e]));
    return recentNames.map((n) => byName.get(n)).filter((e): e is EmojiEntry => Boolean(e));
  }, [showRecent, recentNames]);

  const flatEntries = useMemo(() => [...recentEntries, ...filtered], [recentEntries, filtered]);

  useEffect(() => {
    if (selectedIndex >= flatEntries.length) setSelectedIndex(Math.max(0, flatEntries.length - 1));
  }, [flatEntries.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    cellRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = flatEntries[selectedIndex];
  const renderChar = (e: EmojiEntry) => {
    const suffix = SKIN_TONES[skinToneIdx]?.suffix ?? '';
    return e.skinToneSupport && suffix ? e.char + suffix : e.char;
  };

  useEffect(() => {
    if (current) onStatusChange(`Search Emoji & Symbols – ${current.name}`);
    else onStatusChange('Search Emoji & Symbols');
  }, [current, onStatusChange]);

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    const ch = renderChar(current);
    setActions([
      {
        id: 'copy',
        title: 'Copy to Clipboard',
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          recordRecent(current.name);
          await callBridge('clipboard.copyText', { text: ch });
          showToast(`Copied ${ch}`);
        },
      },
      {
        id: 'paste',
        title: `Paste ${ch} to Active App`,
        shortcut: ['Ctrl', '↵'],
        icon: <CornerDownLeft size={14} />,
        onSelect: async () => {
          recordRecent(current.name);
          await callBridge('clipboard.pasteText', { text: ch });
        },
      },
      {
        id: 'cycle-tone',
        title: `Skin Tone: ${SKIN_TONES[skinToneIdx].label}`,
        shortcut: ['Ctrl', 'T'],
        onSelect: () => setSkinToneIdx((i) => (i + 1) % SKIN_TONES.length),
      },
    ]);
  }, [current, skinToneIdx, recordRecent, setActions, showToast]);

  return (
    <div className="ray-scroll" style={{ padding: '4px 10px 10px' }}>
      {recentEntries.length > 0 && (
        <>
          <div className="ray-section-title" style={{ paddingLeft: 2, paddingBottom: 6 }}>Recently Used</div>
          <div className="ray-emoji-grid" style={{ paddingBottom: 6 }}>
            {recentEntries.map((e, idx) => {
              const ch = renderChar(e);
              return (
                <button
                  key={`recent-${e.name}-${idx}`}
                  ref={(el) => { cellRefs.current[idx] = el; }}
                  className={`ray-emoji-cell ${idx === selectedIndex ? 'is-selected' : ''}`}
                  title={e.name}
                  onMouseMove={(ev) => selectOnHover(ev, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(idx)}
                  onDoubleClick={async () => {
                    recordRecent(e.name);
                    await callBridge('clipboard.copyText', { text: ch });
                    showToast(`Copied ${ch}`);
                  }}
                >
                  {ch}
                </button>
              );
            })}
          </div>
        </>
      )}

      <div className="ray-section-title" style={{ paddingLeft: 2, paddingBottom: 6 }}>
        {query.trim() ? 'Results' : 'Emojis & Symbols'}
      </div>
      {filtered.length === 0 ? (
        <div className="ray-empty">No emojis match "{query}"</div>
      ) : (
        <div className="ray-emoji-grid">
          {filtered.map((e, idx) => {
            const flatIdx = recentEntries.length + idx;
            const ch = renderChar(e);
            return (
              <button
                key={`${e.name}-${idx}`}
                ref={(el) => { cellRefs.current[flatIdx] = el; }}
                className={`ray-emoji-cell ${flatIdx === selectedIndex ? 'is-selected' : ''}`}
                title={e.name}
                onMouseMove={(ev) => selectOnHover(ev, flatIdx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(flatIdx)}
                onDoubleClick={async () => {
                  recordRecent(e.name);
                  await callBridge('clipboard.copyText', { text: ch });
                  showToast(`Copied ${ch}`);
                }}
              >
                {ch}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
};
