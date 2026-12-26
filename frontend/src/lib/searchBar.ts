/**
 * Search-bar logic for the root launcher (pure, no React):
 *  - scoped search prefixes ("app ", "command ", "file ", Hebrew aliases) shown as a chip
 *  - query history (Up arrow in an empty bar), persisted in localStorage
 *  - "!bang" quick web searches (built-in + user-defined in Settings)
 *  - default web-search engine for the "Use … with" fallbacks
 *  - colour (#hex / rgb() / hsl()) and filesystem-path detection
 *  - rotating placeholder hints, inline ghost-text completion and RTL detection
 *
 * Every settings value is read defensively: settings arrive as a loose string map and may be
 * missing, empty or written by an older build.
 */

import type { BuiltinRoute } from '../data/commands';

type Settings = Record<string, string | undefined>;

/** A setting that defaults to ON unless explicitly "false". */
export function settingOn(settings: Settings | null | undefined, key: string): boolean {
  const v = settings?.[key];
  return typeof v !== 'string' || v.trim().toLowerCase() !== 'false';
}

// ---------------------------------------------------------------------------------------------
// Scoped search
// ---------------------------------------------------------------------------------------------

export interface ScopeRowLike {
  id: string;
  tag?: string;
  section: string;
}

export interface SearchScope {
  id: string;
  label: string;
  /** First alias is the canonical one (used when re-serialising a query for history). */
  aliases: string[];
  /** 'filter' narrows root results; 'route' jumps into a dedicated view with the rest of the query. */
  kind: 'filter' | 'route';
  route?: BuiltinRoute;
  match?: (row: ScopeRowLike) => boolean;
}

const notFallback = (r: ScopeRowLike) => !r.id.startsWith('fallback:') && !r.id.startsWith('instant:');

export const SEARCH_SCOPES: SearchScope[] = [
  { id: 'apps', label: 'Apps', aliases: ['app', 'apps', 'אפליקציה', 'אפליקציות'], kind: 'filter', match: (r) => notFallback(r) && (r.tag === 'Application' || r.tag === 'Game') },
  { id: 'commands', label: 'Commands', aliases: ['command', 'commands', 'פקודה', 'פקודות'], kind: 'filter', match: (r) => r.id.startsWith('cmd:') || r.id.startsWith('ext:') || r.id.startsWith('script') },
  { id: 'games', label: 'Games', aliases: ['game', 'games', 'משחק', 'משחקים'], kind: 'filter', match: (r) => notFallback(r) && r.tag === 'Game' },
  { id: 'notes', label: 'Notes', aliases: ['note', 'notes', 'פתק', 'פתקים'], kind: 'filter', match: (r) => r.id.startsWith('note:') },
  { id: 'snippets', label: 'Snippets', aliases: ['snip', 'snippet', 'snippets'], kind: 'filter', match: (r) => r.id.startsWith('sn:') },
  { id: 'links', label: 'Quicklinks', aliases: ['ql', 'link', 'links'], kind: 'filter', match: (r) => r.id.startsWith('ql:') },
  { id: 'projects', label: 'Projects', aliases: ['proj', 'project', 'projects', 'פרויקט'], kind: 'filter', match: (r) => r.id.startsWith('project:') },
  { id: 'ssh', label: 'SSH Hosts', aliases: ['ssh'], kind: 'filter', match: (r) => r.id.startsWith('ssh:') },
  { id: 'docker', label: 'Docker', aliases: ['docker'], kind: 'filter', match: (r) => r.id.startsWith('docker:') },
  { id: 'files', label: 'Files', aliases: ['file', 'files', 'קובץ', 'קבצים'], kind: 'route', route: 'files' },
  { id: 'clipboard', label: 'Clipboard', aliases: ['clip', 'clipboard', 'לוח'], kind: 'route', route: 'clipboard' },
];

/** Only "cmd " followed by a command is an execution request. Keep bare "cmd" searchable. */
export function parseCmdQuery(text: string): string | null {
  return /^cmd[ \t]+(.+)$/i.exec(text.trim())?.[1] ?? null;
}

export function findScope(id: string | null | undefined): SearchScope | null {
  if (!id) return null;
  return SEARCH_SCOPES.find((s) => s.id === id) ?? null;
}

/**
 * "app chrome" -> { scope: Apps, rest: "chrome" }. Requires the alias to be followed by whitespace,
 * so typing "app" alone never scopes (it still matches "App…" titles).
 */
export function detectScopePrefix(text: string, simple = false): { scope: SearchScope; rest: string } | null {
  const m = /^(\S+)\s+([\s\S]*)$/.exec(text);
  if (!m) return null;
  const alias = m[1].toLowerCase();
  const scope = SEARCH_SCOPES.find((s) => s.aliases.includes(alias));
  if (simple && scope && !['apps', 'commands', 'files', 'clipboard'].includes(scope.id)) return null;
  return scope ? { scope, rest: m[2] } : null;
}

export function serializeScopedQuery(scope: SearchScope | null, query: string): string {
  return scope ? `${scope.aliases[0]} ${query}` : query;
}

// ---------------------------------------------------------------------------------------------
// Query history
// ---------------------------------------------------------------------------------------------

const HISTORY_KEY = 'nstart77.searchHistory';
export const HISTORY_MAX = 50;

export function loadSearchHistory(): string[] {
  try {
    const raw = window.localStorage.getItem(HISTORY_KEY);
    if (!raw) return [];
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    // Before 1.32, "cmd" was a search filter. Recalling an old search must never turn it into a shell command.
    return parsed.filter((x): x is string => typeof x === 'string' && x.trim().length > 0)
      .slice(0, HISTORY_MAX).map(x => x.replace(/^\s*cmd(?=\s)/i, 'command'));
  } catch {
    return [];
  }
}

export function pushSearchHistory(text: string): void {
  const t = (text ?? '').trim();
  if (t.length < 2) return;
  try {
    const next = [t, ...loadSearchHistory().filter((x) => x !== t)].slice(0, HISTORY_MAX);
    window.localStorage.setItem(HISTORY_KEY, JSON.stringify(next));
  } catch {
    /* storage full / disabled: history is best-effort */
  }
}

export function clearSearchHistory(): void {
  try {
    window.localStorage.removeItem(HISTORY_KEY);
  } catch {
    /* ignore */
  }
}

// ---------------------------------------------------------------------------------------------
// Bangs & web engines
// ---------------------------------------------------------------------------------------------

export interface Bang {
  key: string;
  name: string;
  /** URL template; `{q}` (or `%s`) is replaced with the encoded search term. */
  url: string;
  /** Opened when the bang is used without a term. */
  home?: string;
  custom?: boolean;
}

export const BUILTIN_BANGS: Bang[] = [
  { key: 'g', name: 'Google', url: 'https://www.google.com/search?q={q}', home: 'https://www.google.com/' },
  { key: 'yt', name: 'YouTube', url: 'https://www.youtube.com/results?search_query={q}', home: 'https://www.youtube.com/' },
  { key: 'gh', name: 'GitHub', url: 'https://github.com/search?q={q}&type=repositories', home: 'https://github.com/' },
  { key: 'w', name: 'Wikipedia', url: 'https://en.wikipedia.org/w/index.php?search={q}', home: 'https://en.wikipedia.org/' },
  { key: 'wh', name: 'Wikipedia (עברית)', url: 'https://he.wikipedia.org/w/index.php?search={q}', home: 'https://he.wikipedia.org/' },
  { key: 'ddg', name: 'DuckDuckGo', url: 'https://duckduckgo.com/?q={q}', home: 'https://duckduckgo.com/' },
  { key: 'b', name: 'Bing', url: 'https://www.bing.com/search?q={q}', home: 'https://www.bing.com/' },
  { key: 'maps', name: 'Google Maps', url: 'https://www.google.com/maps/search/{q}', home: 'https://www.google.com/maps' },
  { key: 'tr', name: 'Google Translate', url: 'https://translate.google.com/?sl=auto&tl=en&text={q}', home: 'https://translate.google.com/' },
  { key: 'so', name: 'Stack Overflow', url: 'https://stackoverflow.com/search?q={q}', home: 'https://stackoverflow.com/' },
  { key: 'npm', name: 'npm', url: 'https://www.npmjs.com/search?q={q}', home: 'https://www.npmjs.com/' },
  { key: 'r', name: 'Reddit', url: 'https://www.reddit.com/search/?q={q}', home: 'https://www.reddit.com/' },
  { key: 'a', name: 'Amazon', url: 'https://www.amazon.com/s?k={q}', home: 'https://www.amazon.com/' },
  { key: 'imdb', name: 'IMDb', url: 'https://www.imdb.com/find/?q={q}', home: 'https://www.imdb.com/' },
];

const BANG_KEY_RE = /^[a-z0-9][a-z0-9_-]{0,15}$/i;

function hostName(url: string): string {
  try {
    return new URL(url.replace(/\{q\}|%s/g, 'x')).hostname.replace(/^www\./, '');
  } catch {
    return url;
  }
}

/**
 * Parses the `searchBangs` setting. Accepts one bang per line in any of these forms:
 *   yt2 = https://example.com/?q={q}
 *   yt2 | My Site | https://example.com/?q=%s
 *   yt2 https://example.com/?q={q}
 * or a JSON array of objects with key/name/url (any key casing). Bad lines are skipped.
 */
export function parseCustomBangs(raw: unknown): Bang[] {
  if (typeof raw !== 'string' || !raw.trim()) return [];
  const out: Bang[] = [];
  const add = (key: unknown, name: unknown, url: unknown) => {
    if (typeof key !== 'string' || typeof url !== 'string') return;
    const k = key.trim().replace(/^!/, '').toLowerCase();
    const u = url.trim();
    if (!BANG_KEY_RE.test(k) || !/^https?:\/\//i.test(u)) return;
    const n = typeof name === 'string' && name.trim() ? name.trim().slice(0, 40) : hostName(u);
    out.push({ key: k, name: n, url: u, custom: true });
  };
  const trimmed = raw.trim();
  if (trimmed.startsWith('[')) {
    try {
      const parsed: unknown = JSON.parse(trimmed);
      if (Array.isArray(parsed)) {
        for (const item of parsed) {
          if (!item || typeof item !== 'object') continue;
          const o = item as Record<string, unknown>;
          const pick = (k: string) => o[k] ?? o[k.charAt(0).toUpperCase() + k.slice(1)];
          add(pick('key'), pick('name'), pick('url'));
        }
      }
    } catch {
      /* fall through: nothing parsed */
    }
    return out;
  }
  for (const line of trimmed.split(/\r?\n/)) {
    const l = line.trim();
    if (!l || l.startsWith('#') || l.startsWith('//')) continue;
    if (l.includes('|')) {
      const parts = l.split('|').map((p) => p.trim());
      if (parts.length >= 3) add(parts[0], parts[1], parts.slice(2).join('|'));
      else if (parts.length === 2) add(parts[0], '', parts[1]);
      continue;
    }
    const m = /^!?(\S+?)\s*(?:=|\s)\s*(https?:\/\/\S+)\s*$/i.exec(l);
    if (m) add(m[1], '', m[2]);
  }
  return out;
}

/** Built-in bangs merged with user bangs (user definitions override built-ins with the same key). */
export function resolveBangs(settings: Settings): Bang[] {
  const custom = parseCustomBangs(settings?.searchBangs);
  const keys = new Set(custom.map((b) => b.key));
  return [...custom, ...BUILTIN_BANGS.filter((b) => !keys.has(b.key))];
}

/** "!yt lofi beats" -> { key: 'yt', term: 'lofi beats' }; "!" -> { key: '', term: '' }. */
export function parseBangQuery(q: string): { key: string; term: string; hasSpace: boolean } | null {
  const m = /^!([a-z0-9_-]*)(\s+([\s\S]*))?$/i.exec(q.trim() === '!' ? '!' : q.replace(/^\s+/, ''));
  if (!m) return null;
  return { key: m[1].toLowerCase(), term: (m[3] ?? '').trim(), hasSpace: m[2] !== undefined };
}

export function buildBangUrl(bang: Bang, term: string): string {
  if (!term) return bang.home ?? bang.url.replace(/\{q\}|%s/g, '');
  const enc = encodeURIComponent(term);
  return bang.url.includes('{q}') || bang.url.includes('%s') ? bang.url.replace(/\{q\}|%s/g, enc) : bang.url + enc;
}

export interface WebEngine {
  id: string;
  name: string;
  url: string;
}

export const WEB_ENGINES: WebEngine[] = [
  { id: 'google', name: 'Google', url: 'https://www.google.com/search?q={q}' },
  { id: 'ddg', name: 'DuckDuckGo', url: 'https://duckduckgo.com/?q={q}' },
  { id: 'bing', name: 'Bing', url: 'https://www.bing.com/search?q={q}' },
  { id: 'brave', name: 'Brave Search', url: 'https://search.brave.com/search?q={q}' },
  { id: 'kagi', name: 'Kagi', url: 'https://kagi.com/search?q={q}' },
  { id: 'perplexity', name: 'Perplexity', url: 'https://www.perplexity.ai/search?q={q}' },
];

export function resolveWebEngine(settings: Settings): WebEngine {
  const id = typeof settings?.webSearchEngine === 'string' ? settings.webSearchEngine.trim().toLowerCase() : '';
  return WEB_ENGINES.find((e) => e.id === id) ?? WEB_ENGINES[0];
}

// ---------------------------------------------------------------------------------------------
// Colour detection
// ---------------------------------------------------------------------------------------------

export interface ParsedColor {
  hex: string;
  r: number;
  g: number;
  b: number;
  a: number;
  rgb: string;
  hsl: string;
  /** Best text colour on top of the swatch. */
  contrast: '#000000' | '#ffffff';
}

const clamp = (n: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, n));
const hex2 = (n: number) => Math.round(clamp(n, 0, 255)).toString(16).padStart(2, '0');

function rgbToHsl(r: number, g: number, b: number): [number, number, number] {
  const rn = r / 255;
  const gn = g / 255;
  const bn = b / 255;
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  if (max === min) return [0, 0, Math.round(l * 100)];
  const d = max - min;
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
  let h = 0;
  if (max === rn) h = (gn - bn) / d + (gn < bn ? 6 : 0);
  else if (max === gn) h = (bn - rn) / d + 2;
  else h = (rn - gn) / d + 4;
  return [Math.round(h * 60), Math.round(s * 100), Math.round(l * 100)];
}

function hslToRgb(h: number, s: number, l: number): [number, number, number] {
  const sn = clamp(s, 0, 100) / 100;
  const ln = clamp(l, 0, 100) / 100;
  const k = (n: number) => (n + ((((h % 360) + 360) % 360) / 30)) % 12;
  const a = sn * Math.min(ln, 1 - ln);
  const f = (n: number) => ln - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)));
  return [Math.round(f(0) * 255), Math.round(f(8) * 255), Math.round(f(4) * 255)];
}

function finish(r: number, g: number, b: number, a: number): ParsedColor {
  const [h, s, l] = rgbToHsl(r, g, b);
  const alpha = clamp(a, 0, 1);
  const hasAlpha = alpha < 1;
  const lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
  return {
    hex: `#${hex2(r)}${hex2(g)}${hex2(b)}${hasAlpha ? hex2(alpha * 255) : ''}`.toUpperCase(),
    r,
    g,
    b,
    a: alpha,
    rgb: hasAlpha ? `rgba(${r}, ${g}, ${b}, ${+alpha.toFixed(2)})` : `rgb(${r}, ${g}, ${b})`,
    hsl: hasAlpha ? `hsla(${h}, ${s}%, ${l}%, ${+alpha.toFixed(2)})` : `hsl(${h}, ${s}%, ${l}%)`,
    contrast: lum > 0.6 ? '#000000' : '#ffffff',
  };
}

/** Parses "#f63", "#ff6363", "#ff636380", "rgb(255 99 99)", "rgba(…)", "hsl(0, 100%, 69%)". */
export function parseColor(input: string): ParsedColor | null {
  const q = (input ?? '').trim().toLowerCase();
  if (!q) return null;
  let m = /^#([0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/.exec(q);
  if (m) {
    let h = m[1];
    if (h.length <= 4) h = h.split('').map((c) => c + c).join('');
    const n = (i: number) => parseInt(h.slice(i, i + 2), 16);
    return finish(n(0), n(2), n(4), h.length === 8 ? n(6) / 255 : 1);
  }
  m = /^rgba?\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*(?:[,/]\s*([\d.]+%?))?\s*\)$/.exec(q);
  if (m) {
    const [r, g, b] = [m[1], m[2], m[3]].map((x) => Number(x));
    if ([r, g, b].some((x) => x > 255)) return null;
    const a = m[4] ? (m[4].endsWith('%') ? parseFloat(m[4]) / 100 : parseFloat(m[4])) : 1;
    return finish(r, g, b, Number.isFinite(a) ? a : 1);
  }
  m = /^hsla?\(\s*(-?[\d.]+)(?:deg)?\s*[, ]\s*([\d.]+)%\s*[, ]\s*([\d.]+)%\s*(?:[,/]\s*([\d.]+%?))?\s*\)$/.exec(q);
  if (m) {
    const [r, g, b] = hslToRgb(parseFloat(m[1]), parseFloat(m[2]), parseFloat(m[3]));
    const a = m[4] ? (m[4].endsWith('%') ? parseFloat(m[4]) / 100 : parseFloat(m[4])) : 1;
    return finish(r, g, b, Number.isFinite(a) ? a : 1);
  }
  return null;
}

// ---------------------------------------------------------------------------------------------
// Path detection
// ---------------------------------------------------------------------------------------------

/** Returns the path if the query looks like a filesystem path (C:\…, \\server\share, ~\…, %VAR%\…). */
export function detectPath(input: string): string | null {
  let q = (input ?? '').trim();
  if (q.length >= 2 && q.startsWith('"') && q.endsWith('"')) q = q.slice(1, -1).trim();
  if (q.length < 2 || q.length > 400) return null;
  if (/^[a-z]:([\\/].*)?$/i.test(q)) return q.length === 2 ? `${q}\\` : q;
  if (/^\\\\[^\\/\s]+[\\/][^\\/]+/.test(q)) return q;
  if (/^~([\\/].*)?$/.test(q)) return q;
  if (/^%[a-z_][a-z0-9_()]*%([\\/].*)?$/i.test(q)) return q;
  return null;
}

// ---------------------------------------------------------------------------------------------
// Placeholder hints, ghost completion, RTL
// ---------------------------------------------------------------------------------------------

export interface HintFlags {
  simple: boolean;
  herdr: boolean;
  bangs: boolean;
  scopes: boolean;
  history: boolean;
  paths: boolean;
  colors: boolean;
}

export function rootPlaceholderHints(f: HintFlags): string[] {
  const hints = ['Search apps, files and folders…'];
  hints.push('Type “cmd dir” to run a command in a new window');
  if (f.herdr) hints.push('Start a Herdr task with “codex review my changes”', 'Try “agy explain this project”');
  hints.push('Find PDFs with “*.pdf” or “invoices .pdf”');
  if (!f.simple) hints.push(
    'Ask “weather in Tel Aviv”',
    'Convert “5 usd to ils”',
    'Try “מזג אוויר בתל אביב”',
    'Math: “15% of 240”',
  );
  if (!f.simple && f.bangs) hints.push('“!yt lofi” searches YouTube, “!gh react” GitHub');
  if (f.scopes) hints.push('Use “app ” or “files ” to narrow your search');
  if (f.history) hints.push('Press ↑ to bring back a previous search');
  if (f.paths) hints.push('Paste a path like C:\\Users to open it');
  if (!f.simple && f.colors) hints.push('Paste a colour like #FF6363 to preview it');
  if (!f.simple) hints.push('Type “> ipconfig” to run a PowerShell command');
  return hints;
}

const RTL_RE = /[\u0590-\u05FF\u0600-\u06FF\u0750-\u077F\uFB1D-\uFDFF\uFE70-\uFEFF]/;
const LTR_RE = /[A-Za-z\u00C0-\u024F]/;

/** True when the first strong-direction character is Hebrew/Arabic (mirrors dir="auto"). */
export function isRtlText(s: string): boolean {
  for (const ch of s ?? '') {
    if (RTL_RE.test(ch)) return true;
    if (LTR_RE.test(ch)) return false;
  }
  return false;
}

/** Remainder of `title` when `query` is a case-insensitive prefix of it ('' otherwise). */
export function ghostCompletion(query: string, title: string | undefined): string {
  if (!query || !title || query.length >= title.length || query.length > 60) return '';
  if (query !== query.trimStart() || isRtlText(query) || isRtlText(title)) return '';
  if (!title.toLowerCase().startsWith(query.toLowerCase())) return '';
  return title.slice(query.length);
}
