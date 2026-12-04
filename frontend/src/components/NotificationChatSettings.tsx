import React, { useEffect, useState } from 'react';
import { callBridge } from '../lib/bridge';
import { parseNotifChatStatus, type NotifChatStatus } from '../lib/notifChat';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
}

const Row: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0, flexWrap: 'wrap', justifyContent: 'flex-end' }}>{children}</div>
  </div>
);

const Toggle: React.FC<{ checked: boolean; disabled?: boolean; onChange: (next: boolean) => void }> = ({ checked, disabled, onChange }) => (
  <button
    type="button"
    role="switch"
    aria-checked={checked}
    disabled={disabled}
    className={`ray-toggle ${checked ? 'is-on' : ''}`}
    style={disabled ? { opacity: 0.45 } : undefined}
    onClick={() => onChange(!checked)}
  />
);

/**
 * Settings → General → Nova: "Notification Chat". Windows notifications show as chat bubbles next to Nova,
 * optionally replacing the Windows pop-ups (host: NotificationChatService.cs).
 */
export const NotificationChatSettings: React.FC<Props> = ({ settings, updateSetting }) => {
  const [st, setSt] = useState<NotifChatStatus | null>(null);
  const on = settings.notifChat !== 'false';

  useEffect(() => {
    let alive = true;
    const load = () => callBridge<unknown>('notifChat.status').then((r) => { if (alive) setSt(parseNotifChatStatus(r)); }).catch(() => {});
    load();
    const t = window.setTimeout(load, 1500);
    return () => { alive = false; window.clearTimeout(t); };
  }, [settings]);

  const denied = st && on && st.access !== 'Allowed' && st.access !== 'unknown';

  return (
    <>
      <Row
        title="Notification Chat"
        desc={
          denied
            ? 'Windows is blocking access to notifications. Turn on Settings → Privacy & security → Notifications → "Let apps access your notifications", then toggle this off and on'
            : `Notifications from your apps pop up as chat bubbles next to Nova. Messages from the same sender join one bubble; click to open the app. Quiet in fullscreen or Do Not Disturb (Nova's badge shows them instead)${st && st.count ? ` · ${st.count} recent` : ''}`
        }
      >
        <button className="ray-btn" disabled={!on} onClick={() => { callBridge('notifChat.preview').catch(() => {}); }}>Preview</button>
        <button className="ray-btn" disabled={!on} onClick={() => { callBridge('notifChat.open').catch(() => {}); }}>Open Chat</button>
        <Toggle checked={on} onChange={(v) => updateSetting('notifChat', String(v))} />
      </Row>
      <Row
        title="Replace Windows Pop-ups"
        desc="Hide Windows' own notification banners so only Nova's bubbles show. Notifications stay in Windows' Notification Center. System alerts and calls keep their Windows pop-up (they can have buttons). Restored when turned off or when nstart77 quits"
      >
        <Toggle checked={settings.notifChatHideBanners !== 'false'} disabled={!on} onChange={(v) => updateSetting('notifChatHideBanners', String(v))} />
      </Row>
      {st && st.muted.length > 0 && (
        <Row title="Muted Apps" desc="No bubbles from these apps (they still appear in the chat). Click one to unmute">
          {st.muted.map((m) => (
            <button
              key={m.appId}
              className="ray-btn"
              title={m.appId}
              onClick={() => { callBridge<unknown>('notifChat.unmute', { appId: m.appId }).then((r) => setSt(parseNotifChatStatus(r))).catch(() => {}); }}
            >
              {m.name} ✕
            </button>
          ))}
        </Row>
      )}
    </>
  );
};
