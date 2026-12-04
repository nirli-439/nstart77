import type { FrecencyEntry } from './bridge';
import { frecencyBoost } from './fuzzy';

/**
 * Empty-query suggestions built from usage history.
 *
 * Score = 0.6 × frecency boost (count + recency, same as search ranking)
 *       + time-context: for every remembered use, a Gaussian weight on the
 *         circular hour distance to "now" (sigma 1.25h), multiplied by a
 *         day-of-week factor (same weekday 1.2, same weekday/weekend class 1.0,
 *         otherwise 0.5) and a 21-day half-life age decay.
 * Entries without a history (legacy rows) fall back to their lastUsedAt.
 */

export interface SuggestionPick {
  id: string;
  score: number;
  hint: string;
}

const HOUR_MS = 3600 * 1000;
const DAY_MS = 24 * HOUR_MS;
const HOUR_SIGMA = 1.25;
const CONTEXT_WEIGHT = 45;
// Damp raw frecency so an established time-of-day habit can outrank a heavy-but-stale item
const BASE_WEIGHT = 0.6;

const isWeekend = (d: number) => d === 0 || d === 6;
const fracHour = (dt: Date) => dt.getHours() + dt.getMinutes() / 60;
const hourDist = (a: number, b: number) => {
  const d = Math.abs(a - b) % 24;
  return Math.min(d, 24 - d);
};

function formatHour(h: number): string {
  // Round to the nearest half hour, e.g. 9:00 / 13:30
  const half = Math.round(h * 2) / 2;
  const hh = Math.floor(half) % 24;
  return `${hh}:${half % 1 ? '30' : '00'}`;
}

export function formatUsedAgo(ts: number, now: number): string {
  const diff = Math.max(0, now - ts);
  const min = Math.floor(diff / 60000);
  if (min < 1) return 'Used just now';
  if (min < 60) return `Used ${min}m ago`;
  const h = Math.floor(min / 60);
  if (h < 24) return `Used ${h}h ago`;
  const d = Math.floor(h / 24);
  if (d === 1) return 'Used yesterday';
  if (d < 30) return `Used ${d}d ago`;
  return `Used ${Math.floor(d / 30)}mo ago`;
}

function historyOf(f: FrecencyEntry): number[] {
  return f.history && f.history.length > 0 ? f.history : f.lastUsedAt ? [f.lastUsedAt] : [];
}

/** Ranks usage entries for the current moment; returns best first. */
export function rankSuggestions(frecency: FrecencyEntry[], now = Date.now()): SuggestionPick[] {
  const nowDt = new Date(now);
  const nowHour = fracHour(nowDt);
  const nowDay = nowDt.getDay();
  const out: SuggestionPick[] = [];

  for (const f of frecency) {
    const hist = historyOf(f);
    let ctx = 0;
    const nearHours: number[] = [];
    for (const ts of hist) {
      const dt = new Date(ts);
      const h = fracHour(dt);
      const dh = hourDist(h, nowHour);
      const day = dt.getDay();
      const dayFactor = day === nowDay ? 1.2 : isWeekend(day) === isWeekend(nowDay) ? 1 : 0.5;
      const age = Math.pow(0.5, Math.max(0, now - ts) / (21 * DAY_MS));
      ctx += Math.exp(-(dh * dh) / (2 * HOUR_SIGMA * HOUR_SIGMA)) * dayFactor * age;
      if (dh <= 1) nearHours.push(h);
    }
    const score = frecencyBoost(f.count, f.lastUsedAt) * BASE_WEIGHT + ctx * CONTEXT_WEIGHT;

    let hint: string;
    if (now - f.lastUsedAt < 3 * HOUR_MS) {
      hint = formatUsedAgo(f.lastUsedAt, now);
    } else if (nearHours.length >= 3) {
      // Circular-safe mean: shift hours relative to now before averaging
      const mean = nowHour + nearHours.reduce((s, h) => {
        let d = h - nowHour;
        if (d > 12) d -= 24;
        if (d < -12) d += 24;
        return s + d;
      }, 0) / nearHours.length;
      hint = `Often used around ${formatHour((mean + 24) % 24)}`;
    } else if (f.count >= 5) {
      hint = `Used ${f.count}× · ${formatUsedAgo(f.lastUsedAt, now).replace(/^Used /, 'last ')}`;
    } else {
      hint = formatUsedAgo(f.lastUsedAt, now);
    }
    out.push({ id: f.itemId, score, hint });
  }

  out.sort((a, b) => b.score - a.score);
  return out;
}

/** Most recently used entries, newest first. */
export function recentUses(frecency: FrecencyEntry[]): FrecencyEntry[] {
  return [...frecency].sort((a, b) => b.lastUsedAt - a.lastUsedAt);
}
