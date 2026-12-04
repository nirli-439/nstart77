import React, { useRef, useState } from 'react';
import { Download, RotateCcw, Upload } from 'lucide-react';
import { callBridge, CustomTheme } from '../lib/bridge';
import { FONT_OPTIONS } from '../lib/lookAndFeel';
import { BUNDLED_THEMES, resolveEffectiveThemeId } from '../lib/themes';

/**
 * Settings → General: "Look & Feel", "Result Rows" and "Startup Splash" groups plus theme
 * import/export. Every control writes a plain string setting through updateSetting(), which the
 * host persists and broadcasts (settings:changed), so the launcher re-applies it live.
 */

interface Props {
  settings: Record<string, string>;
  systemAppearance: 'dark' | 'light';
  customThemes: CustomTheme[];
  updateSetting: (key: string, value: string) => void | Promise<void>;
  onThemesChanged: (list: CustomTheme[]) => void;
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

const ResetBtn: React.FC<{ onClick: () => void; title?: string }> = ({ onClick, title = 'Reset to theme default' }) => (
  <button className="ray-btn" title={title} style={{ width: 28, height: 28, padding: 0 }} onClick={onClick}>
    <RotateCcw size={13} />
  </button>
);

const ACCENT_PRESETS = ['#ff6363', '#ff9217', '#ffc531', '#59d499', '#56c2ff', '#4f7cff', '#a485ff', '#f472b6'];

function isHex(v: string | undefined): v is string {
  return !!v && /^#[0-9a-fA-F]{6}$/.test(v);
}

function validateTheme(raw: unknown): CustomTheme | string {
  if (!raw || typeof raw !== 'object') return 'Expected a JSON object';
  const t = raw as Record<string, unknown>;
  for (const k of ['background', 'foreground', 'accent'] as const) {
    if (!isHex(t[k] as string)) return `"${k}" must be a #rrggbb colour`;
  }
  const name = typeof t.name === 'string' && t.name.trim() ? t.name.trim().slice(0, 60) : 'Imported Theme';
  const idBase = typeof t.id === 'string' && t.id.trim() ? t.id.trim() : name;
  let id = idBase.toLowerCase().replace(/[^a-z0-9-]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 48) || 'imported-theme';
  // Never overwrite a built-in theme id.
  if (BUNDLED_THEMES.some((b) => b.id === id)) id = `custom-${id}`;
  const num = (v: unknown, def: number, min: number, max: number) => {
    const n = typeof v === 'number' ? v : Number(v);
    return Number.isFinite(n) ? Math.min(max, Math.max(min, n)) : def;
  };
  return {
    id,
    name,
    appearance: t.appearance === 'light' ? 'light' : 'dark',
    background: t.background as string,
    backgroundSecondary: isHex(t.backgroundSecondary as string) ? (t.backgroundSecondary as string) : (t.background as string),
    foreground: t.foreground as string,
    accent: t.accent as string,
    opacity: num(t.opacity, 0.97, 0.5, 1),
    radius: Math.round(num(t.radius, 12, 0, 24)),
    fontScale: num(t.fontScale, 1, 0.8, 1.4),
  };
}

export const LookAndFeelSettings: React.FC<Props> = ({ settings, systemAppearance, customThemes, updateSetting, onThemesChanged, flash }) => {
  const [importText, setImportText] = useState('');
  const [showImport, setShowImport] = useState(false);
  const fileRef = useRef<HTMLInputElement>(null);

  const fontFamily = settings.fontFamily || 'default';
  const fontScale = Number(settings.fontScale || '1') || 1;
  const density = settings.uiDensity === 'comfortable' ? 'comfortable' : 'compact';
  const radius = settings.cornerRadius ?? '';
  const accent = settings.accentOverride ?? '';

  const activeTheme = (() => {
    const id = resolveEffectiveThemeId(settings, systemAppearance);
    return [...BUNDLED_THEMES, ...customThemes].find((t) => t.id === id) ?? BUNDLED_THEMES[0];
  })();

  const exportTheme = async () => {
    const theme: CustomTheme = {
      ...activeTheme,
      accent: isHex(accent) ? accent : activeTheme.accent,
      radius: radius !== '' ? Number(radius) : activeTheme.radius,
    };
    const json = JSON.stringify({ ...theme, $schema: 'nstart77-theme/v1' }, null, 2);
    try {
      await callBridge('clipboard.copyText', { text: json });
    } catch { }
    try {
      const blob = new Blob([json], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `${theme.id}.nstart77-theme.json`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 2000);
    } catch { }
    flash(`"${theme.name}" copied to clipboard as JSON`);
  };

  const importTheme = async (text: string) => {
    let parsed: unknown;
    try {
      parsed = JSON.parse(text);
    } catch {
      flash('Invalid JSON');
      return;
    }
    const list = Array.isArray(parsed) ? parsed : [parsed];
    let lastId = '';
    let count = 0;
    for (const item of list) {
      const res = validateTheme(item);
      if (typeof res === 'string') {
        flash(`Import failed: ${res}`);
        return;
      }
      const updated = await callBridge<CustomTheme[]>('themes.upsert', res);
      if (Array.isArray(updated)) onThemesChanged(updated);
      lastId = res.id;
      count++;
    }
    if (lastId) {
      await updateSetting('followSystemAppearance', 'false');
      await updateSetting('themeId', lastId);
    }
    setImportText('');
    setShowImport(false);
    flash(count === 1 ? 'Theme imported & applied' : `${count} themes imported`);
  };

  return (
    <>
      <div className="ray-settings-section-title">Look &amp; Feel</div>
      <div className="ray-settings-group">
        <Row title="Font" desc="Interface typeface. Fonts must be installed on this PC.">
          <select className="ray-input" style={{ width: 210 }} value={fontFamily} onChange={(e) => updateSetting('fontFamily', e.target.value)}>
            {FONT_OPTIONS.map((f) => (
              <option key={f.id} value={f.id}>{f.label}</option>
            ))}
          </select>
        </Row>
        {fontFamily === 'custom' && (
          <Row title="Custom Font Name" desc="Any installed font family, e.g. Fira Sans or IBM Plex Sans">
            <input
              className="ray-input"
              style={{ width: 210 }}
              placeholder="Font family name"
              defaultValue={settings.customFontFamily ?? ''}
              onBlur={(e) => updateSetting('customFontFamily', e.target.value.trim())}
              onKeyDown={(e) => {
                if (e.key === 'Enter') updateSetting('customFontFamily', (e.target as HTMLInputElement).value.trim());
              }}
            />
          </Row>
        )}
        <Row title="Font Size" desc={`Scales all text (${Math.round(fontScale * 100)}%), on top of Interface Size`}>
          <input
            className="lf-range"
            type="range"
            min={0.8}
            max={1.4}
            step={0.05}
            value={fontScale}
            onChange={(e) => updateSetting('fontScale', e.target.value)}
          />
          {fontScale !== 1 && <ResetBtn title="Reset to 100%" onClick={() => updateSetting('fontScale', '1')} />}
        </Row>
        <Row title="Density" desc="Row height and spacing in result lists">
          <div className="ray-size-group">
            {(['compact', 'comfortable'] as const).map((d) => (
              <button
                key={d}
                className={`ray-size-btn ${density === d ? 'is-active' : ''}`}
                style={{ width: 'auto', padding: '0 10px', fontSize: 12 }}
                onClick={() => updateSetting('uiDensity', d)}
              >
                {d === 'compact' ? 'Compact' : 'Comfortable'}
              </button>
            ))}
          </div>
        </Row>
        <Row title="Corner Radius" desc={radius === '' ? `Theme default (${activeTheme.radius}px)` : `${radius}px window, rows follow`}>
          <input
            className="lf-range"
            type="range"
            min={0}
            max={24}
            step={1}
            value={radius === '' ? activeTheme.radius : Number(radius)}
            onChange={(e) => updateSetting('cornerRadius', e.target.value)}
          />
          {radius !== '' && <ResetBtn onClick={() => updateSetting('cornerRadius', '')} />}
        </Row>
        <Row title="Accent Colour" desc={isHex(accent) ? `Custom ${accent}` : `Theme default (${activeTheme.accent})`}>
          <div className="lf-swatch-row">
            {ACCENT_PRESETS.map((c) => (
              <button
                key={c}
                className={`lf-swatch ${accent.toLowerCase() === c ? 'is-active' : ''}`}
                style={{ background: c }}
                title={c}
                onClick={() => updateSetting('accentOverride', c)}
              />
            ))}
            <input
              type="color"
              title="Pick any colour"
              value={isHex(accent) ? accent : activeTheme.accent}
              onChange={(e) => updateSetting('accentOverride', e.target.value)}
              style={{ width: 28, height: 24, border: 'none', background: 'transparent', padding: 0, cursor: 'pointer' }}
            />
            {isHex(accent) && <ResetBtn onClick={() => updateSetting('accentOverride', '')} />}
          </div>
        </Row>
        <Row title="Theme Import / Export" desc="Share themes as JSON. Export copies the active theme (with your accent/radius) to the clipboard and saves a file.">
          <button className="ray-btn" onClick={exportTheme}>
            <Download size={13} /> Export
          </button>
          <button className="ray-btn" onClick={() => setShowImport((v) => !v)}>
            <Upload size={13} /> Import
          </button>
        </Row>
        {showImport && (
          <div className="ray-settings-row" style={{ flexDirection: 'column', alignItems: 'stretch', gap: 8 }}>
            <textarea
              className="ray-input lf-textarea"
              placeholder='Paste theme JSON, e.g. {"name":"My Theme","appearance":"dark","background":"#1e1e2e","foreground":"#cdd6f4","accent":"#f5c2e7"}'
              value={importText}
              onChange={(e) => setImportText(e.target.value)}
            />
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
              <input
                ref={fileRef}
                type="file"
                accept=".json,application/json"
                style={{ display: 'none' }}
                onChange={async (e) => {
                  const file = e.target.files?.[0];
                  if (file) setImportText(await file.text());
                  e.target.value = '';
                }}
              />
              <button className="ray-btn" onClick={() => fileRef.current?.click()}>Choose File…</button>
              <button className="ray-btn primary" disabled={!importText.trim()} onClick={() => importTheme(importText)}>
                Import &amp; Apply
              </button>
            </div>
          </div>
        )}
      </div>

      <div className="ray-settings-section-title">Results</div>
      <div className="ray-settings-group">
        <Row title="Show Details in Results" desc='Muted extra info in rows: install folder / "Store app" and usage hints like "2h ago" or "used 12×"'>
          <Toggle checked={settings.showResultDetails !== 'false'} onChange={(v) => updateSetting('showResultDetails', String(v))} />
        </Row>
      </div>

      <div className="ray-settings-section-title">Startup Splash</div>
      <div className="ray-settings-group">
        <Row title="Show Splash Screen" desc="Branded loading animation while nstart77 starts. Turning it off never slows startup; you just see the plain theme background.">
          <Toggle checked={settings.splashEnabled !== 'false'} onChange={(v) => updateSetting('splashEnabled', String(v))} />
        </Row>
        <Row title="Splash Style" desc="Animated: icon glow, title, status and shimmer. Minimal: small icon and progress bar only.">
          <select
            className="ray-input"
            style={{ width: 150 }}
            disabled={settings.splashEnabled === 'false'}
            value={settings.splashStyle === 'minimal' ? 'minimal' : 'animated'}
            onChange={(e) => updateSetting('splashStyle', e.target.value)}
          >
            <option value="animated">Animated</option>
            <option value="minimal">Minimal</option>
          </select>
        </Row>
      </div>
    </>
  );
};
