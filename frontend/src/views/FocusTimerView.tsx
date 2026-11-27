import React, { useEffect, useState } from 'react';
import { Pause, Play, RotateCcw, Timer } from 'lucide-react';
import { callBridge, FocusSessionItem } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

const INTERVALS = [
  { emoji: '🎯', label: 'Focus', minutes: 25 },
  { emoji: '🧘', label: 'Short Break', minutes: 5 },
  { emoji: '☕', label: 'Long Break', minutes: 15 },
];

export const FocusTimerView: React.FC<Props> = ({ setActions, showToast }) => {
  const [minutes, setMinutes] = useState(25);
  const [secondsLeft, setSecondsLeft] = useState(25 * 60);
  const [running, setRunning] = useState(false);
  const [label, setLabel] = useState('Focus');
  const [sessions, setSessions] = useState<FocusSessionItem[]>([]);

  useEffect(() => {
    callBridge<FocusSessionItem[]>('focus.sessions').then(setSessions);
  }, []);

  useEffect(() => {
    if (!running) {
      callBridge('tray.setStatus', { status: 'nstart77' });
      return;
    }
    const mm = String(Math.floor(secondsLeft / 60)).padStart(2, '0');
    const ss = String(secondsLeft % 60).padStart(2, '0');
    callBridge('tray.setStatus', { status: `${label} ${mm}:${ss} — nstart77` });
  }, [running, secondsLeft, label]);

  useEffect(() => {
    if (!running) return;
    const id = setInterval(() => {
      setSecondsLeft((prev) => {
        if (prev <= 1) {
          setRunning(false);
          callBridge<FocusSessionItem[]>('focus.addSession', { label, durationMinutes: minutes, completed: true }).then(setSessions);
          showToast(`${label} complete (${minutes}m)!`);
          return 0;
        }
        return prev - 1;
      });
    }, 1000);
    return () => clearInterval(id);
  }, [running, label, minutes, showToast]);

  const selectPreset = (m: number, presetLabel: string) => {
    setMinutes(m);
    setSecondsLeft(m * 60);
    setLabel(presetLabel);
    setRunning(true);
  };

  useEffect(() => {
    setActions([
      {
        id: 'toggle',
        title: running ? 'Pause' : 'Start',
        shortcut: ['Ctrl', 'P'],
        onSelect: () => setRunning((r) => !r),
      },
      {
        id: 'reset',
        title: 'Reset',
        shortcut: ['Ctrl', 'R'],
        onSelect: () => {
          setRunning(false);
          setSecondsLeft(minutes * 60);
        },
      },
    ]);
  }, [running, minutes, setActions]);

  const mm = String(Math.floor(secondsLeft / 60)).padStart(2, '0');
  const ss = String(secondsLeft % 60).padStart(2, '0');
  const progress = minutes > 0 ? 1 - secondsLeft / (minutes * 60) : 0;

  return (
    <div style={{ display: 'grid', gridTemplateColumns: '1fr 270px', flex: 1, minHeight: 0 }}>
      <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: 12, padding: 18 }}>
        <div style={{ position: 'relative', width: 132, height: 132, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
          <svg width="132" height="132" viewBox="0 0 132 132" style={{ transform: 'rotate(-90deg)' }}>
            <circle cx="66" cy="66" r="56" fill="none" stroke="var(--fg-10)" strokeWidth="6" />
            <circle
              cx="66"
              cy="66"
              r="56"
              fill="none"
              stroke="var(--accent)"
              strokeWidth="6"
              strokeLinecap="round"
              strokeDasharray={2 * Math.PI * 56}
              strokeDashoffset={2 * Math.PI * 56 * (1 - progress)}
            />
          </svg>
          <div style={{ position: 'absolute', textAlign: 'center' }}>
            <div style={{ fontSize: 28, fontWeight: 700, fontFamily: 'var(--font-mono)', letterSpacing: '-0.02em' }}>
              {mm}:{ss}
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--color-text-secondary)' }}>{label}</div>
          </div>
        </div>

        <div style={{ width: '100%', maxWidth: 300, display: 'flex', flexDirection: 'column', gap: 5 }}>
          {INTERVALS.map((iv) => (
            <button
              key={iv.label}
              onClick={() => selectPreset(iv.minutes, iv.label)}
              style={{
                display: 'flex',
                alignItems: 'center',
                gap: 10,
                padding: '7px 12px',
                borderRadius: 8,
                border: label === iv.label ? '1px solid var(--fg-20)' : '1px solid var(--fg-5)',
                background: label === iv.label ? 'rgba(255,255,255,0.08)' : 'rgba(255,255,255,0.03)',
                color: 'var(--color-text-primary)',
                fontSize: 13,
                cursor: 'pointer',
                textAlign: 'left',
              }}
            >
              <span>{iv.emoji}</span>
              <span style={{ fontWeight: 500 }}>{iv.label}</span>
              <span style={{ color: 'var(--color-text-tertiary)', marginLeft: 'auto', fontFamily: 'var(--font-mono)', fontSize: 12 }}>
                {String(iv.minutes).padStart(2, '0')}:00
              </span>
            </button>
          ))}
        </div>

        <div style={{ display: 'flex', gap: 8 }}>
          <button className="ray-btn primary" onClick={() => setRunning((r) => !r)}>
            {running ? <><Pause size={14} /> Pause</> : <><Play size={14} /> Start</>}
          </button>
          <button className="ray-btn" onClick={() => { setRunning(false); setSecondsLeft(minutes * 60); }}>
            <RotateCcw size={14} /> Reset
          </button>
        </div>
      </div>

      <div style={{ borderLeft: '1px solid var(--color-border-separator)', padding: 12, overflowY: 'auto' }}>
        <div className="ray-section-title" style={{ paddingLeft: 4 }}>Recent Sessions</div>
        {sessions.length === 0 ? (
          <div style={{ padding: 12, fontSize: 12, color: 'var(--color-text-tertiary)' }}>
            <Timer size={16} style={{ marginBottom: 4 }} /> Complete a session to log it here.
          </div>
        ) : (
          sessions.map((s) => (
            <div key={s.id} style={{ padding: '7px 6px', borderBottom: '1px solid var(--fg-5)', fontSize: 12 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <strong>{s.label}</strong>
                <span className="ray-tag accent">{s.durationMinutes}m</span>
              </div>
              <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', marginTop: 2 }}>
                {new Date(s.startedAt).toLocaleString()}
              </div>
            </div>
          ))
        )}
      </div>
    </div>
  );
};
