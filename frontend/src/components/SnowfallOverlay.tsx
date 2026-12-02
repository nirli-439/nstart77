import React from 'react';

interface SnowflakeSpec {
  left: string;
  size: number;
  duration: number;
  delay: number;
  drift: number;
  opacity: number;
  glyph: string;
}

// Deterministic lightweight flake layout so re-renders never allocate or shift positions.
const SNOWFLAKES: SnowflakeSpec[] = [
  { left: '3%', size: 11, duration: 7.5, delay: -1.2, drift: 18, opacity: 0.45, glyph: '❄' },
  { left: '8%', size: 6, duration: 6.2, delay: -3.8, drift: -14, opacity: 0.35, glyph: '•' },
  { left: '12%', size: 13, duration: 8.8, delay: -2.1, drift: 22, opacity: 0.38, glyph: '❅' },
  { left: '17%', size: 7, duration: 5.9, delay: -4.4, drift: -12, opacity: 0.42, glyph: '•' },
  { left: '22%', size: 10, duration: 7.1, delay: -0.6, drift: 15, opacity: 0.34, glyph: '❄' },
  { left: '26%', size: 14, duration: 9.4, delay: -5.2, drift: -20, opacity: 0.40, glyph: '❆' },
  { left: '31%', size: 6, duration: 6.5, delay: -2.9, drift: 12, opacity: 0.32, glyph: '•' },
  { left: '36%', size: 12, duration: 8.1, delay: -6.1, drift: -16, opacity: 0.46, glyph: '❄' },
  { left: '41%', size: 8, duration: 6.8, delay: -1.7, drift: 20, opacity: 0.36, glyph: '❅' },
  { left: '46%', size: 11, duration: 7.9, delay: -4.0, drift: -18, opacity: 0.44, glyph: '❄' },
  { left: '51%', size: 6, duration: 5.6, delay: -0.9, drift: 14, opacity: 0.33, glyph: '•' },
  { left: '56%', size: 13, duration: 9.0, delay: -3.3, drift: -22, opacity: 0.39, glyph: '❅' },
  { left: '61%', size: 9, duration: 6.9, delay: -5.7, drift: 16, opacity: 0.41, glyph: '❄' },
  { left: '66%', size: 6, duration: 6.1, delay: -2.4, drift: -10, opacity: 0.35, glyph: '•' },
  { left: '71%', size: 12, duration: 8.4, delay: -4.8, drift: 19, opacity: 0.45, glyph: '❆' },
  { left: '76%', size: 10, duration: 7.3, delay: -1.1, drift: -15, opacity: 0.37, glyph: '❄' },
  { left: '81%', size: 7, duration: 6.0, delay: -3.6, drift: 13, opacity: 0.40, glyph: '•' },
  { left: '86%', size: 13, duration: 8.7, delay: -6.5, drift: -20, opacity: 0.43, glyph: '❅' },
  { left: '91%', size: 10, duration: 7.4, delay: -2.0, drift: 16, opacity: 0.36, glyph: '❄' },
  { left: '96%', size: 6, duration: 6.4, delay: -4.9, drift: -14, opacity: 0.34, glyph: '•' },
  { left: '15%', size: 9, duration: 9.8, delay: -7.2, drift: 24, opacity: 0.28, glyph: '❄' },
  { left: '48%', size: 10, duration: 10.2, delay: -8.1, drift: -22, opacity: 0.28, glyph: '❅' },
  { left: '79%', size: 9, duration: 9.5, delay: -6.8, drift: 18, opacity: 0.30, glyph: '❄' },
];

export const SnowfallOverlay: React.FC<{ active?: boolean }> = React.memo(({ active = true }) => {
  if (!active) return null;

  return (
    <div className="ray-snow-layer" aria-hidden="true">
      {SNOWFLAKES.map((flake, idx) => (
        <span
          key={idx}
          className="ray-snowflake"
          style={
            {
              left: flake.left,
              fontSize: `${flake.size}px`,
              opacity: flake.opacity,
              animationDuration: `${flake.duration}s`,
              animationDelay: `${flake.delay}s`,
              '--snow-drift': `${flake.drift}px`,
            } as React.CSSProperties
          }
        >
          {flake.glyph}
        </span>
      ))}
    </div>
  );
});
