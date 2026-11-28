import React, { useEffect, useMemo, useState } from 'react';
import { Calculator, Copy } from 'lucide-react';
import { CalcHistoryItem, callBridge } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const CalculatorHistoryView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [items, setItems] = useState<CalcHistoryItem[]>([]);

  useEffect(() => {
    callBridge<CalcHistoryItem[]>('calc.history').then(setItems);
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return items;
    return items.filter((i) => i.expression.toLowerCase().includes(q) || i.result.toLowerCase().includes(q));
  }, [items, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    setActions([
      {
        id: 'copy-res',
        title: `Copy Answer (${current.result})`,
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.result });
          showToast(`Copied ${current.result}`);
        },
      },
      {
        id: 'copy-expr',
        title: 'Copy Expression',
        shortcut: ['Ctrl', 'C'],
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `${current.expression} = ${current.result}` });
          showToast('Copied Expression');
        },
      },
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {filtered.length === 0 ? (
        <div className="ray-empty">
          <Calculator size={28} opacity={0.45} />
          <div>No calculator history yet. Type math or unit conversions in the launcher!</div>
        </div>
      ) : (
        filtered.map((it, idx) => (
          <div
            key={it.id}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={async () => {
              await callBridge('clipboard.copyText', { text: it.result });
              showToast(`Copied ${it.result}`);
            }}
          >
            <div className="ray-row-icon"><Calculator size={15} /></div>
            <div className="ray-row-main">
              <span className="ray-row-title">{it.expression}</span>
              <span className="ray-row-subtitle">= {it.result}</span>
            </div>
            <span className="ray-tag">{it.kind}</span>
          </div>
        ))
      )}
    </div>
  );
};
