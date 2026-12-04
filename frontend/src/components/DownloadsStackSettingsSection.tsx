import React, { useCallback, useEffect, useState } from 'react';
import { AlertTriangle, Download, ExternalLink, Pin, RefreshCw, Rocket, Trash2 } from 'lucide-react';
import { callBridge, onBridgeEvent } from '../lib/bridge';
import {
  downloadsStackCall,
  downloadsStackEnabled,
  fetchDownloadsStackStatus,
  refreshDownloadsStack,
  type DownloadsStackStatus,
} from '../lib/downloadsStack';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
  flash: (msg: string) => void;
}

const SettingsRow: React.FC<{ title: string; desc?: React.ReactNode; children?: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
  </div>
);

const Toggle: React.FC<{ checked: boolean; onChange: (next: boolean) => void }> = ({ checked, onChange }) => (
  <button type="button" role="switch" aria-checked={checked} className={`ray-toggle ${checked ? 'is-on' : ''}`} onClick={() => onChange(!checked)} />
);

/** Settings → Downloads Stack: enable (default on), status/version, install/update/uninstall, open, pin, hotkey. */
export const DownloadsStackSettingsSection: React.FC<Props> = ({ settings, updateSetting, flash }) => {
  const enabled = downloadsStackEnabled(settings);
  const [st, setSt] = useState<DownloadsStackStatus | null>(null);
  const [working, setWorking] = useState<string | null>(null);

  const load = useCallback(async (checkUpdate = false) => {
    const s = await fetchDownloadsStackStatus(checkUpdate);
    if (s) setSt(s);
    return s;
  }, []);

  useEffect(() => {
    load(true);
    return onBridgeEvent('downloadsStack:changed', () => { load(); });
  }, [load]);

  const run = async (label: string, method: Parameters<typeof downloadsStackCall>[0]) => {
    setWorking(label);
    try {
      const res = await downloadsStackCall(method);
      if (res.message) flash(res.message);
    } finally {
      setWorking(null);
      await load();
      refreshDownloadsStack(true);
    }
  };

  const setEnabled = async (on: boolean) => {
    await updateSetting('downloadsStackEnabled', String(on));
    if (on && st && !st.installed) run('Installing', 'install');
  };

  const busy = !!working || !!st?.busy;
  const title = !st
    ? 'Checking Downloads Stack...'
    : st.busy
      ? `Downloads Stack (${st.busy}...)`
      : st.installed
        ? `Downloads Stack ${st.version ? `${st.version.startsWith('v') ? '' : 'v'}${st.version} ` : ''}${st.running ? '(Running)' : '(Not Running)'}`
        : 'Downloads Stack Not Installed';

  const desc = !st
    ? 'Mac-style Downloads stack for Windows'
    : st.installed
      ? [
        st.path,
        st.autostart ? 'starts with Windows' : 'not starting with Windows (tray → Start with Windows)',
        st.pinned ? 'pinned to the taskbar' : null,
        st.updateAvailable ? `update ${st.latestVersion} available` : st.latestVersion && st.managed ? 'up to date' : null,
        !st.managed ? 'existing install adopted (updates only when you click Update)' : null,
      ].filter(Boolean).join(' · ')
      : enabled
        ? 'A Mac-style Downloads stack for Windows. nstart77 installs it automatically shortly after startup, or install it now.'
        : 'A Mac-style Downloads stack for Windows. Turn it on below, or install it now.';

  return (
    <>
      <div className="ray-settings-group">
        <SettingsRow title={title} desc={<>{desc}{st?.lastError ? <><br />Last error: {st.lastError}</> : null}</>}>
          <button className="ray-btn" disabled={busy} onClick={async () => { await load(true); flash('Refreshed Downloads Stack status'); }}>
            <RefreshCw size={13} /> Refresh
          </button>
          {st?.installed && (
            <button className="ray-btn primary" disabled={busy} onClick={() => run('Opening', 'open')}>
              <Rocket size={13} /> Open
            </button>
          )}
        </SettingsRow>
        <SettingsRow
          title="Include Downloads Stack"
          desc="Keep Downloads Stack installed and up to date (installs it in the background if it's missing, checks for a new release once a day)"
        >
          <Toggle checked={enabled} onChange={(v) => { setEnabled(v); }} />
        </SettingsRow>
      </div>

      <div className="ray-settings-section-title">App</div>
      <div className="ray-settings-group">
        {!st?.installed ? (
          <SettingsRow title="Install Downloads Stack" desc="Downloads the latest release from GitHub to %LOCALAPPDATA%\Programs\DownloadsStack, adds a Start menu shortcut and starts it with Windows">
            <button className="ray-btn primary" disabled={busy || !st} onClick={() => { updateSetting('downloadsStackEnabled', 'true'); run('Installing', 'install'); }}>
              <Download size={13} /> {working === 'Installing' || st?.busy === 'Installing' ? 'Installing...' : 'Install'}
            </button>
          </SettingsRow>
        ) : (
          <>
            <SettingsRow
              title={st.updateAvailable ? `Update to ${st.latestVersion}` : 'Update'}
              desc={st.running ? 'Downloads the latest release; restarts Downloads Stack if it is running' : 'Downloads the latest release from GitHub'}
            >
              <button className="ray-btn" disabled={busy} onClick={() => run('Checking', 'checkUpdate')}>
                <RefreshCw size={13} /> Check
              </button>
              <button className={`ray-btn ${st.updateAvailable ? 'primary' : ''}`} disabled={busy} onClick={() => run('Updating', 'install')}>
                <Download size={13} /> {working === 'Updating' || st.busy === 'Updating' ? 'Updating...' : st.updateAvailable ? 'Update' : 'Reinstall Latest'}
              </button>
            </SettingsRow>
            <SettingsRow
              title="Pin to Taskbar"
              desc={st.pinned
                ? 'Pinned. Clicking the taskbar icon toggles the stack'
                : 'Windows 11 only lets you pin apps yourself: Nova shows how (right-click "Downloads Stack" in Start → Pin to taskbar)'}
            >
              <button className="ray-btn" disabled={busy || st.pinned} onClick={() => run('Pinning', 'pin')}>
                <Pin size={13} /> {st.pinned ? 'Pinned' : 'Pin to Taskbar'}
              </button>
            </SettingsRow>
            <SettingsRow title="Uninstall Downloads Stack" desc="Closes it and removes the app, its Start menu shortcut and its start-with-Windows entry">
              <button
                className="ray-btn"
                disabled={busy}
                onClick={async () => {
                  await updateSetting('downloadsStackEnabled', 'false');
                  run('Uninstalling', 'uninstall');
                }}
              >
                <Trash2 size={13} /> Uninstall
              </button>
            </SettingsRow>
          </>
        )}
        <SettingsRow title="Source" desc="Open-source on GitHub (nirli-439/DownloadsStack)">
          <button className="ray-btn" onClick={() => { callBridge('quicklinks.open', { url: st?.repoUrl || 'https://github.com/nirli-439/DownloadsStack' }); }}>
            <ExternalLink size={13} /> GitHub
          </button>
        </SettingsRow>
      </div>

      <div className="ray-settings-section-title">Hotkey</div>
      <div className="ray-settings-group">
        <SettingsRow
          title="Show Downloads Stack"
          desc={st && st.hotkeyConflicts.length > 0
            ? (
              <span style={{ color: '#F59E0B', display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <AlertTriangle size={12} /> nstart77 also uses {st.hotkey}: {st.hotkeyConflicts.join(', ')}. Change it there so Downloads Stack gets the key.
              </span>
            )
            : 'Downloads Stack\'s own global hotkey (set by the app; root search "Downloads Stack" works too)'}
        >
          <kbd className="ray-kbd">{st?.hotkey || 'Ctrl+Alt+D'}</kbd>
        </SettingsRow>
      </div>
    </>
  );
};
