import type { CommandOverride, FileSearchResult, FrecencyEntry } from './bridge';
import { frecencyBoost, fuzzyMatch } from './fuzzy.ts';

// Keep the host's ordering (including modification time) within each match kind.
// Exact app titles score 1000, title prefixes up to 660 and loose matches up to 360.
const fileScores = { exact: 990, stem: 850, prefix: 620, contains: 500, mixed: 380, path: 10 };

export function fileScore(kind: FileSearchResult['matchKind'], position: number): number {
  return fileScores[kind ?? 'path'] - position;
}

/** Shared scoring for applications, commands and games. */
export function matchLocal(
  query: string, title: string, override?: CommandOverride, usage?: FrecencyEntry,
  keywords: string[] = [], appPath?: string,
) {
  if (override?.enabled === false) return null;
  const history = usage ? frecencyBoost(usage.count, usage.lastUsedAt) : 0;
  if (!query) return { score: history + (override?.pinned ? 400 : 0), indices: [] };

  const q = query.toLowerCase();
  const alias = override?.alias?.trim().toLowerCase();
  // Match the executable itself (e.g. Code.exe), never the installation directory or source label.
  const exe = appPath?.match(/[^\\/]+\.exe$/i)?.[0].toLowerCase();
  const stem = exe?.slice(0, -4);
  const extras = alias ? [...keywords, alias] : keywords;
  const m = fuzzyMatch(q, title, stem ? [...extras, stem] : extras);
  const executableMatch = exe === q || stem === q;
  if (!m && !executableMatch) return null;

  const score = alias === q ? 1200 : Math.max(m?.score ?? 0, executableMatch ? 950 : 0);
  // Pins and usage break close calls without lifting loose matches above exact names.
  return { score: score + history / 6 + (override?.pinned ? 40 : 0), indices: m?.indices ?? [] };
}
