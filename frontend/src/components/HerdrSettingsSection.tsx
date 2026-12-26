import React, { useCallback, useEffect, useState } from 'react';
import { FolderOpen, RefreshCw, Rocket } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { HERDR_AGENTS, herdrSettings, refreshHerdr, type HerdrStatus } from '../lib/herdr';
import { onToolInstalled, ToolSetupBanner } from '../lib/requiredTools';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
  flash: (msg: string) => void;
}

const SettingsRow: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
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

/** Settings → Herdr: status / one-click install, root-search toggles, new-space defaults. */
export const HerdrSettingsSection: React.FC<Props> = ({ settings, updateSetting, flash }) => {
  const cfg = herdrSettings(settings);
  const [status, setStatus] = useState<HerdrStatus | null>(null);
  const load = useCallback(async () => {
    const st = await callBridge<HerdrStatus>('herdr.status').catch(() => null);
    if (st) setStatus(st);
    return st;
  }, []);
  useEffect(() => {
    load();
    return onToolInstalled((id) => {
      if (id === 'herdr') {
        load();
        refreshHerdr(true);
      }
    });
  }, [load]);

  return (
    <>
      <div className="ray-settings-group">
        <SettingsRow
          title={status?.installed ? `Herdr ${status.running ? '(Running)' : '(Not Running)'}` : status ? 'Herdr Not Installed' : 'Checking Herdr...'}
          desc={status?.installed
            ? `${status.appPath}${status.coreInstalled ? '' : ' · herdr-core (hc) not found: sending prompts needs it'}`
            : 'Terminal workspaces for AI coding agents (herdr.dev). Install it below to jump to spaces and prompt agents from root search.'}
        >
          <button className="ray-btn" onClick={async () => { await load(); await refreshHerdr(true); flash('Refreshed Herdr status'); }}>
            <RefreshCw size={13} /> Refresh
          </button>
          {status?.installed && (
            <button
              className="ray-btn primary"
              onClick={async () => {
                const res = await callBridge<{ ok: boolean; message: string }>('herdr.open').catch(() => null);
                if (res?.message) flash(res.message);
                load();
              }}
            >
              <Rocket size={13} /> Open Herdr
            </button>
          )}
        </SettingsRow>
      </div>
      {status && !status.installed && <ToolSetupBanner ids={['herdr']} showToast={flash} title="Install Herdr" />}

      <div className="ray-settings-section-title">Root Search</div>
      <div className="ray-settings-group">
        <SettingsRow
          title="Enable Herdr Integration"
          desc='Type codex, agy, claude or gemini followed by a request. Press Enter for a new local space, or Ctrl+O to choose its folder. Works in Simple mode.'
        >
          <Toggle checked={cfg.enabled} onChange={(v) => updateSetting('herdrEnabled', String(v))} />
        </SettingsRow>
        {settings.simpleMode === 'false' && <SettingsRow
          title="Show Agents in Root Search"
          desc='Each agent appears as "Claude Code in <space>" with its status. Enter shows it, Tab or Ctrl+Enter types a prompt into it'
        >
          <Toggle checked={cfg.showAgents} onChange={(v) => updateSetting('herdrShowAgents', String(v))} />
        </SettingsRow>}
      </div>

      <div className="ray-settings-section-title">New Agent Space</div>
      <div className="ray-settings-group">
        {settings.simpleMode === 'false' && <SettingsRow title="Default Agent" desc='Used for “herdr” followed by a task. A named tool always starts that tool.'>
          <select className="ray-input" style={{ width: 220 }} value={cfg.defaultAgent} onChange={(e) => updateSetting('herdrDefaultAgent', e.target.value)}>
            {HERDR_AGENTS.map((a) => <option key={a.id} value={a.id}>{a.label}</option>)}
          </select>
        </SettingsRow>}
        <SettingsRow title="Default Folder" desc={cfg.defaultFolder || 'Your home folder (Ctrl+O on a new-space row picks another one)'}>
          <button
            className="ray-btn"
            onClick={async () => {
              const picked = await callBridge<string | null>('files.pickFolder', { title: 'Default folder for new Herdr spaces' }).catch(() => null);
              if (!picked) return;
              await updateSetting('herdrDefaultFolder', picked);
              flash('Updated default Herdr folder');
            }}
          >
            <FolderOpen size={13} /> Browse...
          </button>
          {cfg.defaultFolder && (
            <button className="ray-btn" onClick={() => updateSetting('herdrDefaultFolder', '')}>
              Clear
            </button>
          )}
        </SettingsRow>
      </div>
    </>
  );
};
