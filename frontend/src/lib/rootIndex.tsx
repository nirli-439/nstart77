import React, { useEffect, useState } from 'react';
import { Box, CheckCircle2, Copy, FolderGit2, FolderOpen, Play, Server, Square, Terminal } from 'lucide-react';
import { callBridge, DockerContainerInfo, onBridgeEvent, ProjectEntry, SshHostInfo } from './bridge';
import { fuzzyMatch } from './fuzzy';
import type { LocalTask } from './productivity';
import type { ActionItem } from '../components/ActionPanel';
import type { ExtraRootRow } from './rootExtras';

/**
 * "All in one search": SSH hosts, projects, open tasks and Docker containers are
 * indexed into root search so they can be opened straight from the search bar,
 * without opening their own views. Data refreshes in the background when the
 * launcher regains focus (at most once a minute per source).
 */

export interface RootIndexData {
  ssh: SshHostInfo[];
  projects: ProjectEntry[];
  tasks: LocalTask[];
  containers: DockerContainerInfo[];
}

let cache: RootIndexData = { ssh: [], projects: [], tasks: [], containers: [] };
const loadedAt: Record<keyof RootIndexData, number> = { ssh: 0, projects: 0, tasks: 0, containers: 0 };
const REFRESH_MS: Record<keyof RootIndexData, number> = { ssh: 60_000, projects: 120_000, tasks: 15_000, containers: 60_000 };

export interface RootIndexEnabled {
  ssh: boolean;
  projects: boolean;
  tasks: boolean;
  containers: boolean;
}

export function useRootIndex(enabled: RootIndexEnabled): RootIndexData {
  const [data, setData] = useState<RootIndexData>(cache);
  useEffect(() => {
    let alive = true;
    const set = (patch: Partial<RootIndexData>) => {
      cache = { ...cache, ...patch };
      if (alive) setData(cache);
    };
    const due = (k: keyof RootIndexData) => Date.now() - loadedAt[k] >= REFRESH_MS[k];
    const refresh = () => {
      if (enabled.ssh && due('ssh')) {
        loadedAt.ssh = Date.now();
        callBridge<SshHostInfo[]>('ssh.list').then((l) => set({ ssh: Array.isArray(l) ? l : [] })).catch(() => {});
      }
      if (enabled.projects && due('projects')) {
        loadedAt.projects = Date.now();
        callBridge<ProjectEntry[]>('projects.list').then((l) => set({ projects: Array.isArray(l) ? l : [] })).catch(() => {});
      }
      if (enabled.tasks && due('tasks')) {
        loadedAt.tasks = Date.now();
        callBridge<LocalTask[]>('tasks.list').then((l) => set({ tasks: Array.isArray(l) ? l.filter((t) => !t.completed) : [] })).catch(() => {});
      }
      if (enabled.containers && due('containers')) {
        loadedAt.containers = Date.now();
        callBridge<{ containers: DockerContainerInfo[]; error?: string | null }>('docker.list')
          .then((r) => set({ containers: Array.isArray(r?.containers) ? r.containers : [] }))
          .catch(() => {});
      }
    };
    // Defer the first load so it doesn't compete with launcher boot.
    const t = setTimeout(refresh, 2500);
    window.addEventListener('focus', refresh);
    // Keep open tasks live (e.g. a task marked done from root search disappears right away).
    const offTasks = enabled.tasks
      ? onBridgeEvent<LocalTask[]>('tasks:changed', (l) => {
          loadedAt.tasks = Date.now();
          set({ tasks: Array.isArray(l) ? l.filter((x) => !x.completed) : [] });
        })
      : () => {};
    return () => {
      alive = false;
      clearTimeout(t);
      window.removeEventListener('focus', refresh);
      offTasks();
    };
  }, [enabled.ssh, enabled.projects, enabled.tasks, enabled.containers]);
  return data;
}

/** Forces the next focus to reload a source (e.g. after adding a task). */
export function invalidateRootIndex(k: keyof RootIndexData) {
  loadedAt[k] = 0;
}

const badge = (bg: string, icon: React.ReactNode) => <span className="ray-cmd-badge" style={{ background: bg }}>{icon}</span>;

/** `matchAll` builds every row (empty query) so usage-based suggestions can resolve their ids. */
export function buildIndexRootRows(q: string, data: RootIndexData, showToast: (msg: string) => void, matchAll = false): ExtraRootRow[] {
  const query = q.trim();
  if (query.length < 2 && !matchAll) return [];
  const rows: ExtraRootRow[] = [];
  const copy = async (text: string, label: string) => {
    await callBridge('clipboard.copyText', { text });
    showToast(`Copied ${label}`);
  };
  const openCli = async (cli: string, folder: string) => {
    const res = await callBridge<{ ok: boolean; message: string }>('ai.openCliInFolder', { cli, folder }).catch(() => null);
    if (!res?.ok) showToast(res?.message || 'Could not open the CLI');
  };
  const openProject = async (path: string, editor: string) => {
    const ok = await callBridge<boolean>('projects.open', { path, editor }).catch(() => false);
    if (!ok) showToast(`Could not open ${path}`);
  };

  for (const h of data.ssh) {
    const m = fuzzyMatch(query, h.alias, [h.hostName, h.user, 'ssh']);
    if (!m) continue;
    rows.push({
      id: `ssh:${h.alias}`,
      title: `SSH ${h.alias}`,
      subtitle: `${h.user ? `${h.user}@` : ''}${h.hostName || h.alias}${h.port && h.port !== '22' ? `:${h.port}` : ''}`,
      section: 'SSH Hosts',
      tag: 'SSH',
      score: m.score,
      icon: badge('linear-gradient(180deg,#10B981,#065F46)', <Server size={12} />),
      primaryLabel: 'Connect in Terminal',
      onExecute: async () => {
        const ok = await callBridge<boolean>('ssh.connect', { alias: h.alias }).catch(() => false);
        if (!ok) showToast(`Could not open ssh ${h.alias}`);
      },
      extraActions: [{ id: 'ssh-copy', title: `Copy "ssh ${h.alias}"`, shortcut: ['Ctrl', 'C'], icon: <Copy size={14} />, onSelect: () => copy(`ssh ${h.alias}`, `ssh ${h.alias}`) }],
    });
  }

  for (const p of data.projects) {
    const m = fuzzyMatch(query, p.name, [p.branch ?? '', 'project', 'repo']);
    if (!m) continue;
    const actions: ActionItem[] = [
      { id: 'proj-term', title: 'Open in Windows Terminal', shortcut: ['Ctrl', 'T'], icon: <Terminal size={14} />, onSelect: () => openProject(p.path, 'terminal') },
      { id: 'proj-explorer', title: 'Reveal in File Explorer', shortcut: ['Ctrl', 'E'], icon: <FolderOpen size={14} />, onSelect: () => openProject(p.path, 'explorer') },
      { id: 'proj-claude', title: 'Open in Claude Code', shortcut: ['Alt', 'C'], onSelect: () => openCli('claude', p.path) },
      { id: 'proj-codex', title: 'Open in Codex', shortcut: ['Alt', 'X'], onSelect: () => openCli('codex', p.path) },
      { id: 'proj-gemini', title: 'Open in Gemini CLI', shortcut: ['Alt', 'G'], onSelect: () => openCli('gemini', p.path) },
      { id: 'proj-copy', title: 'Copy Path', shortcut: ['Ctrl', 'C'], icon: <Copy size={14} />, onSelect: () => copy(p.path, 'path') },
    ];
    rows.push({
      id: `project:${p.path}`,
      title: p.name,
      subtitle: `${p.branch ? `⎇ ${p.branch} · ` : ''}${p.path}`,
      section: 'Projects',
      tag: 'Project',
      score: m.score,
      icon: badge('linear-gradient(180deg,#3B82F6,#1D4ED8)', <FolderGit2 size={12} />),
      primaryLabel: 'Open in VS Code',
      onExecute: () => { openProject(p.path, 'code'); },
      extraActions: actions,
    });
  }

  // Tasks' primary action is "Mark as Done": never surface them as usage suggestions.
  for (const t of matchAll ? [] : data.tasks) {
    const m = fuzzyMatch(query, t.title, ['task', 'todo']);
    if (!m) continue;
    const due = t.dueAt ? new Date(t.dueAt) : null;
    const overdue = !!due && due.getTime() < Date.now();
    rows.push({
      id: `task:${t.id}`,
      title: t.title,
      subtitle: due ? `${overdue ? 'Overdue · ' : 'Due '}${due.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })}${t.hasTime ? ` ${due.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}` : ''}` : 'nstart77 Tasks',
      section: 'Tasks',
      tag: 'Task',
      score: m.score,
      icon: badge('linear-gradient(180deg,#F97316,#C2410C)', <CheckCircle2 size={12} />),
      primaryLabel: 'Mark as Done',
      onExecute: async () => {
        await callBridge('tasks.update', { id: t.id, completed: true });
        invalidateRootIndex('tasks');
        cache = { ...cache, tasks: cache.tasks.filter((x) => x.id !== t.id) };
        showToast(`Done: ${t.title}`);
      },
      extraActions: [{ id: 'task-copy', title: 'Copy Task Title', shortcut: ['Ctrl', 'C'], icon: <Copy size={14} />, onSelect: () => copy(t.title, 'task') }],
    });
  }

  for (const c of data.containers) {
    const m = fuzzyMatch(query, c.name, [c.image, 'docker', 'container']);
    if (!m) continue;
    const running = /running|up/i.test(c.state || c.status);
    const control = async (action: string) => {
      const res = await callBridge<{ ok: boolean; message: string }>('docker.control', { id: c.id, action });
      if (res?.message) showToast(res.message);
      invalidateRootIndex('containers');
    };
    rows.push({
      id: `docker:${c.id}`,
      title: c.name,
      subtitle: `${c.image} · ${c.status}${c.ports ? ` · ${c.ports}` : ''}`,
      section: 'Docker',
      tag: running ? 'Running' : 'Stopped',
      score: m.score,
      icon: badge('linear-gradient(180deg,#0284C7,#1E3A8A)', <Box size={12} />),
      primaryLabel: running ? 'Open Shell' : 'Start Container',
      onExecute: () => { control(running ? 'shell' : 'start'); },
      extraActions: [
        running
          ? { id: 'dk-stop', title: 'Stop Container', shortcut: ['Ctrl', 'X'], icon: <Square size={14} />, onSelect: () => control('stop') }
          : { id: 'dk-start', title: 'Start Container', shortcut: ['Ctrl', 'S'], icon: <Play size={14} />, onSelect: () => control('start') },
        { id: 'dk-restart', title: 'Restart Container', shortcut: ['Ctrl', 'R'], onSelect: () => control('restart') },
      ],
    });
  }

  return rows;
}
