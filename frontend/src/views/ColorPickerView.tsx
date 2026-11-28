import React, { useEffect, useMemo, useState } from 'react';
import { Copy, Pipette } from 'lucide-react';
import { callBridge, ColorHistoryItem } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const ColorPickerView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [colors, setColors] = useState<ColorHistoryItem[]>([]);

  const load = async () => {
    setColors(await callBridge<ColorHistoryItem[]>('color.history'));
  };

  useEffect(() => {
    load();
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return colors;
    return colors.filter((c) => c.hex.toLowerCase().includes(q) || c.rgb.toLowerCase().includes(q));
  }, [colors, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  const pickNew = async () => {
    const picked = await callBridge<ColorHistoryItem | null>('color.pick');
    if (picked) {
      showToast(`Copied ${picked.hex}`);
      await load();
    }
  };

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'pick-new',
        title: 'Pick Color from Screen',
        shortcut: ['Ctrl', 'P'],
        icon: <Pipette size={14} />,
        onSelect: pickNew,
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'copy-hex',
        title: `Copy ${current.hex}`,
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.hex });
          showToast(`Copied ${current.hex}`);
        },
      },
      {
        id: 'copy-rgb',
        title: `Copy ${current.rgb}`,
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.rgb });
          showToast(`Copied ${current.rgb}`);
        },
      },
      {
        id: 'copy-hsl',
        title: `Copy ${current.hsl}`,
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.hsl });
          showToast(`Copied ${current.hsl}`);
        },
      },
      ...base,
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div style={{ padding: '4px 10px 8px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>Saved Colors ({filtered.length})</span>
        <button className="ray-btn primary" style={{ height: 26, padding: '0 10px', fontSize: 12 }} onClick={pickNew}>
          <Pipette size={13} /> Pick Color from Screen
        </button>
      </div>
      {filtered.length === 0 ? (
        <div className="ray-empty">
          <Pipette size={28} opacity={0.45} />
          <div>No colors picked yet. Click "Pick Color from Screen" above.</div>
        </div>
      ) : (
        filtered.map((c, idx) => (
          <div
            key={c.id}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={async () => {
              await callBridge('clipboard.copyText', { text: c.hex });
              showToast(`Copied ${c.hex}`);
            }}
          >
            <div className="ray-row-icon">
              <span style={{ width: 16, height: 16, borderRadius: 4, background: c.hex, border: '1px solid var(--fg-20)' }} />
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title" style={{ fontFamily: 'var(--font-mono)' }}>{c.hex}</span>
              <span className="ray-row-subtitle">{c.rgb} · {c.hsl}</span>
            </div>
            <span className="ray-tag">Copy HEX</span>
          </div>
        ))
      )}
    </div>
  );
};
