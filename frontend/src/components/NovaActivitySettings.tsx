import React, { useEffect, useState } from 'react';
import { callBridge } from '../lib/bridge';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
}

interface ActivitySource {
  id: string;
  name: string;
  settingKey: string;
  available: boolean;
  running: boolean;
  state: string;
}

const Row: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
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

/** Built-in sources, shown before the host answers (and if it can't). The host's list wins. */
const FALLBACK_SOURCES: ActivitySource[] = [
  { id: 'herdr', name: 'Herdr agents', settingKey: 'novaActivity.herdr', available: true, running: false, state: '' },
];

/**
 * Settings → General → Nova: "App activity". Nova jumps with a green check (or an amber "!") when an app
 * it recognizes finishes a task. One toggle per source, listed by the host (tips.activityStatus), so new
 * sources show up here without frontend changes.
 */
export const NovaActivitySettings: React.FC<Props> = ({ settings, updateSetting }) => {
  const [sources, setSources] = useState<ActivitySource[]>(FALLBACK_SOURCES);
  const novaOn = settings.tipsAssistant !== 'false';
  const on = novaOn && settings.novaActivity !== 'false';
  const activityConfiguration = JSON.stringify(Object.entries(settings)
    .filter(([key]) => key.startsWith('novaActivity') || key === 'tipsAssistant' || key === 'herdrEnabled').sort());

  useEffect(() => {
    let alive = true;
    const load = () =>
      callBridge<{ sources?: ActivitySource[] }>('tips.activityStatus')
        .then((st) => { if (alive && st?.sources?.length) setSources(st.sources); })
        .catch(() => {});
    load();
    // Settings changes start/stop sources a moment later; refresh their state.
    const t = window.setTimeout(load, 1500);
    return () => { alive = false; window.clearTimeout(t); };
  }, [activityConfiguration]);

  const preview = (kind: string) => { callBridge('tips.previewActivity', { kind }).catch(() => {}); };

  return (
    <>
      <Row
        title="Nova App Activity"
        desc="When an app Nova recognizes finishes a task, Nova jumps holding a green check and shows the task in a thought cloud. Click the cloud to jump to it. Quiet while snoozed or in fullscreen (you get the badge instead)"
      >
        <button className="ray-btn" disabled={!on} onClick={() => preview('done')}>Preview</button>
        <button className="ray-btn" disabled={!on} onClick={() => preview('needsInput')}>Needs Input</button>
        <Toggle checked={settings.novaActivity !== 'false'} disabled={!novaOn} onChange={(v) => updateSetting('novaActivity', String(v))} />
      </Row>
      {sources.map((s) => (
        <Row
          key={s.id}
          title={`Celebrate ${s.name}`}
          desc={
            !s.available
              ? `${s.name}: not installed or its integration is off`
              : s.running
                ? `Watching (${s.state})`
                : 'Nova reacts when one of them finishes or needs you'
          }
        >
          <Toggle checked={settings[s.settingKey] !== 'false'} disabled={!on} onChange={(v) => updateSetting(s.settingKey, String(v))} />
        </Row>
      ))}
      <Row title="Celebrate When Input Is Needed" desc='A gentler hop with an amber "!" when an agent waits for your approval or an answer'>
        <Toggle checked={settings.novaActivityNeedsInput !== 'false'} disabled={!on} onChange={(v) => updateSetting('novaActivityNeedsInput', String(v))} />
      </Row>
      <Row title="App Activity Sound" desc="A soft chime with each celebration">
        <Toggle checked={settings.novaActivitySound !== 'false'} disabled={!on} onChange={(v) => updateSetting('novaActivitySound', String(v))} />
      </Row>
    </>
  );
};
