import React, { useEffect, useMemo, useRef, useState } from 'react';
import { RotateCcw } from 'lucide-react';
import type { ActionItem } from '../components/ActionPanel';

const PROMPTS = [
  'The quick brown fox jumps over the lazy dog while clean shortcuts keep every workflow effortless and fast.',
  'Minimal tools stay out of your way until you summon them with a single keystroke and finish the task in seconds.',
  'Sharp typography balanced contrast and keyboard first navigation make daily desktop work feel remarkably fluid.',
  'Local storage keeps your clipboard history snippets quicklinks and floating notes private on your own machine.',
];

export const TypingPracticeView: React.FC<{ setActions: (actions: ActionItem[]) => void }> = ({ setActions }) => {
  const [promptIdx, setPromptIdx] = useState(0);
  const [typed, setTyped] = useState('');
  const [startTime, setStartTime] = useState<number | null>(null);
  const [endTime, setEndTime] = useState<number | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  const target = PROMPTS[promptIdx];

  const reset = (nextIdx?: number) => {
    setPromptIdx(nextIdx ?? Math.floor(Math.random() * PROMPTS.length));
    setTyped('');
    setStartTime(null);
    setEndTime(null);
    setTimeout(() => inputRef.current?.focus(), 20);
  };

  useEffect(() => {
    inputRef.current?.focus();
    setActions([
      { id: 'restart', title: 'New Typing Prompt', shortcut: ['Ctrl', 'R'], icon: <RotateCcw size={14} />, onSelect: () => reset() },
    ]);
  }, [setActions]);

  const stats = useMemo(() => {
    let correct = 0;
    for (let i = 0; i < typed.length; i++) {
      if (typed[i] === target[i]) correct++;
    }
    const accuracy = typed.length > 0 ? Math.round((correct / typed.length) * 100) : 100;
    const elapsedMin = startTime ? Math.max(0.01, ((endTime ?? Date.now()) - startTime) / 60000) : 0;
    const wpm = elapsedMin > 0 ? Math.round((correct / 5) / elapsedMin) : 0;
    return { accuracy, wpm, done: typed.length >= target.length };
  }, [typed, target, startTime, endTime]);

  return (
    <div style={{ padding: 24, display: 'flex', flexDirection: 'column', gap: 18, flex: 1, justifyContent: 'center' }} onClick={() => inputRef.current?.focus()}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <div style={{ display: 'flex', gap: 16 }}>
          <div>
            <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>WPM</div>
            <div style={{ fontSize: 24, fontWeight: 700, fontFamily: 'var(--font-mono)', color: 'var(--accent)' }}>{stats.wpm}</div>
          </div>
          <div>
            <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>ACCURACY</div>
            <div style={{ fontSize: 24, fontWeight: 700, fontFamily: 'var(--font-mono)' }}>{stats.accuracy}%</div>
          </div>
        </div>
        <button className="ray-btn" onClick={() => reset()}>
          <RotateCcw size={14} /> New Text
        </button>
      </div>

      <div style={{ padding: 18, borderRadius: 10, background: 'var(--color-surface-card)', border: '1px solid var(--fg-10)', fontFamily: 'var(--font-mono)', fontSize: 16, lineHeight: 1.7, letterSpacing: '0.01em' }}>
        {target.split('').map((ch, idx) => {
          let color = 'var(--color-text-tertiary)';
          let bg = 'transparent';
          if (idx < typed.length) {
            if (typed[idx] === ch) color = 'var(--green)';
            else {
              color = 'var(--red)';
              bg = 'rgba(255, 99, 99, 0.18)';
            }
          } else if (idx === typed.length) {
            bg = 'var(--accent-20)';
            color = 'var(--color-text-primary)';
          }
          return (
            <span key={idx} style={{ color, background: bg, borderRadius: 2 }}>
              {ch}
            </span>
          );
        })}
      </div>

      <input
        ref={inputRef}
        value={typed}
        onChange={(e) => {
          const val = e.target.value.slice(0, target.length);
          if (!startTime && val.length > 0) setStartTime(Date.now());
          setTyped(val);
          if (val.length >= target.length && !endTime) setEndTime(Date.now());
        }}
        placeholder="Click here and start typing..."
        className="ray-input"
        style={{ fontFamily: 'var(--font-mono)' }}
      />
    </div>
  );
};
