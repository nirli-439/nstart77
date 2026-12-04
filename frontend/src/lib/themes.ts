import type { CustomTheme } from './bridge';
import { EXTRA_THEMES } from './extraThemes';
import { applyLookAndFeel, setLookAndFeelSettings } from './lookAndFeel';

export const BUNDLED_THEMES: CustomTheme[] = [
  {
    id: 'raycast-dark',
    name: 'Raycast Dark',
    appearance: 'dark',
    background: '#222124',
    backgroundSecondary: '#1b1a1d',
    foreground: '#ffffff',
    accent: '#ff6363',
    opacity: 0.97,
    radius: 12,
    fontScale: 1.0,
  },
  {
    id: 'raycast-light',
    name: 'Raycast Light',
    appearance: 'light',
    background: '#f8f8fa',
    backgroundSecondary: '#eeeef2',
    foreground: '#111113',
    accent: '#138af2',
    opacity: 0.97,
    radius: 12,
    fontScale: 1.0,
  },
  {
    id: 'obsidian-blue',
    name: 'Obsidian Blue',
    appearance: 'dark',
    background: '#141821',
    backgroundSecondary: '#0d1017',
    foreground: '#eef2ff',
    accent: '#4fa3f8',
    opacity: 0.96,
    radius: 12,
    fontScale: 1.0,
  },
  {
    id: 'midnight-rose',
    name: 'Midnight Rose',
    appearance: 'dark',
    background: '#1e161d',
    backgroundSecondary: '#140f14',
    foreground: '#fdf2f8',
    accent: '#f472b6',
    opacity: 0.95,
    radius: 14,
    fontScale: 1.0,
  },
  {
    id: 'nord-frost',
    name: 'Nord Frost',
    appearance: 'dark',
    background: '#242933',
    backgroundSecondary: '#1d212a',
    foreground: '#eceff4',
    accent: '#88c0d0',
    opacity: 0.96,
    radius: 10,
    fontScale: 1.0,
  },
  {
    id: 'catppuccin-mocha',
    name: 'Catppuccin Mocha',
    appearance: 'dark',
    background: '#1e1e2e',
    backgroundSecondary: '#181825',
    foreground: '#cdd6f4',
    accent: '#cba6f7',
    opacity: 0.96,
    radius: 12,
    fontScale: 1.0,
  },
  ...EXTRA_THEMES,
];

function hexToRgbTuple(hex: string): string {
  const clean = hex.replace('#', '');
  const full = clean.length === 3 ? clean.split('').map((c) => c + c).join('') : clean;
  const num = parseInt(full, 16);
  if (Number.isNaN(num)) return '28, 28, 32';
  return `${(num >> 16) & 255}, ${(num >> 8) & 255}, ${num & 255}`;
}

export function resolveEffectiveThemeId(
  settings: Record<string, string>,
  systemAppearance: 'dark' | 'light' = 'dark'
): string {
  // Every theme application resolves the id from the full settings first, so this is the
  // single place where look & feel overrides (font, density, accent...) learn the latest values.
  setLookAndFeelSettings(settings);
  if (settings.followSystemAppearance === 'true') {
    return systemAppearance === 'light'
      ? (settings.lightThemeId || 'raycast-light')
      : (settings.darkThemeId || 'raycast-dark');
  }
  return settings.themeId || 'raycast-dark';
}

export function applyThemeToDocument(
  themeId: string,
  customThemes: CustomTheme[] = [],
  interfaceSize: string = 'medium'
) {
  const all = [...BUNDLED_THEMES, ...customThemes];
  const theme = all.find((t) => t.id === themeId) ?? BUNDLED_THEMES[0];
  const sizeMultiplier = interfaceSize === 'small' ? 0.92 : interfaceSize === 'large' ? 1.1 : 1;
  const root = document.documentElement;
  root.setAttribute('data-appearance', theme.appearance);
  root.style.colorScheme = theme.appearance;

  const bgRgb = hexToRgbTuple(theme.background);
  const bgSecRgb = hexToRgbTuple(theme.backgroundSecondary);
  const fgRgb = hexToRgbTuple(theme.foreground);
  const accRgb = hexToRgbTuple(theme.accent);

  root.style.setProperty('--window-bg', `rgba(${bgRgb}, ${theme.opacity})`);
  root.style.setProperty('--window-bg-secondary', `rgba(${bgSecRgb}, ${Math.min(1, theme.opacity + 0.03)})`);
  root.style.setProperty('--panel-bg', theme.background);
  root.style.setProperty('--fg', theme.foreground);
  root.style.setProperty('--fg-80', `rgba(${fgRgb}, 0.8)`);
  root.style.setProperty('--fg-60', `rgba(${fgRgb}, 0.6)`);
  root.style.setProperty('--fg-40', `rgba(${fgRgb}, 0.4)`);
  root.style.setProperty('--fg-20', `rgba(${fgRgb}, 0.18)`);
  root.style.setProperty('--fg-10', `rgba(${fgRgb}, 0.09)`);
  root.style.setProperty('--fg-5', `rgba(${fgRgb}, 0.05)`);
  root.style.setProperty('--accent', theme.accent);
  root.style.setProperty('--accent-10', `rgba(${accRgb}, 0.14)`);
  root.style.setProperty('--accent-20', `rgba(${accRgb}, 0.24)`);
  root.style.setProperty('--window-radius', `${theme.radius}px`);
  root.style.setProperty('--font-scale', String((theme.fontScale || 1) * sizeMultiplier));
  applyLookAndFeel(theme, (theme.fontScale || 1) * sizeMultiplier);
}
