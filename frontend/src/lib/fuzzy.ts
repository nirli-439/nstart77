export interface FuzzyMatch {
  score: number;
  indices: number[];
}

export function fuzzyMatch(query: string, target: string, extraKeywords: string[] = []): FuzzyMatch | null {
  const q = query.trim().toLowerCase();
  if (!q) return { score: 0, indices: [] };

  const tLower = target.toLowerCase();
  const direct = scoreString(q, tLower);
  if (direct) return direct;

  let bestExtra: number | null = null;
  for (const kw of extraKeywords) {
    if (!kw) continue;
    const m = scoreString(q, kw.toLowerCase());
    if (m && (bestExtra === null || m.score > bestExtra)) {
      bestExtra = m.score * 0.72;
    }
  }
  return bestExtra !== null ? { score: bestExtra, indices: [] } : null;
}

function scoreString(q: string, target: string): FuzzyMatch | null {
  if (!target) return null;

  // Exact or prefix match gets top priority
  if (target === q) {
    return { score: 1000, indices: Array.from({ length: q.length }, (_, i) => i) };
  }

  const subIdx = target.indexOf(q);
  if (subIdx !== -1) {
    const boundaryBonus = subIdx === 0 || /[\s\-_./]/.test(target[subIdx - 1]) ? 160 : 40;
    const indices = Array.from({ length: q.length }, (_, i) => subIdx + i);
    return { score: 500 + boundaryBonus - subIdx * 2 - target.length * 0.2, indices };
  }

  // Subsequence fuzzy match
  const indices: number[] = [];
  let qi = 0;
  let consecutive = 0;
  let score = 0;
  let prevMatch = -2;

  for (let ti = 0; ti < target.length && qi < q.length; ti++) {
    if (target[ti] === q[qi]) {
      indices.push(ti);
      if (ti === prevMatch + 1) {
        consecutive++;
        score += 18 + consecutive * 6;
      } else {
        consecutive = 0;
        const atBoundary = ti === 0 || /[\s\-_./]/.test(target[ti - 1]);
        score += atBoundary ? 24 : 8;
      }
      prevMatch = ti;
      qi++;
    }
  }

  if (qi < q.length) return null;
  return { score: score - target.length * 0.15, indices };
}

export function frecencyBoost(count: number, lastUsedAt: number): number {
  const hoursAgo = Math.max(0, (Date.now() - lastUsedAt) / 3600000);
  const recencyWeight = hoursAgo < 1 ? 120 : hoursAgo < 24 ? 70 : hoursAgo < 168 ? 30 : 10;
  return Math.min(350, count * 18) + recencyWeight;
}
