import React, { useEffect, useMemo, useState } from 'react';
import { Bot, Code2, Copy, Download, FolderOpen, Gem, Sparkles, Terminal } from 'lucide-react';
import { callBridge } from './bridge';
import { installTool, onToolInstalled, type ToolId } from './requiredTools';
import { fuzzyMatch } from './fuzzy';
import type { ActionItem } from '../components/ActionPanel';

// ---------- Types ----------

export interface WslDistroDetail {
  name: string;
  state: string;
  version: number;
  isDefault: boolean;
  osRelease: string;
  basePath: string;
}

export interface WslOverview {
  available: boolean;
  wslVersion: string;
  versionInfo: { label: string; value: string }[];
  distros: WslDistroDetail[];
  error?: string | null;
}

export interface AiCliInfo {
  id: 'claude' | 'codex' | 'gemini' | string;
  name: string;
  command: string;
  installed: boolean;
  path: string;
}

// ---------- AI coding CLIs ("Open in Claude Code / Codex / Gemini CLI") ----------

let cliCache: AiCliInfo[] | null = null;
let cliPromise: Promise<AiCliInfo[]> | null = null;

function loadClis(refresh = false): Promise<AiCliInfo[]> {
  if (cliCache && !refresh) return Promise.resolve(cliCache);
  if (!cliPromise) {
    cliPromise = callBridge<AiCliInfo[]>('ai.cliStatus', { refresh })
      .then((list) => {
        cliCache = Array.isArray(list) ? list : [];
        return cliCache;
      })
      .catch(() => [])
      .finally(() => {
        cliPromise = null;
      });
  }
  return cliPromise;
}

/** Installed AI coding CLIs (detected once per session by the host). */
export function useInstalledAiClis(): AiCliInfo[] {
  const [clis, setClis] = useState<AiCliInfo[]>(cliCache ?? []);
  useEffect(() => {
    let alive = true;
    loadClis().then((list) => {
      if (alive) setClis(list);
    });
    // Re-detect right after a CLI is installed from inside nstart77.
    const off = onToolInstalled((id) => {
      if (id === 'claude-code' || id === 'codex' || id === 'gemini-cli') {
        loadClis(true).then((list) => {
          if (alive) setClis(list);
        });
      }
    });
    return () => {
      alive = false;
      off();
    };
  }, []);
  // Missing CLIs are kept so they can be offered as "Install ..." actions.
  return clis;
}

const CLI_TOOL_IDS: Record<string, ToolId> = { claude: 'claude-code', codex: 'codex', gemini: 'gemini-cli' };

const CLI_META: Record<string, { title: string; shortcut: string[]; icon: React.ReactNode }> = {
  claude: { title: 'Open in Claude Code', shortcut: ['Alt', 'C'], icon: <Sparkles size={14} style={{ color: '#D97757' }} /> },
  codex: { title: 'Open in Codex', shortcut: ['Alt', 'X'], icon: <Bot size={14} style={{ color: '#10A37F' }} /> },
  gemini: { title: 'Open in Gemini CLI', shortcut: ['Alt', 'G'], icon: <Gem size={14} style={{ color: '#4285F4' }} /> },
  agy: { title: 'Open in Antigravity', shortcut: ['Alt', 'A'], icon: <Sparkles size={14} /> },
};

/** Parent folder of a Windows path ("C:\a\b.txt" -> "C:\a"). */
export function parentFolder(path: string): string {
  const trimmed = path.replace(/[\\/]+$/, '');
  const idx = Math.max(trimmed.lastIndexOf('\\'), trimmed.lastIndexOf('/'));
  if (idx <= 0) return trimmed;
  const parent = trimmed.slice(0, idx);
  return /^[A-Za-z]:$/.test(parent) ? `${parent}\\` : parent;
}

/**
 * Action items that launch each installed AI CLI in a new Windows Terminal tab,
 * with `folder` as working directory. `isFile` makes the titles mention the parent folder.
 */
export function buildAiCliActions(
  folder: string,
  clis: AiCliInfo[],
  showToast: (msg: string) => void,
  isFile = false,
): ActionItem[] {
  if (!folder) return [];
  return clis
    .filter((c) => CLI_META[c.id] && (c.installed || CLI_TOOL_IDS[c.id]))
    .map((c) => {
      const meta = CLI_META[c.id];
      if (!c.installed) {
        const toolId = CLI_TOOL_IDS[c.id];
        return {
          id: `ai-cli-install-${c.id}`,
          title: `Install ${c.name} (to ${meta.title.charAt(0).toLowerCase()}${meta.title.slice(1)})`,
          shortcut: meta.shortcut,
          icon: <Download size={14} style={{ opacity: 0.8 }} />,
          onSelect: () => { if (toolId) installTool(toolId, showToast); },
        };
      }
      return {
        id: `ai-cli-${c.id}`,
        title: isFile ? `${meta.title} (Parent Folder)` : meta.title,
        shortcut: meta.shortcut,
        icon: meta.icon,
        onSelect: async () => {
          try {
            const res = await callBridge<{ ok: boolean; message: string }>('ai.openCliInFolder', { cli: c.id, folder });
            if (res && !res.ok) showToast(res.message || `Could not open ${c.name}`);
          } catch (err) {
            showToast(err instanceof Error ? err.message : `Could not open ${c.name}`);
          }
        },
      };
    });
}

// ---------- WSL ----------

export function wslAction(name: string, action: 'open' | 'explorer' | 'vscode' | 'setDefault' | 'terminate' | 'shutdown') {
  return callBridge<{ ok: boolean; message: string }>('wsl.action', { name, action });
}

export function wslDistroLabel(d: Pick<WslDistroDetail, 'name' | 'osRelease'>): string {
  return d.osRelease && !d.osRelease.toLowerCase().startsWith(d.name.toLowerCase()) ? `${d.name} · ${d.osRelease}` : d.name;
}

let wslRootCache: WslDistroDetail[] = [];
let wslRootLoadedAt = 0;

/** Lightweight distro list for root search; refreshed at most every 60 s when the window regains focus. */
export function useWslRootDistros(enabled: boolean): WslDistroDetail[] {
  const [distros, setDistros] = useState<WslDistroDetail[]>(wslRootCache);
  useEffect(() => {
    if (!enabled) return;
    let alive = true;
    const refresh = () => {
      if (Date.now() - wslRootLoadedAt < 60_000 && wslRootLoadedAt > 0) return;
      wslRootLoadedAt = Date.now();
      callBridge<WslDistroDetail[]>('wsl.list')
        .then((list) => {
          wslRootCache = Array.isArray(list) ? list : [];
          if (alive) setDistros(wslRootCache);
        })
        .catch(() => {});
    };
    // Defer so the launcher's boot isn't competing with wsl.exe
    const t = setTimeout(refresh, 1500);
    window.addEventListener('focus', refresh);
    return () => {
      alive = false;
      clearTimeout(t);
      window.removeEventListener('focus', refresh);
    };
  }, [enabled]);
  return enabled ? distros : [];
}

/** Root-search row shape (structurally compatible with LauncherApp's RootRow). */
export interface WslRootRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  indices?: number[];
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: () => void;
  extraActions?: ActionItem[];
}

/** "Open Ubuntu (WSL)" rows for root search when the query matches a distro name (or "wsl"/"linux"). */
export function buildWslRootRows(q: string, distros: WslDistroDetail[], showToast: (msg: string) => void): WslRootRow[] {
  const query = q.trim();
  if (query.length < 2) return [];
  const ql = query.toLowerCase();
  // "wsl" / "wsl ubu" lists distros; otherwise the name (or OS release) must contain the query
  const wslPrefix = /^wsl\b\s*/.exec(ql);
  const rest = wslPrefix ? ql.slice(wslPrefix[0].length) : ql;
  const rows: WslRootRow[] = [];
  for (const d of distros) {
    // Docker/Podman backing distros only show when their name is typed
    const internal = /^(docker-desktop|podman-machine)/i.test(d.name);
    const nameHit = rest ? d.name.toLowerCase().includes(rest) : false;
    const osHit = rest.length >= 3 && d.osRelease.toLowerCase().includes(rest);
    if (!nameHit && !osHit && !(wslPrefix && !rest)) continue;
    if (internal && !nameHit) continue;
    const m = nameHit ? fuzzyMatch(rest, d.name) : null;
    const title = `Open ${d.name} (WSL)`;
    const running = d.state.toLowerCase() === 'running';
    // Shift highlight indices past the "Open " prefix
    const indices = (m?.indices ?? []).map((i) => i + 5);
    const baseScore = m?.score ?? (wslPrefix ? 600 : 350);
    rows.push({
      id: `wsl:${d.name}`,
      title,
      subtitle: [d.osRelease, `WSL ${d.version}`, d.state, d.isDefault ? 'Default' : ''].filter(Boolean).join(' · '),
      section: 'WSL Distros',
      tag: 'WSL',
      indices,
      score: baseScore + (internal ? 0 : 40) + (d.isDefault ? 10 : 0),
      icon: <Terminal size={15} style={{ color: running ? 'var(--green)' : 'var(--orange)' }} />,
      primaryLabel: 'Open Shell',
      onExecute: async () => {
        const res = await wslAction(d.name, 'open');
        if (res && !res.ok) showToast(res.message);
      },
      extraActions: [
        {
          id: 'wsl-explorer',
          title: `Open ${d.name} Home Folder in Explorer`,
          shortcut: ['Ctrl', 'E'],
          icon: <FolderOpen size={14} />,
          onSelect: async () => {
            const res = await wslAction(d.name, 'explorer');
            if (res && !res.ok) showToast(res.message);
          },
        },
        {
          id: 'wsl-vscode',
          title: `Open ${d.name} in VS Code`,
          shortcut: ['Ctrl', 'O'],
          icon: <Code2 size={14} />,
          onSelect: async () => {
            const res = await wslAction(d.name, 'vscode');
            if (res && !res.ok) showToast(res.message);
          },
        },
        {
          id: 'wsl-copy',
          title: 'Copy Distro Name',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: d.name });
            showToast(`Copied ${d.name}`);
          },
        },
      ],
    });
  }
  return rows;
}
