import React, { useEffect, useMemo } from 'react';
import { WINDOW_LAYOUTS } from '../data/commands';
import { selectOnHover } from '../lib/hoverSelect';
import { WindowLayoutThumb } from '../components/Keycap';
import { callBridge, CommandOverride } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  overrides: CommandOverride[];
  showToast: (msg: string) => void;
}

export const WindowManagementView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  overrides,
  showToast,
}) => {
  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return WINDOW_LAYOUTS;
    return WINDOW_LAYOUTS.filter((w) => w.title.toLowerCase().includes(q) || w.subtitle.toLowerCase().includes(q));
  }, [query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  const runLayout = async (id: string, title: string) => {
    await callBridge('wm.execute', { layout: id });
    showToast(`Window: ${title}`);
  };

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    setActions([
      {
        id: 'apply',
        title: `Apply ${current.title}`,
        shortcut: ['↵'],
        onSelect: () => runLayout(current.id, current.title),
      },
      {
        id: 'configure-hotkey',
        title: 'Assign Global Hotkey in Settings',
        onSelect: () => callBridge('window.openSettings', { tab: 'shortcuts' }),
      },
    ]);
  }, [current, setActions]);

  return (
    <div className="ray-scroll">
      {filtered.map((w, idx) => {
        const ov = overrides.find((o) => o.commandId === `wm:${w.id}`);
        return (
          <div
            key={w.id}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => runLayout(w.id, w.title)}
          >
            <div className="ray-row-icon">
              <WindowLayoutThumb {...w.preview} id={w.id} />
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title">{w.title}</span>
              <span className="ray-row-subtitle">{w.subtitle}</span>
            </div>
            <div className="ray-row-accessories">
              {ov?.hotkey && <span className="ray-tag">{ov.hotkey}</span>}
              <span className="ray-tag">Window</span>
            </div>
          </div>
        );
      })}
    </div>
  );
};
