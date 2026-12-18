import { PERSONAL_COMMANDS, PersonalCommandDef } from '../data/commands';
import { settingOn } from './searchBar';

/**
 * Simple mode (on by default; Settings > General): the launcher is a fast search for programs and files, plus
 * clipboard history, the calculator and window tools. Everything else stays installed but out of sight, and
 * turning Simple mode off brings it all back.
 */
export const isSimpleMode = (settings: Record<string, string> | null | undefined) => settingOn(settings, 'simpleMode');

const KEEP_EXTENSIONS = new Set(['clipboard-ocr', 'file-search', 'task-switcher', 'window-management', 'kill-process']);
/** Commands without an extension: the calculator, and nstart77's own (Settings, Themes, Updates, Quit...). */
const KEEP_CATEGORIES = new Set(['Calculator', 'nstart77']);
/** Search plumbing that stays: open a typed path or URL, Search Files, and Google as the one web fallback. */
const KEEP_IDS = new Set(['fallback:web-default', 'fallback:google', 'fallback:files', 'fallback:url', 'path:open', 'scope:everywhere', 'util:reload-apps']);
const COMMANDS = new Map(PERSONAL_COMMANDS.map((c) => [c.id, c]));

export function simpleKeepsCommand(cmd: PersonalCommandDef): boolean {
  return cmd.extensionId ? KEEP_EXTENSIONS.has(cmd.extensionId) : KEEP_CATEGORIES.has(cmd.category);
}

export function simpleKeepsCommandId(id: string): boolean {
  const cmd = COMMANDS.get(id);
  return cmd ? simpleKeepsCommand(cmd) : false;
}

/** Whether a main-search row stays visible in Simple mode. */
export function simpleKeepsRow(row: { id: string; tag?: string }): boolean {
  if (row.tag === 'Application' || row.tag === 'Game') return true;
  if (KEEP_IDS.has(row.id) || row.id.startsWith('file:') || row.id.startsWith('wm:')) return true;
  return simpleKeepsCommandId(row.id);
}

/** Extension switches as Simple mode sees them: every extension it doesn't keep reads as turned off. */
export function simpleExtensionStates(states: Record<string, boolean>): Record<string, boolean> {
  return new Proxy(states, {
    get: (target, key) => (typeof key === 'string' && !KEEP_EXTENSIONS.has(key) ? false : Reflect.get(target, key)),
  });
}
