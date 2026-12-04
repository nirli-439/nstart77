import React from 'react';
import {
  AI_LANGUAGES, AI_PROVIDERS, AI_SETTING_CUSTOM, AI_SETTING_LANGUAGE, AI_SETTING_PROVIDER,
  getAiLanguage, getAiProvider, parseCustomAiCommands, serializeCustomAiCommands,
} from '../lib/aiCommands';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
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

/** "AI Commands" settings: default provider, translation language, custom command list. */
export const AiSettingsSection: React.FC<Props> = ({ settings, updateSetting }) => {
  const provider = getAiProvider(settings);
  const language = getAiLanguage(settings);
  const custom = parseCustomAiCommands(settings[AI_SETTING_CUSTOM]);

  return (
    <>
      <div className="ray-settings-section-title">AI Commands</div>
      <div className="ray-settings-group">
        <SettingsRow
          title="Default AI Provider"
          desc="Used by AI Commands (Summarize, Rewrite, Translate...) and Ask AI About Clipboard. ChatGPT and Claude open in your browser."
        >
          <select className="ray-input" style={{ width: 220 }} value={provider} onChange={(e) => updateSetting(AI_SETTING_PROVIDER, e.target.value)}>
            {AI_PROVIDERS.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </SettingsRow>
        <SettingsRow title="Translate To" desc="Target language for the AI Translate command">
          <select className="ray-input" style={{ width: 220 }} value={language} onChange={(e) => updateSetting(AI_SETTING_LANGUAGE, e.target.value)}>
            {!AI_LANGUAGES.includes(language) && <option value={language}>{language}</option>}
            {AI_LANGUAGES.map((l) => <option key={l} value={l}>{l}</option>)}
          </select>
        </SettingsRow>
        <SettingsRow
          title={`Custom AI Commands (${custom.length})`}
          desc={custom.length
            ? custom.map((c) => c.name).join(', ')
            : 'Create them in the launcher: open "AI Commands" and pick "Create Custom AI Command" (placeholders {clipboard}, {query}).'}
        >
          {custom.length > 0 && (
            <button
              className="ray-btn"
              onClick={() => {
                if (window.confirm('Delete all custom AI commands?')) updateSetting(AI_SETTING_CUSTOM, serializeCustomAiCommands([]));
              }}
            >
              Clear All
            </button>
          )}
        </SettingsRow>
      </div>
    </>
  );
};
