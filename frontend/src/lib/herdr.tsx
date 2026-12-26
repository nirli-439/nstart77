import React, { useEffect, useState } from 'react';
import { Bot, Copy, ExternalLink, FolderOpen, LayoutGrid, MessageSquareText, Plus, Rocket } from 'lucide-react';
import { callBridge } from './bridge';
import { fuzzyMatch } from './fuzzy';
import { AGENTS, type AgentPrompt } from './agentPrompt';
import type { ExtraRootRow } from './rootExtras';

/**
 * Herdr integration (https://herdr.dev): terminal workspaces for AI coding agents.
 * Root search lists every Herdr space (Enter = jump to it) and every agent terminal
 * (Enter = show it, Tab / Ctrl+Enter = type a prompt into it), plus "New agent space"
 * (`herdr <task>`) and "Open Herdr". The host side is HerdrService.cs (herdr.* bridge calls).
 */

export interface HerdrTerminal {
  terminal: string;
  pane?: string | null;
  status?: 'working' | 'idle' | 'done' | 'blocked' | string | null;
  app?: string | null;
  name?: string | null;
}
export interface HerdrTab {
  id: string;
  name: string;
  active: boolean;
  terminals: HerdrTerminal[];
}
export interface HerdrSpace {
  id: string;
  name: string;
  folder: string;
  machine?: string | null;
  active: boolean;
  tabs: HerdrTab[];
}
export interface HerdrList {
  ok: boolean;
  installed: boolean;
  running: boolean;
  spaces: HerdrSpace[];
  error?: string | null;
}
export interface HerdrStatus {
  installed: boolean;
  appPath: string;
  corePath: string;
  coreInstalled: boolean;
  running: boolean;
}

export type HerdrAgent = AgentPrompt['agent']['id'] | 'none';
export const HERDR_AGENTS: { id: HerdrAgent; label: string }[] = [
  ...AGENTS,
  { id: 'none', label: 'No agent (shell)' },
];

export const herdrSettings = (s: Record<string, string>) => ({
  enabled: s.herdrEnabled !== 'false',
  showAgents: s.herdrShowAgents !== 'false',
  defaultAgent: (HERDR_AGENTS.some((a) => a.id === s.herdrDefaultAgent) ? s.herdrDefaultAgent : 'claude') as HerdrAgent,
  defaultFolder: (s.herdrDefaultFolder ?? '').trim(),
});

// ---------- Data ----------

const EMPTY: HerdrList = { ok: false, installed: false, running: false, spaces: [] };
let cache: HerdrList = EMPTY;
let loadedAt = 0;
let inflight: Promise<void> | null = null;
const subs = new Set<(l: HerdrList) => void>();
/** Agent statuses change quickly; the host caches `herdr-app ls` for ~3s too. */
const REFRESH_MS = 4000;

export function refreshHerdr(force = false): Promise<void> {
  if (!force && Date.now() - loadedAt < REFRESH_MS) return Promise.resolve();
  if (inflight) return inflight;
  loadedAt = Date.now();
  inflight = callBridge<HerdrList>('herdr.list', { force })
    .then((l) => {
      cache = l && Array.isArray(l.spaces) ? l : EMPTY;
      for (const s of subs) s(cache);
    })
    .catch(() => {})
    .finally(() => {
      inflight = null;
    });
  return inflight;
}

/** Herdr spaces/agents for root search; refreshes when the launcher regains focus. */
export function useHerdr(enabled: boolean): HerdrList {
  const [data, setData] = useState<HerdrList>(cache);
  useEffect(() => {
    if (!enabled) return;
    subs.add(setData);
    setData(cache);
    const refresh = () => { refreshHerdr(); };
    const t = window.setTimeout(refresh, 2500);
    window.addEventListener('focus', refresh);
    return () => {
      subs.delete(setData);
      window.clearTimeout(t);
      window.removeEventListener('focus', refresh);
    };
  }, [enabled]);
  return enabled ? data : EMPTY;
}

// ---------- Actions ----------

type Res = { ok: boolean; message: string } | null;
const call = (method: string, args?: Record<string, unknown>) => callBridge<Res>(method, args).catch((e): Res => ({ ok: false, message: e instanceof Error ? e.message : 'Herdr call failed' }));

export const appLabel = (app?: string | null) => {
  const a = (app ?? '').toLowerCase();
  if (a === 'claude-code' || a === 'claude') return 'Claude Code';
  if (a === 'codex') return 'Codex';
  if (a === 'agy') return 'Antigravity';
  if (a === 'gemini' || a === 'gemini-cli') return 'Gemini CLI';
  if (!a) return 'Terminal';
  return a.replace(/[-_]+/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase());
};

const statusLabel = (st?: string | null) => (st ? st.charAt(0).toUpperCase() + st.slice(1) : 'Agent');

/** A short, explicit space name from the task (Herdr asks scripts to name new spaces). */
export function spaceNameFromTask(task: string): string {
  const words = task.replace(/\s+/g, ' ').trim().split(' ').slice(0, 5).join(' ');
  return words.length > 32 ? `${words.slice(0, 31)}…` : words;
}

export interface HerdrNewSpaceOpts {
  task?: string;
  agent?: HerdrAgent;
  folder?: string;
  name?: string;
}

export async function herdrNewSpace(opts: HerdrNewSpaceOpts, showToast: (m: string) => void) {
  const task = (opts.task ?? '').trim();
  const res = await call('herdr.newSpace', {
    agent: opts.agent ?? 'claude',
    task: opts.agent === 'none' ? undefined : task || undefined,
    folder: opts.folder || undefined,
    name: opts.name || (task ? spaceNameFromTask(task) : undefined),
  });
  if (res?.message) showToast(res.message);
  refreshHerdr(true);
  return !!res?.ok;
}

export async function herdrOpen(showToast: (m: string) => void) {
  const res = await call('herdr.open');
  if (res && !res.ok) showToast(res.message);
}

async function sendPrompt(t: HerdrTerminal, where: string, text: string, showToast: (m: string) => void) {
  const label = `${appLabel(t.app)} in ${where}`;
  const res = await call('herdr.prompt', { terminal: t.terminal, text });
  if (res?.ok) {
    showToast(`${res.message} → ${label}`);
    callBridge('tips.notify', { title: 'Herdr', body: `${res.message} to ${label}: "${text.length > 80 ? `${text.slice(0, 79)}…` : text}"` }).catch(() => {});
  } else {
    showToast(res?.message || `Could not send to ${label}`);
  }
  refreshHerdr(true);
}

// ---------- Root search ----------

export interface HerdrRootRow extends ExtraRootRow {
  /** Tab key action (LauncherApp runs this instead of onExecute when present). */
  onTab?: () => void;
  hasInlineArg?: boolean;
  inlinePlaceholder?: string;
}

export interface HerdrRootCtx {
  settings: Record<string, string>;
  showToast: (msg: string) => void;
  /** Turns the search bar into a text input; resolves with the typed text (null if empty). */
  askText: (title: string, placeholder: string) => Promise<string | null>;
}

const badge = (bg: string, icon: React.ReactNode) => <span className="ray-cmd-badge" style={{ background: bg }}>{icon}</span>;
const HERDR_BG = 'linear-gradient(180deg,#A16207,#713F12)';

/** A direct request works even in Simple mode and before the background Herdr list has loaded. */
export function agentPromptRow({ agent, task }: AgentPrompt, settings: Record<string, string>, showToast: (msg: string) => void): HerdrRootRow {
  const { defaultFolder } = herdrSettings(settings);
  const start = async (folder: string) => {
    await herdrNewSpace({ agent: agent.id, task, folder }, showToast);
  };
  return {
    id: `herdr:start:${agent.id}`,
    section: 'New Herdr space',
    title: `Start ${agent.label}`,
    subtitle: defaultFolder || 'Your home folder',
    tag: 'Ctrl+O · Choose folder',
    score: 3000,
    icon: badge(HERDR_BG, <Rocket size={14} />),
    primaryLabel: `Start ${agent.label}`,
    onExecute: () => start(defaultFolder),
    extraActions: [{
      id: 'herdr-choose-folder', title: 'Choose Folder and Start…', shortcut: ['Ctrl', 'O'],
      icon: <FolderOpen size={14} />,
      onSelect: async () => {
        const folder = await callBridge<string | null>('files.pickFolder', { title: `Start ${agent.label} in…` });
        if (folder) await start(folder);
      },
    }, {
      id: 'herdr-settings', title: 'Herdr Settings',
      onSelect: () => callBridge('window.openSettings', { tab: 'herdr' }),
    }],
  };
}
const STATUS_BG: Record<string, string> = {
  working: 'linear-gradient(180deg,#3B82F6,#1D4ED8)',
  idle: 'linear-gradient(180deg,#71717A,#3F3F46)',
  done: 'linear-gradient(180deg,#22C55E,#15803D)',
  blocked: 'linear-gradient(180deg,#F59E0B,#B45309)',
};

const PREFIX = /^(?:herdr|hd)\s+(.+)$/i;

export function buildHerdrRootRows(q: string, data: HerdrList, ctx: HerdrRootCtx): HerdrRootRow[] {
  const cfg = herdrSettings(ctx.settings);
  const raw = q.trim();
  if (!cfg.enabled || !data.installed || raw.length < 2) return [];
  const { showToast, askText } = ctx;
  const prefixed = raw.match(PREFIX);
  // "herdr foo": match "foo" against spaces/agents, and offer "New agent space: foo".
  const query = prefixed ? prefixed[1].trim() : raw;
  const rows: HerdrRootRow[] = [];
  const agentName = HERDR_AGENTS.find((a) => a.id === cfg.defaultAgent)?.label ?? 'Claude Code';
  const folderLabel = cfg.defaultFolder || 'your home folder';

  const newSpaceActions = (task: string) => [
    ...HERDR_AGENTS.filter((a) => a.id !== cfg.defaultAgent).map((a, i) => ({
      id: `herdr-new-${a.id}`,
      title: a.id === 'none' ? 'New Space Without an Agent' : `Start with ${a.label}`,
      shortcut: ['Alt', String(i + 1)],
      icon: <Bot size={14} />,
      onSelect: () => { herdrNewSpace({ task, agent: a.id, folder: cfg.defaultFolder }, showToast); },
    })),
    {
      id: 'herdr-new-folder',
      title: 'Choose Folder...',
      shortcut: ['Ctrl', 'O'],
      icon: <FolderOpen size={14} />,
      onSelect: async () => {
        const folder = await callBridge<string | null>('files.pickFolder', { title: 'Folder for the new Herdr space' }).catch(() => null);
        if (folder) herdrNewSpace({ task, agent: cfg.defaultAgent, folder }, showToast);
      },
    },
  ];

  const askAndCreate = async () => {
    const task = await askText(`New ${agentName} Space`, `Task for ${agentName} (empty = just open it), then Enter`);
    await herdrNewSpace({ task: task ?? '', agent: cfg.defaultAgent, folder: cfg.defaultFolder }, showToast);
  };

  // Commands
  const cmdMatch = (title: string, kw: string[]) => fuzzyMatch(raw, title, ['herdr', ...kw]);
  const mNew = cmdMatch('Herdr: New Agent Space', ['new agent', 'agent space', 'new space', 'claude', 'codex', 'start agent']);
  if (mNew && !prefixed) {
    rows.push({
      id: 'herdr:new-space',
      title: 'Herdr: New Agent Space',
      subtitle: `Start ${agentName} with a task in ${folderLabel} · or type "herdr <task>"`,
      section: 'Herdr',
      tag: 'Command',
      score: mNew.score,
      icon: badge(HERDR_BG, <Plus size={12} />),
      primaryLabel: 'Enter Task...',
      hasInlineArg: true,
      onExecute: () => { askAndCreate(); },
      extraActions: newSpaceActions(''),
    });
  }
  const mOpen = cmdMatch('Open Herdr', ['herdr app', 'workspaces', 'agents']);
  if (mOpen && !prefixed) {
    rows.push({
      id: 'herdr:open',
      title: 'Open Herdr',
      subtitle: data.running ? `${data.spaces.length} space${data.spaces.length === 1 ? '' : 's'}` : 'Not running · starts the app',
      section: 'Herdr',
      tag: 'App',
      score: mOpen.score,
      icon: badge(HERDR_BG, <Rocket size={12} />),
      primaryLabel: 'Open Herdr',
      onExecute: () => { herdrOpen(showToast); },
      extraActions: [{ id: 'herdr-site', title: 'Open herdr.dev', icon: <ExternalLink size={14} />, onSelect: () => callBridge('quicklinks.open', { url: 'https://herdr.dev/' }) }],
    });
  }

  let best = 0;
  for (const s of data.spaces) {
    const terms = s.tabs.flatMap((t) => t.terminals);
    const agents = terms.filter((t) => !!t.app);
    const where = s.machine ? `${s.name} (${s.machine})` : s.name;
    const mSpace = fuzzyMatch(query, s.name, [s.machine ?? '', 'herdr', 'space', s.folder]);
    if (mSpace) {
      best = Math.max(best, mSpace.score);
      const count = agents.length ? `${agents.length} agent${agents.length === 1 ? '' : 's'}` : `${terms.length} terminal${terms.length === 1 ? '' : 's'}`;
      rows.push({
        id: `herdr-space:${s.id}`,
        title: s.name,
        subtitle: `Herdr space · ${count} · ${s.machine || 'this PC'}${s.folder ? ` · ${s.folder}` : ''}`,
        section: 'Herdr',
        tag: s.active ? 'Shown' : 'Space',
        score: mSpace.score,
        icon: badge(HERDR_BG, <LayoutGrid size={12} />),
        primaryLabel: 'Jump to Space',
        onExecute: async () => {
          const res = await call('herdr.selectSpace', { id: s.id });
          if (res && !res.ok) showToast(res.message);
        },
        extraActions: [
          ...(s.folder ? [{ id: 'herdr-copy-folder', title: 'Copy Folder Path', shortcut: ['Ctrl', 'C'], icon: <Copy size={14} />, onSelect: () => { callBridge('clipboard.copyText', { text: s.folder }); showToast('Copied folder path'); } }] : []),
          { id: 'herdr-open', title: 'Open Herdr', shortcut: ['Ctrl', 'O'], icon: <Rocket size={14} />, onSelect: () => { herdrOpen(showToast); } },
        ],
      });
    }

    if (!cfg.showAgents) continue;
    for (const t of agents) {
      const title = `${appLabel(t.app)} in ${s.name}`;
      const m = fuzzyMatch(query, title, [t.name ?? '', t.app ?? '', t.status ?? '', s.machine ?? '', t.terminal, 'herdr', 'agent']);
      if (!m) continue;
      best = Math.max(best, m.score);
      const promptIt = async () => {
        const text = await askText(`Prompt ${appLabel(t.app)}`, `Message for ${title}, then Enter to send`);
        if (text && text.trim()) await sendPrompt(t, where, text, showToast);
      };
      rows.push({
        id: `herdr-agent:${t.terminal}`,
        title: t.name ? `${t.name} · ${title}` : title,
        subtitle: `Herdr agent · ${t.terminal}${s.machine ? ` on ${s.machine}` : ''} · Tab to send a prompt`,
        section: 'Herdr',
        tag: statusLabel(t.status),
        score: m.score,
        icon: badge(STATUS_BG[t.status ?? ''] ?? HERDR_BG, <Bot size={12} />),
        primaryLabel: 'Show Agent',
        onTab: () => { promptIt(); },
        onExecute: async () => {
          const res = await call('herdr.focusAgent', { terminal: t.terminal });
          if (res && !res.ok) showToast(res.message);
        },
        extraActions: [
          { id: 'herdr-prompt', title: 'Send Prompt...', shortcut: ['Ctrl', '↵'], icon: <MessageSquareText size={14} />, onSelect: () => { promptIt(); } },
          {
            id: 'herdr-jump-space',
            title: `Jump to Space "${s.name}"`,
            shortcut: ['Ctrl', 'J'],
            icon: <LayoutGrid size={14} />,
            onSelect: async () => {
              const res = await call('herdr.selectSpace', { id: s.id });
              if (res && !res.ok) showToast(res.message);
            },
          },
        ],
      });
    }
  }

  if (prefixed && query) {
    rows.push({
      id: 'herdr:new-task',
      title: `New ${agentName} Agent: "${query}"`,
      subtitle: `Herdr · new space in ${folderLabel} · Ctrl+O to pick a folder`,
      section: 'Herdr',
      tag: 'New Space',
      // First unless a space/agent matched the text strongly (substring or better), then below it.
      score: best >= 500 ? 1 : 2000,
      icon: badge(HERDR_BG, <Plus size={12} />),
      primaryLabel: `Start ${agentName}`,
      onExecute: () => { herdrNewSpace({ task: query, agent: cfg.defaultAgent, folder: cfg.defaultFolder }, showToast); },
      extraActions: newSpaceActions(query),
    });
  }

  return rows;
}
