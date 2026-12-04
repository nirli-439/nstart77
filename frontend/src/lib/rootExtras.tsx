import React, { useEffect, useState } from 'react';
import { Download, KeyRound } from 'lucide-react';
import { callBridge } from './bridge';
import { installTool, toolStatusText, type ToolId, type ToolInfo, type ToolInstallState } from './requiredTools';
import type { ActionItem } from '../components/ActionPanel';

/** Root-search additions: password vault matches and "install missing tool" suggestions. */

export interface ExtraRootRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: () => void;
  extraActions?: ActionItem[];
}

// ---------- Passwords ----------

export interface VaultMatch {
  id: string;
  source: 'bitwarden' | 'keepass';
  name: string;
  username: string;
  url: string;
  folder: string;
  hasTotp: boolean;
  /** From the encrypted search index while its vault is locked. */
  locked?: boolean;
}

export interface PasswordRootState {
  unlocked: boolean;
  items: VaultMatch[];
}

/** Searches already-unlocked vaults (in memory on the host, no CLI calls) as you type. */
export function usePasswordRootMatches(query: string, enabled: boolean): PasswordRootState {
  const [state, setState] = useState<PasswordRootState>({ unlocked: false, items: [] });
  // Re-query after a vault is unlocked/locked so rows drop their lock badge.
  const [rev, setRev] = useState(0);
  useEffect(() => {
    const bump = () => setRev((r) => r + 1);
    window.addEventListener(VAULT_CHANGED, bump);
    return () => window.removeEventListener(VAULT_CHANGED, bump);
  }, []);
  useEffect(() => {
    const q = query.trim();
    if (!enabled || q.length < 2) {
      setState((s) => (s.items.length ? { unlocked: s.unlocked, items: [] } : s));
      return;
    }
    let cancelled = false;
    const t = window.setTimeout(async () => {
      try {
        const res = await callBridge<PasswordRootState>('passwords.rootSearch', { query: q });
        if (!cancelled && res) setState({ unlocked: !!res.unlocked, items: Array.isArray(res.items) ? res.items : [] });
      } catch {
        /* vault unavailable */
      }
    }, 80);
    return () => {
      cancelled = true;
      window.clearTimeout(t);
    };
  }, [query, enabled, rev]);
  return state;
}

const VAULT_CHANGED = 'nstart77:vault-changed';
export const notifyVaultChanged = () => window.dispatchEvent(new Event(VAULT_CHANGED));

const vaultIcon = (source: string) => (
  <span className="ray-cmd-badge" style={{ background: source === 'keepass' ? 'linear-gradient(180deg,#6CAC4D,#3E7A2A)' : 'linear-gradient(180deg,#175DDC,#0E3F9E)' }}>
    <KeyRound size={12} />
  </span>
);

export function buildPasswordRootRows(
  matches: PasswordRootState,
  showToast: (msg: string) => void,
  openPasswords: (term: string) => void,
  term: string,
  askSecret: (title: string, placeholder: string) => Promise<string | null>,
): ExtraRootRow[] {
  /** Copies a field; for a locked entry, asks for the master password right in the search bar first. */
  const copy = async (it: VaultMatch, field: string) => {
    try {
      await copyInner(it, field);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Password manager error');
    }
  };
  const copyInner = async (it: VaultMatch, field: string) => {
    if (it.locked) {
      const vault = it.source === 'keepass' ? 'KeePass' : 'Bitwarden';
      const pw = await askSecret(`Unlock ${vault}`, `${vault} master password, then Enter to copy`);
      if (!pw) return;
      showToast(`Unlocking ${vault}...`);
      const res = await callBridge<{ ok: boolean; message: string }>('passwords.unlockAndCopy', { id: it.id, field, password: pw });
      if (res?.message) showToast(res.message);
      notifyVaultChanged();
      return;
    }
    const res = await callBridge<{ ok: boolean; message: string }>('passwords.copy', { id: it.id, field });
    if (res?.message) showToast(res.message);
  };
  return matches.items.map((it, i) => ({
    id: `vault:${it.id}`,
    title: it.name || '(untitled)',
    subtitle: [it.username, it.url.replace(/^https?:\/\//i, '').replace(/\/.*$/, '')].filter(Boolean).join(' · '),
    section: 'Passwords',
    tag: `${it.locked ? '🔒 ' : ''}${it.source === 'keepass' ? 'KeePass' : 'Bitwarden'}`,
    score: 220 - i,
    icon: vaultIcon(it.source),
    primaryLabel: it.locked ? 'Unlock & Copy Password' : 'Copy Password',
    onExecute: () => copy(it, 'password'),
    extraActions: [
      { id: 'vault-user', title: 'Copy Username', shortcut: ['Ctrl', 'U'], onSelect: () => copy(it, 'username') },
      ...(it.hasTotp ? [{ id: 'vault-totp', title: 'Copy One-Time Code', shortcut: ['Ctrl', 'T'], onSelect: () => copy(it, 'totp') }] : []),
      ...(it.url ? [{ id: 'vault-open', title: 'Open Website', shortcut: ['Ctrl', 'O'], onSelect: () => callBridge('quicklinks.open', { url: /^https?:/i.test(it.url) ? it.url : `https://${it.url}` }) }] : []),
      { id: 'vault-view', title: 'Open in Passwords', shortcut: ['Ctrl', 'Enter'], onSelect: () => openPasswords(term) },
    ],
  }));
}

/** "Search Passwords for ..." fallback row: also the entry point when vaults are locked or not set up. */
export function buildPasswordFallbackRow(q: string, section: string, unlocked: boolean, bwInstalled: boolean | undefined, openPasswords: (term: string) => void): ExtraRootRow {
  return {
    id: 'fallback:passwords',
    title: `Search Passwords for "${q}"`,
    subtitle: unlocked ? 'Bitwarden & KeePass' : bwInstalled === false ? 'Set up Bitwarden or KeePass first' : 'Unlock your vault to search',
    section,
    tag: 'Passwords',
    score: -7.5,
    icon: vaultIcon('bitwarden'),
    primaryLabel: 'Search Passwords',
    onExecute: () => openPasswords(q),
  };
}

// ---------- Missing tools ----------

const TOOL_KEYWORDS: Record<ToolId, string[]> = {
  'bitwarden-cli': ['bitwarden', 'bw', 'password', 'passwords', 'vault'],
  keepassxc: ['keepass', 'keepassxc', 'kdbx', 'password', 'passwords'],
  'claude-code': ['claude', 'claude code', 'anthropic'],
  codex: ['codex', 'openai codex'],
  nodejs: ['node', 'nodejs', 'npm'],
  'gemini-cli': ['gemini cli', 'gemini-cli'],
  wsl: ['wsl', 'linux', 'ubuntu', 'debian', 'subsystem'],
  vscode: ['vscode', 'vs code', 'visual studio code'],
  'windows-terminal': ['windows terminal', 'terminal', 'wt'],
  git: ['git'],
  herdr: ['herdr', 'herdr app', 'agent workspace'],
};

/** Suggests installing a missing tool when the query names it (e.g. "bitwarden", "claude code"). */
export function buildToolRootRows(
  q: string,
  tools: Record<string, ToolInfo>,
  install: Record<string, ToolInstallState>,
  showToast: (msg: string) => void,
): ExtraRootRow[] {
  const query = q.trim().toLowerCase();
  if (query.length < 3) return [];
  const rows: ExtraRootRow[] = [];
  for (const t of Object.values(tools)) {
    if (t.installed || t.installer === 'manual') continue;
    const words = TOOL_KEYWORDS[t.id] ?? [];
    const hit = t.name.toLowerCase().startsWith(query) || words.some((w) => w.startsWith(query) || (query.length >= 4 && query.startsWith(w) && w.length >= 4));
    if (!hit) continue;
    const st = install[t.id];
    rows.push({
      id: `tool-install:${t.id}`,
      title: st?.installing ? `Installing ${t.name}...` : `Install ${t.name}`,
      subtitle: toolStatusText(t, st),
      section: 'Suggestions',
      tag: 'Setup',
      score: 900,
      icon: <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#52525B,#27272A)' }}><Download size={12} /></span>,
      primaryLabel: `Install ${t.name}`,
      onExecute: () => { installTool(t.id, showToast); },
      extraActions: t.homepage ? [{ id: 'tool-home', title: 'Learn More', shortcut: ['Ctrl', 'O'], onSelect: () => callBridge('quicklinks.open', { url: t.homepage }) }] : [],
    });
  }
  return rows;
}
