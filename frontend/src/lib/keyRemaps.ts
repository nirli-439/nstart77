/** A key remap rule as the frontend uses it (camelCase). */
export interface KeyRemapRuleData {
  id: string;
  trigger: string;
  action: string;
  target: string;
  enabled: boolean;
  description: string;
}

/**
 * Parses the `keyRemaps` setting. The host may store rules with PascalCase keys
 * (Id, Trigger, ...), so accept both spellings and fill in safe defaults.
 */
export function parseKeyRemaps(raw?: string | null): KeyRemapRuleData[] {
  if (!raw) return [];
  try {
    const parsed = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    return parsed
      .filter((r) => r && typeof r === 'object')
      .map((r: Record<string, unknown>) => {
        const pick = (k: string) => r[k] ?? r[k.charAt(0).toUpperCase() + k.slice(1)];
        const str = (k: string) => {
          const v = pick(k);
          return typeof v === 'string' ? v : '';
        };
        return {
          id: str('id') || `remap-${Math.random().toString(36).slice(2, 9)}`,
          trigger: str('trigger'),
          action: str('action'),
          target: str('target'),
          enabled: pick('enabled') === true,
          description: str('description'),
        };
      });
  } catch {
    return [];
  }
}
