// Glue between LauncherApp's root search and AI Commands, kept out of LauncherApp
// so the shared file only needs a couple of one-line hooks.
import type React from 'react';
import type { ActionItem } from '../components/ActionPanel';
import {
  AI_PROVIDERS, AI_SETTING_CUSTOM, askAiAboutClipboard, findAiPreset, getAiProvider,
  parseCustomAiCommands, providerName, runAiCommand,
} from './aiCommands';

export { setAiSettingsSnapshot } from './aiCommands';

/** Shape-compatible with LauncherApp's RootRow */
export interface AiRootRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: (inlineArg?: string) => void;
  extraActions?: ActionItem[];
}

/** Executes a root command's `aiCommand` id on the clipboard; returns a toast message. */
export async function runRootAiCommand(id: string): Promise<string> {
  if (id === 'ask-clipboard') return askAiAboutClipboard('');
  const preset = findAiPreset(id);
  if (!preset) return 'Unknown AI command';
  return runAiCommand(preset);
}

/**
 * Rows for root search when the user has typed `q`:
 *  - "Ask AI about clipboard" fallback (promoted to the top with the `ai <question>` prefix)
 *  - user-defined custom AI commands whose name matches
 */
export function buildAiRootRows(
  q: string,
  settings: Record<string, string>,
  useSection: string,
  icon: React.ReactNode,
  showToast: (msg: string) => void,
): AiRootRow[] {
  const rows: AiRootRow[] = [];
  const provider = getAiProvider(settings);
  const prefix = q.match(/^ai\s+(.+)$/i);
  const question = prefix ? prefix[1].trim() : q;
  rows.push({
    id: 'fallback:ai-clipboard',
    title: `Ask AI About Clipboard: "${question}"`,
    subtitle: `${providerName(provider)} · your question + clipboard text`,
    section: prefix ? 'Suggestions' : useSection,
    tag: 'AI',
    score: prefix ? 2050 : -8,
    icon,
    primaryLabel: 'Ask AI',
    onExecute: async () => showToast(await askAiAboutClipboard(question)),
    extraActions: AI_PROVIDERS.filter((p) => p.id !== provider).map((p, i) => ({
      id: `ai-clip-${p.id}`,
      title: `Ask ${p.name} About Clipboard`,
      shortcut: ['Ctrl', String(i + 1)],
      onSelect: async () => showToast(await askAiAboutClipboard(question, p.id)),
    })),
  });

  const lower = q.toLowerCase();
  for (const cmd of parseCustomAiCommands(settings[AI_SETTING_CUSTOM])) {
    const name = cmd.name.toLowerCase();
    if (!name.includes(lower) && !lower.startsWith(`${name} `)) continue;
    // "Tweetify some text" -> {query} = "some text"
    const rest = lower.startsWith(`${name} `) ? q.slice(cmd.name.length).trim() : '';
    rows.push({
      id: `ai-custom:${cmd.id}`,
      title: `AI: ${cmd.name}`,
      subtitle: `Custom AI command · ${providerName(cmd.provider ?? provider)}`,
      section: 'Results',
      tag: 'AI Command',
      score: name.startsWith(lower) || rest ? 900 : 400,
      icon,
      primaryLabel: 'Run AI Command',
      onExecute: async () => showToast(await runAiCommand(cmd, { query: rest })),
    });
  }
  return rows;
}
