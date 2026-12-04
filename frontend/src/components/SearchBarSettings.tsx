import React, { useEffect, useState } from 'react';
import { BUILTIN_BANGS, clearSearchHistory, loadSearchHistory, parseCustomBangs, SEARCH_SCOPES, settingOn, WEB_ENGINES } from '../lib/searchBar';

/**
 * Settings → General → "Search Bar": toggles for the launcher search-bar features
 * (history, scopes, bangs, ghost completion, hints, path/colour detection, web fallbacks).
 * All values are plain "true"/"false" strings; anything missing counts as ON.
 */
interface Props {
  settings: Record<string, string | undefined>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
  flash: (msg: string) => void;
}

const Toggle: React.FC<{ checked: boolean; onChange: (next: boolean) => void }> = ({ checked, onChange }) => (
  <button type="button" role="switch" aria-checked={checked} className={`ray-toggle ${checked ? 'is-on' : ''}`} onClick={() => onChange(!checked)} />
);

const Row: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
  </div>
);

const scopeAliases = SEARCH_SCOPES.map((s) => s.aliases[0]).join(', ');
const builtinBangs = BUILTIN_BANGS.map((b) => `!${b.key}`).join(' ');

export const SearchBarSettings: React.FC<Props> = ({ settings, updateSetting, flash }) => {
  const toggle = (key: string, title: string, desc: string) => (
    <Row title={title} desc={desc}>
      <Toggle checked={settingOn(settings, key)} onChange={(v) => updateSetting(key, String(v))} />
    </Row>
  );
  const savedBangs = typeof settings.searchBangs === 'string' ? settings.searchBangs : '';
  const [bangDraft, setBangDraft] = useState(savedBangs);
  useEffect(() => setBangDraft(savedBangs), [savedBangs]);
  const parsedCount = parseCustomBangs(bangDraft).length;
  const engineId = typeof settings.webSearchEngine === 'string' && WEB_ENGINES.some((e) => e.id === settings.webSearchEngine)
    ? settings.webSearchEngine
    : 'google';
  const [historyCount, setHistoryCount] = useState(() => loadSearchHistory().length);

  return (
    <>
      <div className="ray-settings-section-title">Search Bar</div>
      <div className="ray-settings-group">
        {toggle('searchHistoryEnabled', 'Search History', 'Press ↑ in an empty search bar to bring back previous searches (last 50, stored locally)')}
        <Row title="Clear Search History" desc={`${historyCount} saved ${historyCount === 1 ? 'search' : 'searches'}`}>
          <button
            className="ray-btn"
            disabled={historyCount === 0}
            onClick={() => {
              clearSearchHistory();
              setHistoryCount(0);
              flash('Search history cleared');
            }}
          >
            Clear
          </button>
        </Row>
        {toggle('searchScopes', 'Scoped Search Prefixes', `Type a prefix and a space (${scopeAliases}…) to search one kind of result. Backspace removes the chip`)}
        {toggle('searchGhostComplete', 'Inline Autocomplete', 'Show the selected result’s full title as ghost text; Tab or → accepts it')}
        {toggle('searchRotatingHints', 'Rotating Placeholder Hints', 'Cycle helpful examples in the empty search bar')}
        {toggle('searchPathDetect', 'Open Typed Paths', 'Typing C:\\…, \\\\server\\share, ~\\… or %APPDATA% offers Open / Reveal / Terminal')}
        {toggle('searchColorPreview', 'Colour Preview', 'Typing #ff6363, rgb(…) or hsl(…) shows a swatch with HEX / RGB / HSL copy actions')}
        {toggle('searchWebFallbacks', 'YouTube & GitHub Fallbacks', 'Add “Search YouTube” and “Search GitHub” to the “Use … with” actions')}
        <Row title="Default Web Search" desc="Listed first in the “Use … with” fallback actions">
          <select
            className="ray-input"
            style={{ width: 160 }}
            value={engineId}
            onChange={(e) => updateSetting('webSearchEngine', e.target.value)}
          >
            {WEB_ENGINES.map((e) => (
              <option key={e.id} value={e.id}>{e.name}</option>
            ))}
          </select>
        </Row>
        {toggle('searchBangsEnabled', 'Quick Web Search (!bangs)', `Type “!” to list them, e.g. “!yt lofi”. Built in: ${builtinBangs}`)}
        <div className="ray-settings-row" style={{ flexDirection: 'column', alignItems: 'stretch', gap: 8 }}>
          <div className="ray-settings-row-info">
            <div className="ray-settings-row-title">Custom Bangs</div>
            <div className="ray-settings-row-desc">
              One per line: <code>key | Name | https://site/search?q={'{q}'}</code> (or <code>key = url</code>). Same key overrides a built-in.
            </div>
          </div>
          <textarea
            className="ray-input"
            rows={4}
            spellCheck={false}
            placeholder={'jira | Jira | https://example.atlassian.net/issues/?jql=text~"{q}"\nmdn = https://developer.mozilla.org/search?q={q}'}
            value={bangDraft}
            onChange={(e) => setBangDraft(e.target.value)}
            style={{ width: '100%', height: 'auto', minHeight: 72, padding: 8, fontFamily: 'var(--font-mono)', fontSize: 12, resize: 'vertical' }}
          />
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
            <span className="ray-settings-row-desc">{parsedCount} valid custom {parsedCount === 1 ? 'bang' : 'bangs'}</span>
            <button
              className="ray-btn primary"
              disabled={bangDraft === savedBangs}
              onClick={async () => {
                await updateSetting('searchBangs', bangDraft);
                flash('Bangs saved');
              }}
            >
              Save Bangs
            </button>
          </div>
        </div>
      </div>
    </>
  );
};
