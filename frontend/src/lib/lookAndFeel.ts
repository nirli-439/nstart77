import type { CustomTheme } from './bridge';
import '../styles/lookAndFeel.css';

/**
 * Look & feel personalisation layered on top of the active theme.
 *
 * All values are plain string settings (persisted by the host via `settings.set`):
 *   fontFamily        'default' | 'segoe' | 'inter' | 'cascadia' | 'jetbrains' | 'system' | 'custom'
 *   customFontFamily  free-form CSS font name, used when fontFamily === 'custom'
 *   fontScale         number, multiplies the theme/interface-size scale (default 1)
 *   uiDensity         'compact' (default) | 'comfortable'
 *   cornerRadius      '' (theme default) or a px number 0..24
 *   accentOverride    '' (theme default) or #rrggbb
 *   showResultDetails 'true' (default) | 'false'
 *   splashEnabled     'true' (default) | 'false'
 *   splashStyle       'animated' (default) | 'minimal'
 *
 * applyThemeToDocument() calls applyLookAndFeel() after painting the theme, and
 * resolveEffectiveThemeId() feeds the latest settings in via setLookAndFeelSettings(),
 * so every window (launcher, settings, notes) picks changes up live without extra wiring.
 */

export const FONT_OPTIONS: { id: string; label: string; stack: string | null }[] = [
  { id: 'default', label: 'Default (Inter / Segoe UI)', stack: null },
  { id: 'segoe', label: 'Segoe UI Variable', stack: "'Segoe UI Variable Text', 'Segoe UI Variable Display', 'Segoe UI', system-ui, sans-serif" },
  { id: 'system', label: 'System UI', stack: 'system-ui, -apple-system, sans-serif' },
  { id: 'inter', label: 'Inter (if installed)', stack: "'InterVariable', 'Inter', 'Segoe UI Variable Text', 'Segoe UI', sans-serif" },
  { id: 'cascadia', label: 'Cascadia Code / Mono', stack: "'Cascadia Code', 'Cascadia Mono', 'Consolas', monospace" },
  { id: 'jetbrains', label: 'JetBrains Mono (if installed)', stack: "'JetBrains Mono', 'Cascadia Mono', 'Consolas', monospace" },
  { id: 'custom', label: 'Custom…', stack: null },
];

const SPLASH_CACHE_KEY = 'nstart77.splash';

let currentSettings: Record<string, string> = {};
let lastTheme: CustomTheme | null = null;
let lastBaseScale = 1;
let lastSignature = '';

function hexToRgb(hex: string): [number, number, number] | null {
  const clean = (hex || '').trim().replace('#', '');
  const full = clean.length === 3 ? clean.split('').map((c) => c + c).join('') : clean;
  if (!/^[0-9a-fA-F]{6}$/.test(full)) return null;
  const num = parseInt(full, 16);
  return [(num >> 16) & 255, (num >> 8) & 255, num & 255];
}

function sanitizeFontName(raw: string): string {
  // Keep it to a plain family list; strip anything that could break out of the declaration.
  return raw.replace(/[;{}<>]/g, '').trim().slice(0, 120);
}

export function resolveFontStack(settings: Record<string, string>): string | null {
  const id = settings.fontFamily || 'default';
  if (id === 'custom') {
    const name = sanitizeFontName(settings.customFontFamily || '');
    if (!name) return null;
    const quoted = name
      .split(',')
      .map((p) => p.trim())
      .filter(Boolean)
      .map((p) => (/^['"]/.test(p) || /^(serif|sans-serif|monospace|system-ui|cursive)$/.test(p) ? p : `'${p}'`))
      .join(', ');
    return `${quoted}, 'Segoe UI', system-ui, sans-serif`;
  }
  return FONT_OPTIONS.find((f) => f.id === id)?.stack ?? null;
}

function clampNum(raw: string | undefined, min: number, max: number): number | null {
  if (raw == null || raw === '') return null;
  const n = Number(raw);
  if (!Number.isFinite(n)) return null;
  return Math.min(max, Math.max(min, n));
}

/** Stores the latest settings; re-applies overrides if they changed. */
export function setLookAndFeelSettings(settings: Record<string, string> | undefined | null) {
  if (!settings || settings === currentSettings) return;
  currentSettings = settings;
  if (lastTheme) applyLookAndFeel(lastTheme, lastBaseScale);
}

/** Called by applyThemeToDocument after the theme's CSS variables were written. */
export function applyLookAndFeel(theme: CustomTheme, baseFontScale: number) {
  lastTheme = theme;
  lastBaseScale = baseFontScale;
  const s = currentSettings;
  const root = document.documentElement;

  // Font family
  const stack = resolveFontStack(s);
  if (stack) root.style.setProperty('--font-sans', stack);
  else root.style.removeProperty('--font-sans');

  // Font scale (multiplies theme scale * interface size)
  const userScale = clampNum(s.fontScale, 0.8, 1.4) ?? 1;
  root.style.setProperty('--font-scale', String(+(baseFontScale * userScale).toFixed(4)));

  // Density
  root.setAttribute('data-density', s.uiDensity === 'comfortable' ? 'comfortable' : 'compact');

  // Corner radius
  const radius = clampNum(s.cornerRadius, 0, 24);
  const effRadius = radius ?? theme.radius;
  root.style.setProperty('--window-radius', `${effRadius}px`);
  root.style.setProperty('--row-radius', `${Math.max(0, Math.round(effRadius * 0.6))}px`);
  if (radius != null) root.setAttribute('data-custom-radius', 'true');
  else root.removeAttribute('data-custom-radius');

  // Accent override
  const accent = hexToRgb(s.accentOverride || '') ? (s.accentOverride as string) : theme.accent;
  const accRgb = hexToRgb(accent) ?? [255, 99, 99];
  root.style.setProperty('--accent', accent);
  root.style.setProperty('--accent-10', `rgba(${accRgb.join(', ')}, 0.14)`);
  root.style.setProperty('--accent-20', `rgba(${accRgb.join(', ')}, 0.24)`);

  // Result details toggle (consumed by CSS + ResultRowDetails)
  root.setAttribute('data-row-details', s.showResultDetails === 'false' ? 'off' : 'on');

  writeSplashCache(theme, accent);
}

/**
 * Persist the colours/options the boot splash in index.html needs *before* React or
 * the bridge are available (it reads this synchronously from localStorage).
 */
function writeSplashCache(theme: CustomTheme, accent: string) {
  const s = currentSettings;
  const fg = hexToRgb(theme.foreground) ?? [255, 255, 255];
  const cfg = {
    appearance: theme.appearance,
    bg: theme.background,
    fg: theme.foreground,
    muted: `rgba(${fg.join(', ')}, 0.55)`,
    track: `rgba(${fg.join(', ')}, 0.10)`,
    accent,
    enabled: s.splashEnabled !== 'false',
    style: s.splashStyle === 'minimal' ? 'minimal' : 'animated',
  };
  // Only touch the splash once real settings have been seen, so a first paint with empty
  // settings never overwrites the user's cached splash colours/preferences.
  if (Object.keys(s).length === 0) return;
  const root = document.documentElement;
  root.style.setProperty('--sp-bg', cfg.bg);
  root.style.setProperty('--sp-fg', cfg.fg);
  root.style.setProperty('--sp-muted', cfg.muted);
  root.style.setProperty('--sp-track', cfg.track);
  root.style.setProperty('--sp-accent', cfg.accent);
  const sig = JSON.stringify(cfg);
  if (sig === lastSignature) return;
  lastSignature = sig;
  try {
    localStorage.setItem(SPLASH_CACHE_KEY, sig);
  } catch { }
}

export interface SplashConfig {
  enabled: boolean;
  style: 'animated' | 'minimal';
}

export function readSplashConfig(): SplashConfig {
  try {
    const raw = localStorage.getItem(SPLASH_CACHE_KEY);
    if (raw) {
      const c = JSON.parse(raw);
      return { enabled: c.enabled !== false, style: c.style === 'minimal' ? 'minimal' : 'animated' };
    }
  } catch { }
  return { enabled: true, style: 'animated' };
}
