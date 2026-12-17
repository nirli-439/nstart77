import React, { useCallback, useEffect, useState } from 'react';
import { Coffee, Download, ExternalLink, Keyboard, Monitor, Power, Rocket, Trash2 } from 'lucide-react';
import { callBridge, onBridgeEvent } from '../lib/bridge';
import {
  addonBadge,
  addonCall,
  fetchAddons,
  fetchKeepAwake,
  parseKeepAwake,
  refreshAddons,
  type AddonStatus,
  type KeepAwakeStatus,
} from '../lib/addons';

interface Props {
  flash: (msg: string) => void;
  openTab: (tab: string) => void;
}

const Toggle: React.FC<{ checked: boolean; disabled?: boolean; onChange: (next: boolean) => void }> = ({ checked, disabled, onChange }) => (
  <button type="button" role="switch" aria-checked={checked} disabled={disabled} className={`ray-toggle ${checked ? 'is-on' : ''}`} onClick={() => onChange(!checked)} />
);

const Row: React.FC<{ title: React.ReactNode; desc?: React.ReactNode; icon?: React.ReactNode; children?: React.ReactNode }> = ({ title, desc, icon, children }) => (
  <div className="ray-settings-row">
    {icon && <div style={{ marginRight: 10, flexShrink: 0 }}>{icon}</div>}
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
  </div>
);

function statusText(a: AddonStatus): string {
  if (a.busy) return `${a.busy}...`;
  if (a.builtIn) return a.enabled ? 'Built in · on' : 'Built in · off';
  if (!a.installed) return a.enabled ? 'Not installed yet' : 'Not installed';
  return a.running ? 'Installed · running' : 'Installed';
}

const fmtUntil = (ms: number) => new Date(ms).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });

/** Settings → Add-ons: every add-on with on/off, install / uninstall / open, and "replace the Windows one". */
export const AddonsSettingsSection: React.FC<Props> = ({ flash, openTab }) => {
  const [addons, setAddons] = useState<AddonStatus[] | null>(null);
  const [ka, setKa] = useState<KeepAwakeStatus | null>(null);
  const [working, setWorking] = useState<string>('');
  const [awakeApp, setAwakeApp] = useState('');

  const load = useCallback(async () => {
    const [a, k] = await Promise.all([fetchAddons(), fetchKeepAwake()]);
    setAddons(a);
    setKa(k);
  }, []);

  useEffect(() => {
    load();
    const off1 = onBridgeEvent('addons:changed', () => { load(); });
    const off2 = onBridgeEvent('keepAwake:changed', (p) => setKa(parseKeepAwake(p)));
    const off3 = onBridgeEvent('downloadsStack:changed', () => { load(); });
    const off4 = onBridgeEvent<{ id: string; line: string }>('addons:progress', (p) => { if (p?.line) setWorking(`${p.id}: ${p.line}`); });
    return () => { off1(); off2(); off3(); off4(); };
  }, [load]);

  const call = async (key: string, method: string, params: Record<string, unknown>) => {
    setWorking(key);
    try {
      const res = await addonCall(method, params);
      if (res.message) flash(res.message);
      else if (!res.ok) flash('Something went wrong');
    } finally {
      setWorking('');
      await load();
      refreshAddons(true);
    }
  };

  if (!addons) return <div className="ray-settings-group"><Row title="Loading add-ons..." /></div>;

  const byId = (id: string) => addons.find((a) => a.id === id);
  const windows = addons.filter((a) => a.kind === 'window');
  const keepAwake = byId('keep-awake');
  const apps = addons.filter((a) => a.kind === 'companion' || a.kind === 'external');
  const busy = (a: AddonStatus) => !!working || !!a.busy;

  return (
    <>
      <div className="ray-settings-row-desc" style={{ margin: '0 2px 14px' }}>
        Add-ons are optional apps for nstart77. The built-in ones open in their own window, get their own taskbar button and Start
        menu shortcut, and can replace the Windows tool on its usual shortcut. Search their names in the launcher to open,
        install or replace them.
      </div>

      <div className="ray-settings-section-title">Built-in apps</div>
      <div className="ray-settings-group">
        {windows.map((a) => (
          <React.Fragment key={a.id}>
            <Row icon={addonBadge(a.id, 13)} title={a.name} desc={<>{a.description}<br /><span style={{ opacity: 0.75 }}>{statusText(a)}{a.enabled ? ` · Start menu: "${a.name} (nstart77)"` : ''}</span></>}>
              {a.enabled && (
                <button className="ray-btn" disabled={busy(a)} onClick={() => call(a.id, 'addons.open', { id: a.id })}>
                  <Rocket size={13} /> Open
                </button>
              )}
              <Toggle checked={a.enabled} disabled={busy(a)} onChange={(v) => call(a.id, 'addons.setEnabled', { id: a.id, enabled: v })} />
            </Row>
            {a.canReplace && a.enabled && (
              <Row
                icon={<span style={{ width: 22, display: 'inline-flex', justifyContent: 'center', color: 'var(--color-text-tertiary)' }}><Keyboard size={14} /></span>}
                title={`Replace ${a.replaces} (${a.replaceHotkey})`}
                desc={a.replaced
                  ? `${a.replaceHotkey} opens nstart77's ${a.name}.${a.id === 'task-manager' ? ' Windows Task Manager is still one click away in its Actions (Ctrl+K).' : ''}`
                  : `Off: ${a.replaceHotkey} opens ${a.replaces} as usual.`}
              >
                <Toggle checked={a.replaced} disabled={busy(a)} onChange={(v) => call(a.id, 'addons.setReplace', { id: a.id, on: v })} />
              </Row>
            )}
          </React.Fragment>
        ))}
      </div>

      {keepAwake && (
        <>
          <div className="ray-settings-section-title">Keep Awake</div>
          <div className="ray-settings-group">
            <Row icon={addonBadge('keep-awake', 13)} title="Keep Awake" desc={<>{keepAwake.description}<br /><span style={{ opacity: 0.75 }}>Also in the tray menu and root search: "awake", "awake 2h", "caffeine until 18:00", "awake while chrome", "awake off"</span></>}>
              <Toggle checked={keepAwake.enabled} disabled={!!working} onChange={(v) => call('keep-awake', 'addons.setEnabled', { id: 'keep-awake', enabled: v })} />
            </Row>
            {keepAwake.enabled && (
              <>
                <Row
                  icon={<span style={{ width: 22, display: 'inline-flex', justifyContent: 'center', color: ka?.active ? '#F59E0B' : 'var(--color-text-tertiary)' }}><Coffee size={14} /></span>}
                  title={ka?.active ? 'Keeping your PC awake' : 'Your PC can sleep normally'}
                  desc={ka?.active
                    ? ka.mode === 'until' ? `Until ${fmtUntil(ka.until)}` : ka.mode === 'app' ? `While ${ka.app} is running${ka.appRunning ? '' : ' (waiting for it to start)'}` : 'Until you turn it off'
                    : 'Start a session:'}
                >
                  {ka?.active ? (
                    <button className="ray-btn primary" onClick={() => call('ka', 'keepAwake.stop', {})}><Power size={13} /> Turn Off</button>
                  ) : (
                    <>
                      <button className="ray-btn primary" onClick={() => call('ka', 'keepAwake.start', { minutes: 0 })}>On</button>
                      <button className="ray-btn" onClick={() => call('ka', 'keepAwake.start', { minutes: 30 })}>30 min</button>
                      <button className="ray-btn" onClick={() => call('ka', 'keepAwake.start', { minutes: 60 })}>1 h</button>
                      <button className="ray-btn" onClick={() => call('ka', 'keepAwake.start', { minutes: 120 })}>2 h</button>
                      <button className="ray-btn" onClick={() => call('ka', 'keepAwake.start', { minutes: 240 })}>4 h</button>
                    </>
                  )}
                </Row>
                <Row title="While an app is running" desc="Stays awake while the app runs and stops when you close it (process name, e.g. chrome, obs64, vlc)">
                  <input
                    className="ray-input"
                    style={{ width: 150 }}
                    placeholder="chrome"
                    value={awakeApp}
                    onChange={(e) => setAwakeApp(e.target.value)}
                    onKeyDown={(e) => { if (e.key === 'Enter' && awakeApp.trim()) call('ka', 'keepAwake.start', { app: awakeApp.trim() }); }}
                  />
                  <button className="ray-btn" disabled={!awakeApp.trim()} onClick={() => call('ka', 'keepAwake.start', { app: awakeApp.trim() })}>Start</button>
                </Row>
                <Row
                  icon={<span style={{ width: 22, display: 'inline-flex', justifyContent: 'center', color: 'var(--color-text-tertiary)' }}><Monitor size={14} /></span>}
                  title="Keep the screen on too"
                  desc="Off: only sleep is blocked and the screen can still turn off. On: the screen stays on as well (good for presentations)"
                >
                  <Toggle checked={!!ka?.keepDisplay} onChange={(v) => { callBridge('keepAwake.setDisplay', { on: v }).then(load); }} />
                </Row>
              </>
            )}
          </div>
        </>
      )}

      <div className="ray-settings-section-title">Companion apps</div>
      <div className="ray-settings-group">
        {apps.map((a) => (
          <Row
            key={a.id}
            icon={addonBadge(a.id, 13)}
            title={a.name}
            desc={<>{a.description}<br /><span style={{ opacity: 0.75 }}>{statusText(a)}{a.lastError ? ` · last error: ${a.lastError}` : ''}{working.startsWith(`${a.id}: `) ? ` · ${working.slice(a.id.length + 2)}` : ''}</span></>}
          >
            {a.installed ? (
              <>
                <button className="ray-btn" disabled={busy(a)} onClick={() => call(a.id, 'addons.open', { id: a.id })}><Rocket size={13} /> Open</button>
                {a.settingsTab ? (
                  <button className="ray-btn" onClick={() => openTab(a.settingsTab)}>Settings</button>
                ) : (
                  <button className="ray-btn" disabled={busy(a)} onClick={() => call(a.id, 'addons.uninstall', { id: a.id })}><Trash2 size={13} /> Uninstall</button>
                )}
              </>
            ) : (
              <button className="ray-btn primary" disabled={busy(a)} onClick={() => call(a.id, 'addons.install', { id: a.id })}>
                <Download size={13} /> {a.busy === 'Installing' || working === a.id ? 'Installing...' : 'Install'}
              </button>
            )}
            {a.homepage && (
              <button className="ray-btn" title="Website" onClick={() => { callBridge('quicklinks.open', { url: a.homepage }); }}><ExternalLink size={13} /></button>
            )}
            <Toggle checked={a.enabled} disabled={busy(a)} onChange={(v) => call(a.id, 'addons.setEnabled', { id: a.id, enabled: v })} />
          </Row>
        ))}
      </div>
      <div className="ray-settings-row-desc" style={{ margin: '8px 2px 0' }}>
        Turning a companion app on installs it if it's missing. Downloads Stack updates itself from GitHub; Mister Download Manager
        installs and uninstalls through winget.
      </div>
    </>
  );
};
