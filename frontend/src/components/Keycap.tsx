import React from 'react';

export function Shortcut({ keys }: { keys: string[] }) {
  return (
    <span className="ray-shortcut">
      {keys.map((k, i) => (
        <kbd key={`${k}-${i}`} className="ray-kbd">
          {k}
        </kbd>
      ))}
    </span>
  );
}

export function HighlightText({ text, indices }: { text: string; indices?: number[] }) {
  if (!indices || indices.length === 0) return <>{text}</>;
  const set = new Set(indices);
  const parts: React.ReactNode[] = [];
  let buf = '';
  let inMark = false;

  for (let i = 0; i < text.length; i++) {
    const marked = set.has(i);
    if (marked !== inMark) {
      if (buf) parts.push(inMark ? <mark key={i}>{buf}</mark> : <span key={i}>{buf}</span>);
      buf = text[i];
      inMark = marked;
    } else {
      buf += text[i];
    }
  }
  if (buf) parts.push(inMark ? <mark key="end">{buf}</mark> : <span key="end">{buf}</span>);
  return <>{parts}</>;
}

export function WindowLayoutThumb({
  x,
  y,
  w,
  h,
  id,
}: {
  x: number;
  y: number;
  w: number;
  h: number;
  id?: string;
}) {
  // Raycast-style crisp blue rounded-square badge with white inner geometry
  return (
    <svg width="20" height="20" viewBox="0 0 20 20" fill="none" style={{ flexShrink: 0 }}>
      <defs>
        <linearGradient id="wmBlue" x1="0" y1="0" x2="0" y2="20" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#40A4FF" />
          <stop offset="100%" stopColor="#1B74E4" />
        </linearGradient>
      </defs>
      <rect width="20" height="20" rx="5" fill="url(#wmBlue)" />
      {id === 'almost-maximize' || id === 'toggle-fullscreen' || id === 'maximize' ? (
        <path
          d={
            id === 'almost-maximize'
              ? 'M6 14L14 6M14 6H10M14 6V10M6 14H10M6 14V10'
              : 'M5.5 9V5.5H9M14.5 11V14.5H11'
          }
          stroke="#FFFFFF"
          strokeWidth="1.7"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      ) : id === 'layout-development' ? (
        <>
          <rect x="3.5" y="4" width="7.5" height="12" rx="1.6" fill="#FFFFFF" />
          <rect x="12.5" y="4" width="4" height="5.2" rx="1.2" fill="#FFFFFF" fillOpacity="0.85" />
          <rect x="12.5" y="10.8" width="4" height="5.2" rx="1.2" fill="#FFFFFF" fillOpacity="0.85" />
        </>
      ) : (
        <>
          <rect x="3.25" y="3.75" width="13.5" height="12.5" rx="2.2" stroke="#FFFFFF" strokeOpacity="0.45" strokeWidth="1.2" />
          <rect
            x={4 + x * 12}
            y={4.5 + y * 11}
            width={Math.max(2.2, w * 12)}
            height={Math.max(2.2, h * 11)}
            rx="1.5"
            fill="#FFFFFF"
          />
        </>
      )}
    </svg>
  );
}
