import React, { useEffect, useMemo, useState } from 'react';
import { Clock, Copy, Moon, Sun } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  timeFormat: '12h' | '24h';
}

const CITIES: { city: string; country: string; tz: string }[] = [
  { city: 'Tel Aviv', country: 'Israel', tz: 'Asia/Jerusalem' },
  { city: 'New York', country: 'United States', tz: 'America/New_York' },
  { city: 'San Francisco', country: 'United States', tz: 'America/Los_Angeles' },
  { city: 'London', country: 'United Kingdom', tz: 'Europe/London' },
  { city: 'Berlin', country: 'Germany', tz: 'Europe/Berlin' },
  { city: 'Paris', country: 'France', tz: 'Europe/Paris' },
  { city: 'Dubai', country: 'UAE', tz: 'Asia/Dubai' },
  { city: 'Mumbai', country: 'India', tz: 'Asia/Kolkata' },
  { city: 'Singapore', country: 'Singapore', tz: 'Asia/Singapore' },
  { city: 'Tokyo', country: 'Japan', tz: 'Asia/Tokyo' },
  { city: 'Seoul', country: 'South Korea', tz: 'Asia/Seoul' },
  { city: 'Sydney', country: 'Australia', tz: 'Australia/Sydney' },
  { city: 'Toronto', country: 'Canada', tz: 'America/Toronto' },
  { city: 'São Paulo', country: 'Brazil', tz: 'America/Sao_Paulo' },
  { city: 'UTC', country: 'Coordinated Universal Time', tz: 'UTC' },
];

export const WorldClockView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
  timeFormat,
}) => {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return CITIES;
    return CITIES.filter(
      (c) =>
        c.city.toLowerCase().includes(q) ||
        c.country.toLowerCase().includes(q) ||
        c.tz.toLowerCase().includes(q),
    );
  }, [query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const formatCity = (tz: string) => {
    const timeStr = new Intl.DateTimeFormat('en-US', {
      timeZone: tz,
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hour12: timeFormat === '12h',
    }).format(now);
    const dateStr = new Intl.DateTimeFormat('en-US', {
      timeZone: tz,
      weekday: 'short',
      month: 'short',
      day: 'numeric',
    }).format(now);
    const hour24 = Number(
      new Intl.DateTimeFormat('en-US', { timeZone: tz, hour: 'numeric', hour12: false }).format(now),
    );
    const isDay = hour24 >= 6 && hour24 < 19;
    return { timeStr, dateStr, isDay };
  };

  const current = filtered[selectedIndex];

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    const { timeStr, dateStr } = formatCity(current.tz);
    setActions([
      {
        id: 'copy-time',
        title: `Copy ${current.city} Time (${timeStr})`,
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          const text = `${current.city}: ${timeStr} (${dateStr})`;
          await callBridge('clipboard.copyText', { text });
          showToast(`Copied ${text}`);
        },
      },
      {
        id: 'copy-iso',
        title: 'Copy Current ISO-8601 UTC',
        shortcut: ['Ctrl', 'C'],
        icon: <Clock size={14} />,
        onSelect: async () => {
          const iso = new Date().toISOString();
          await callBridge('clipboard.copyText', { text: iso });
          showToast(`Copied ${iso}`);
        },
      },
    ]);
  }, [current, now, timeFormat, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title">World Clock · Live</div>
      {filtered.map((c, idx) => {
        const { timeStr, dateStr, isDay } = formatCity(c.tz);
        return (
          <div
            key={c.tz}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={async () => {
              const text = `${c.city}: ${timeStr} (${dateStr})`;
              await callBridge('clipboard.copyText', { text });
              showToast(`Copied ${text}`);
            }}
          >
            <div className="ray-row-icon">
              {isDay ? <Sun size={15} style={{ color: 'var(--yellow)' }} /> : <Moon size={15} style={{ color: 'var(--blue)' }} />}
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title">{c.city}</span>
              <span className="ray-row-subtitle">{c.country} · {dateStr}</span>
            </div>
            <div className="ray-row-accessories">
              <span className="ray-tag" style={{ fontFamily: 'var(--font-mono)', fontSize: 12 }}>{timeStr}</span>
            </div>
          </div>
        );
      })}
    </div>
  );
};
