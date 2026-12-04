import React, { useEffect, useState } from 'react';

/**
 * React layer of the startup splash. Uses the exact markup/classes of the static splash in
 * index.html (styles + theme colours + Minimal/Off classes are set there from the cached
 * splash config), so the hand-over from HTML -> React is pixel-identical.
 */
export const BootSplash: React.FC<{ status: string }> = ({ status }) => (
  <div className="nsplash" aria-busy="true" aria-live="polite">
    <div className="nsplash-mark">
      <div className="nsplash-glow" />
      <div className="nsplash-badge">&#x2726;</div>
    </div>
    <div className="nsplash-title">nstart77</div>
    <div className="nsplash-status">{status}</div>
    <div className="nsplash-track">
      <div className="nsplash-bar" />
    </div>
  </div>
);

/**
 * Mount once inside the real UI: a copy of the splash that fades out over the freshly painted
 * interface and then unmounts itself. Purely visual: pointer-events are disabled, so input is
 * never blocked, and it never delays readiness.
 */
export const BootSplashFade: React.FC = () => {
  const [visible, setVisible] = useState(() => !document.documentElement.classList.contains('sp-off'));
  useEffect(() => {
    if (!visible) return;
    const id = window.setTimeout(() => setVisible(false), 280);
    return () => window.clearTimeout(id);
  }, [visible]);
  if (!visible) return null;
  return (
    <div className="nsplash-fade" aria-hidden="true">
      <BootSplash status="Ready" />
    </div>
  );
};
