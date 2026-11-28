import React, { useEffect } from 'react';
import { Bell, Pause, Play, Plus, Timer, Trash2 } from 'lucide-react';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

export interface QuickTimerItem {
  id: string;
  label: string;
  totalSeconds: number;
  remainingSeconds: number;
  running: boolean;
}

export function parseTimerExpression(raw: string): { seconds: number; label: string } | null {
  const m = raw.trim().match(/^(\d+)\s*(s|sec|secs|second|seconds|m|min|mins|minute|minutes|h|hr|hrs|hour|hours)(?:\s+(.+))?$/i);
  if (!m) return null;
  const val = parseInt(m[1], 10);
  if (!Number.isFinite(val) || val <= 0) return null;
  const unit = m[2].toLowerCase();
  const mult = unit.startsWith('h') ? 3600 : unit.startsWith('m') ? 60 : 1;
  const label = (m[3] || `${val}${unit[0]} Timer`).trim();
  return { seconds: val * mult, label };
}

export function formatTimerClock(sec: number): string {
  const s = Math.max(0, Math.floor(sec));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const rem = s % 60;
  if (h > 0) return `${h}:${String(m).padStart(2, '0')}:${String(rem).padStart(2, '0')}`;
  return `${String(m).padStart(2, '0')}:${String(rem).padStart(2, '0')}`;
}

interface Props {
  query: string;
  timers: QuickTimerItem[];
  onStartTimer: (seconds: number, label: string) => void;
  onToggleTimer: (id: string) => void;
  onDeleteTimer: (id: string) => void;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
}

const PRESETS = [
  { seconds: 60, label: '1 Minute Quick Check' },
  { seconds: 300, label: '5 Minutes Tea / Break' },
  { seconds: 600, label: '10 Minutes Sprint' },
  { seconds: 900, label: '15 Minutes Standup' },
  { seconds: 1500, label: '25 Minutes Deep Focus' },
  { seconds: 2700, label: '45 Minutes Session' },
];

export const QuickTimersView: React.FC<Props> = ({
  query,
  timers,
  onStartTimer,
  onToggleTimer,
  onDeleteTimer,
  selectedIndex,
  setSelectedIndex,
  setActions,
}) => {
  const parsedCustom = parseTimerExpression(query);

  const rows: { id: string; kind: 'custom' | 'active' | 'preset'; title: string; subtitle: string; tag: string; run: () => void; del?: () => void }[] = [];
  if (parsedCustom) {
    rows.push({
      id: 'custom',
      kind: 'custom',
      title: `Start Timer: ${parsedCustom.label}`,
      subtitle: `Countdown ${formatTimerClock(parsedCustom.seconds)}`,
      tag: 'Start Now',
      run: () => onStartTimer(parsedCustom.seconds, parsedCustom.label),
    });
  }
  for (const t of timers) {
    rows.push({
      id: t.id,
      kind: 'active',
      title: t.label,
      subtitle: t.running ? 'Running — Enter to Pause' : 'Paused — Enter to Resume',
      tag: formatTimerClock(t.remainingSeconds),
      run: () => onToggleTimer(t.id),
      del: () => onDeleteTimer(t.id),
    });
  }
  for (const p of PRESETS) {
    rows.push({
      id: `preset-${p.seconds}`,
      kind: 'preset',
      title: p.label,
      subtitle: `Start ${formatTimerClock(p.seconds)} countdown`,
      tag: formatTimerClock(p.seconds),
      run: () => onStartTimer(p.seconds, p.label),
    });
  }

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  const current = rows[selectedIndex];

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    const acts: ActionItem[] = [
      {
        id: 'primary',
        title: current.kind === 'active' ? 'Pause / Resume Timer' : current.title,
        shortcut: ['↵'],
        icon: current.kind === 'active' ? <Pause size={14} /> : <Play size={14} />,
        onSelect: current.run,
      },
    ];
    if (current.del) {
      acts.push({
        id: 'delete',
        title: 'Cancel & Remove Timer',
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Trash2 size={14} />,
        onSelect: current.del,
      });
    }
    setActions(acts);
  }, [current, setActions]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title">Quick Timers — Type e.g. "5m tea" or "90s eggs"</div>
      {rows.map((r, idx) => (
        <div
          key={r.id}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
          onDoubleClick={r.run}
        >
          <div className="ray-row-icon">
            {r.kind === 'custom' ? (
              <Plus size={15} style={{ color: 'var(--green)' }} />
            ) : r.kind === 'active' ? (
              <Bell size={15} style={{ color: 'var(--accent)' }} />
            ) : (
              <Timer size={15} style={{ color: 'var(--color-text-secondary)' }} />
            )}
          </div>
          <div className="ray-row-main">
            <span className="ray-row-title">{r.title}</span>
            <span className="ray-row-subtitle">{r.subtitle}</span>
          </div>
          <span className="ray-tag" style={{ fontFamily: 'var(--font-mono)' }}>{r.tag}</span>
        </div>
      ))}
    </div>
  );
};
