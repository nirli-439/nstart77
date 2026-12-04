/**
 * The user's name (setting `userName`, asked by Nova on first run) and the
 * time-of-day greeting shown above the launcher's Suggested section.
 * Mirrors host/Services/NovaPersonality.cs (SanitizeName / GreetingPhrase).
 */

export const USER_NAME_MAX = 30;

/** Trim, drop control/format chars, collapse whitespace, cap length. */
export function sanitizeName(raw: unknown): string {
  if (typeof raw !== 'string') return '';
  const cleaned = raw
    .replace(/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/gu, '')
    .replace(/\s+/g, ' ')
    .trim();
  // Cap by code points so an emoji isn't cut in half.
  return Array.from(cleaned).slice(0, USER_NAME_MAX).join('').trim();
}

export const hasHebrew = (s: string) => /\p{Script=Hebrew}/u.test(s);

/** "Good evening, Dana" (Hebrew when the name is Hebrew); null when no name is set. */
export function greetingFor(rawName: unknown, now = new Date()): { text: string; rtl: boolean } | null {
  const name = sanitizeName(rawName);
  if (!name) return null;
  const h = now.getHours();
  const bucket = h >= 5 && h < 12 ? 0 : h >= 12 && h < 17 ? 1 : h >= 17 && h < 22 ? 2 : 3;
  if (hasHebrew(name)) {
    const he = ['בוקר טוב', 'צהריים טובים', 'ערב טוב', 'לילה טוב'][bucket];
    return { text: `${he}, ${name}`, rtl: true };
  }
  const en = ['Good morning', 'Good afternoon', 'Good evening', 'Good night'][bucket];
  return { text: `${en}, ${name}`, rtl: false };
}
