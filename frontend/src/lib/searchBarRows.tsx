import React, { useEffect, useState } from 'react';
import { Copy, ExternalLink, Folder, FileText, FolderOpen, Globe, Terminal, Zap } from 'lucide-react';
import { callBridge, FilePreview } from './bridge';
import type { ActionItem } from '../components/ActionPanel';
import {
  Bang, buildBangUrl, detectPath, parseBangQuery, parseColor, resolveBangs, resolveWebEngine, settingOn,
} from './searchBar';

/** Root rows produced by the search-bar features (bangs, colour preview, path open, web fallbacks). */
export interface SearchBarRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: (arg?: string) => void;
  extraActions?: ActionItem[];
  hasInlineArg?: boolean;
}

export interface SearchBarRowCtx {
  settings: Record<string, string | undefined>;
  showToast: (msg: string) => void;
  /** Replace the whole search text (used by "!yt" pickers). */
  setQueryText: (text: string) => void;
  pathProbe: PathProbe | null;
  /** Title of the "Use <q> with..." fallback section. */
  useSection: string;
}

export interface PathProbe {
  path: string;
  kind: FilePreview['kind'];
}

const openUrl = (url: string) => callBridge('quicklinks.open', { url });

const copy = async (text: string, showToast: (m: string) => void) => {
  await callBridge('clipboard.copyText', { text });
  showToast(`Copied ${text.length > 48 ? `${text.slice(0, 48)}…` : text}`);
};

function badge(bg: string, child: React.ReactNode, color = '#fff') {
  return <span className="ray-cmd-badge" style={{ background: bg, color }}>{child}</span>;
}

const BANG_COLORS: Record<string, string> = {
  g: '#4285F4', yt: '#FF0000', gh: '#24292F', w: '#636466', wh: '#636466', ddg: '#DE5833', b: '#008373',
  maps: '#34A853', tr: '#4285F4', so: '#F48024', npm: '#CB3837', r: '#FF4500', a: '#FF9900', imdb: '#C99A06',
};

function bangIcon(b: Bang) {
  const bg = BANG_COLORS[b.key] ?? 'linear-gradient(180deg,#6366F1,#4338CA)';
  return badge(bg, <span style={{ fontSize: 8.5, fontWeight: 800, letterSpacing: '-0.02em' }}>!{b.key.slice(0, 3)}</span>, b.key === 'a' ? '#111' : '#fff');
}

function buildBangRows(q: string, ctx: SearchBarRowCtx): SearchBarRow[] {
  const parsed = parseBangQuery(q);
  if (!parsed) return [];
  const bangs = resolveBangs(ctx.settings);
  const exact = bangs.find((b) => b.key === parsed.key);
  if (exact && (parsed.hasSpace || parsed.term)) {
    const url = buildBangUrl(exact, parsed.term);
    return [{
      id: `bang:${exact.key}`,
      title: parsed.term ? `Search ${exact.name} for “${parsed.term}”` : `Open ${exact.name}`,
      subtitle: url,
      section: 'Suggestions',
      tag: `!${exact.key}`,
      score: 3200,
      icon: bangIcon(exact),
      primaryLabel: parsed.term ? `Search ${exact.name}` : `Open ${exact.name}`,
      onExecute: () => openUrl(url),
      extraActions: [
        { id: 'bang-copy-url', title: 'Copy Search URL', icon: <Copy size={14} />, onSelect: () => copy(url, ctx.showToast) },
        { id: 'bang-edit', title: 'Edit Bangs in Settings…', onSelect: () => { callBridge('window.hide'); callBridge('window.openSettings', { tab: 'general' }); } },
      ],
    }];
  }
  if (parsed.hasSpace) return [];
  // "!" or a partial key: list matching bangs; Enter/Tab fills "!key " into the bar.
  const matches = bangs.filter((b) => b.key.startsWith(parsed.key)).slice(0, 10);
  return matches.map((b, i) => ({
    id: `bang-pick:${b.key}`,
    title: `!${b.key}`,
    subtitle: `${b.name}${b.custom ? ' · custom' : ''}`,
    section: 'Quick Web Search (!bangs)',
    tag: 'Bang',
    score: 3100 - i,
    icon: bangIcon(b),
    primaryLabel: 'Use Bang',
    hasInlineArg: true,
    onExecute: () => ctx.setQueryText(`!${b.key} `),
    extraActions: [
      { id: 'bang-open-home', title: `Open ${b.name}`, shortcut: ['Ctrl', 'O'], icon: <ExternalLink size={14} />, onSelect: () => openUrl(buildBangUrl(b, '')) },
    ],
  }));
}

function buildColorRow(q: string, ctx: SearchBarRowCtx): SearchBarRow | null {
  const c = parseColor(q);
  if (!c) return null;
  const swatch = (
    <span
      className="ray-cmd-badge ray-color-swatch"
      style={{ background: `${c.rgb}`, boxShadow: 'inset 0 0 0 1px rgba(127,127,127,0.45)' }}
    />
  );
  return {
    id: 'color:preview',
    title: c.hex,
    subtitle: `${c.rgb} · ${c.hsl}`,
    section: 'Color',
    tag: 'Color',
    score: 3000,
    icon: swatch,
    primaryLabel: 'Copy HEX',
    onExecute: () => copy(c.hex, ctx.showToast),
    extraActions: [
      { id: 'color-rgb', title: `Copy ${c.rgb}`, shortcut: ['Ctrl', 'Shift', 'R'], icon: <Copy size={14} />, onSelect: () => copy(c.rgb, ctx.showToast) },
      { id: 'color-hsl', title: `Copy ${c.hsl}`, shortcut: ['Ctrl', 'Shift', 'H'], icon: <Copy size={14} />, onSelect: () => copy(c.hsl, ctx.showToast) },
      { id: 'color-paste', title: 'Paste HEX to Active App', shortcut: ['Ctrl', 'Shift', '↵'], onSelect: () => callBridge('clipboard.pasteText', { text: c.hex }) },
    ],
  };
}

function buildPathRow(q: string, ctx: SearchBarRowCtx): SearchBarRow | null {
  const path = detectPath(q);
  const probe = ctx.pathProbe;
  if (!path || !probe || probe.path !== path || probe.kind === 'none') return null;
  const isDir = probe.kind === 'directory';
  const fail = (ok: unknown) => { if (!ok) ctx.showToast(`Could not open ${path}`); };
  return {
    id: 'path:open',
    title: isDir ? `Open Folder ${path}` : `Open File ${path}`,
    subtitle: isDir ? 'Opens in File Explorer' : 'Opens with the default app',
    section: 'Suggestions',
    tag: isDir ? 'Folder' : 'File',
    score: 2900,
    icon: isDir
      ? badge('linear-gradient(180deg,#FBBF24,#D97706)', <Folder size={12} />)
      : badge('linear-gradient(180deg,#4FA3F8,#1B74E4)', <FileText size={12} />),
    primaryLabel: isDir ? 'Open Folder' : 'Open File',
    onExecute: async () => fail(await callBridge<boolean>('files.open', { path })),
    extraActions: [
      { id: 'path-reveal', title: 'Reveal in File Explorer', shortcut: ['Ctrl', 'E'], icon: <FolderOpen size={14} />, onSelect: async () => fail(await callBridge<boolean>('files.reveal', { path })) },
      { id: 'path-terminal', title: 'Open in Terminal', shortcut: ['Ctrl', 'T'], icon: <Terminal size={14} />, onSelect: async () => fail(await callBridge<boolean>('files.terminal', { path })) },
      { id: 'path-copy', title: 'Copy Path', shortcut: ['Alt', 'C'], icon: <Copy size={14} />, onSelect: () => copy(path, ctx.showToast) },
    ],
  };
}

/** Rows shown at the top of the results (instant answers). */
export function buildSearchBarTopRows(rawQuery: string, ctx: SearchBarRowCtx): SearchBarRow[] {
  const out: SearchBarRow[] = [];
  const q = (rawQuery ?? '').trim();
  if (!q) return out;
  // Bangs look at the untrimmed text so "!yt " (trailing space) means "open YouTube", not "pick a bang".
  if (settingOn(ctx.settings, 'searchBangsEnabled')) out.push(...buildBangRows(rawQuery.trimStart(), ctx));
  if (settingOn(ctx.settings, 'searchColorPreview')) {
    const c = buildColorRow(q, ctx);
    if (c) out.push(c);
  }
  if (settingOn(ctx.settings, 'searchPathDetect')) {
    const p = buildPathRow(q, ctx);
    if (p) out.push(p);
  }
  return out;
}

/** Extra "Use <q> with..." rows: the configured default engine (if not Google/DDG), YouTube and GitHub. */
export function buildSearchBarFallbackRows(q: string, ctx: SearchBarRowCtx): SearchBarRow[] {
  if (!q || q.startsWith('!')) return [];
  const out: SearchBarRow[] = [];
  const engine = resolveWebEngine(ctx.settings);
  const enc = encodeURIComponent(q);
  if (engine.id !== 'google' && engine.id !== 'ddg') {
    out.push({
      id: 'fallback:web-default',
      title: `Search ${engine.name}`,
      subtitle: 'Default Web Search',
      section: ctx.useSection,
      tag: 'Web',
      score: -12,
      icon: badge('linear-gradient(180deg,#6366F1,#4338CA)', <Globe size={12} />),
      primaryLabel: `Search ${engine.name}`,
      onExecute: () => openUrl(engine.url.replace('{q}', enc)),
    });
  }
  if (settingOn(ctx.settings, 'searchWebFallbacks')) {
    out.push(
      {
        id: 'fallback:youtube',
        title: 'Search YouTube',
        subtitle: 'Web Searches',
        section: ctx.useSection,
        tag: 'Web',
        score: -14,
        icon: badge('#FF0000', <Zap size={12} />),
        primaryLabel: 'Search YouTube',
        onExecute: () => openUrl(`https://www.youtube.com/results?search_query=${enc}`),
      },
      {
        id: 'fallback:github',
        title: 'Search GitHub',
        subtitle: 'Web Searches',
        section: ctx.useSection,
        tag: 'Web',
        score: -15,
        icon: badge('#24292F', <Globe size={12} />),
        primaryLabel: 'Search GitHub',
        onExecute: () => openUrl(`https://github.com/search?q=${enc}&type=repositories`),
      },
    );
  }
  return out;
}

/** Fallback ids that should lead the "Use <q> with..." section (the user's default engine). */
export function searchBarFallbackLead(settings: Record<string, string | undefined>): string[] {
  const engine = resolveWebEngine(settings);
  if (engine.id === 'google') return ['fallback:google'];
  if (engine.id === 'ddg') return ['fallback:ddg'];
  return ['fallback:web-default'];
}

/** Debounced existence check for path-like queries (uses the host's files.preview). */
export function usePathProbe(query: string, enabled: boolean): PathProbe | null {
  const [probe, setProbe] = useState<PathProbe | null>(null);
  const path = enabled ? detectPath(query) : null;
  useEffect(() => {
    if (!path) {
      setProbe(null);
      return;
    }
    let cancelled = false;
    const t = window.setTimeout(() => {
      callBridge<FilePreview>('files.preview', { path })
        .then((p) => {
          if (!cancelled) setProbe({ path, kind: p && typeof p.kind === 'string' ? p.kind : 'none' });
        })
        .catch(() => {
          if (!cancelled) setProbe({ path, kind: 'none' });
        });
    }, 140);
    return () => {
      cancelled = true;
      window.clearTimeout(t);
    };
  }, [path]);
  return probe;
}
