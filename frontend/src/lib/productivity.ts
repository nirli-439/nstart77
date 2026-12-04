// Natural-language date/time parsing + helpers for tasks and calendar events from the search bar.

export interface LocalTask {
  id: number;
  title: string;
  notes: string;
  dueAt: number | null;
  hasTime: boolean;
  completed: boolean;
  completedAt: number | null;
  createdAt: number;
}

export interface ParsedWhen {
  /** Input with the date/time words removed. */
  title: string;
  start: Date | null;
  end: Date | null;
  hasDate: boolean;
  hasTime: boolean;
  /** Event length in minutes (from "for 30m" or a "13:00-14:30" range); null when not given. */
  durationMin: number | null;
}

const WEEKDAYS: Record<string, number> = {
  sunday: 0, sun: 0, monday: 1, mon: 1, tuesday: 2, tues: 2, tue: 2, wednesday: 3, wed: 3,
  thursday: 4, thurs: 4, thur: 4, thu: 4, friday: 5, fri: 5, saturday: 6, sat: 6,
};
const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];
const MONTH_RE = '(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)';

function startOfDay(d: Date): Date {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate());
}
function addDays(d: Date, n: number): Date {
  const x = new Date(d);
  x.setDate(x.getDate() + n);
  return x;
}
function monthIndex(name: string): number {
  return MONTHS.indexOf(name.slice(0, 3).toLowerCase());
}
function dayFirstLocale(): boolean {
  const lang = (typeof navigator !== 'undefined' && navigator.language) || 'en-US';
  return !/^en-(US|PH|CA)$/i.test(lang);
}
function to24(h: number, ampm?: string): number {
  if (!ampm) return h;
  const pm = ampm.toLowerCase() === 'pm';
  if (h === 12) return pm ? 12 : 0;
  return pm ? h + 12 : h;
}
function unitToMinutes(n: number, unit: string): number {
  const u = unit.toLowerCase();
  if (u.startsWith('h')) return Math.round(n * 60);
  if (u.startsWith('d')) return Math.round(n * 1440);
  if (u.startsWith('w')) return Math.round(n * 10080);
  return Math.round(n);
}
function makeDate(y: number, m: number, d: number): Date | null {
  if (m < 0 || m > 11 || d < 1 || d > 31) return null;
  const x = new Date(y, m, d);
  return x.getMonth() === m ? x : null;
}
/** A month/day without a year means the next occurrence. */
function upcoming(m: number, d: number, now: Date): Date | null {
  const thisYear = makeDate(now.getFullYear(), m, d);
  if (!thisYear) return null;
  return thisYear < startOfDay(now) ? makeDate(now.getFullYear() + 1, m, d) : thisYear;
}

/**
 * Parses natural-language dates/times out of free text, e.g.
 * "lunch with Dana tomorrow 13:00", "call mom fri 5pm for 30m", "standup in 2 hours",
 * "report due 12/25", "dentist dec 3 at 9:30-10:15".
 */
export function parseWhen(input: string, now: Date = new Date()): ParsedWhen {
  let s = ` ${input} `;
  let baseDate: Date | null = null;
  let time: { h: number; m: number } | null = null;
  let exact: Date | null = null;
  let durationMin: number | null = null;
  let tonight = false;
  let weekdayIsToday = false;

  const take = (re: RegExp, fn: (m: RegExpExecArray) => boolean) => {
    const m = re.exec(s);
    if (m && fn(m)) s = s.slice(0, m.index) + ' ' + s.slice(m.index + m[0].length);
  };

  // Durations: "for 30m", "for 1.5 hours", "for 1h 30m", "for an hour", "for half an hour"
  take(/\bfor\s+(half\s+an?\s+hour|an?\s+hour)\b/i, (m) => {
    durationMin = /half/i.test(m[1]) ? 30 : 60;
    return true;
  });
  take(/\bfor\s+(\d+(?:[.,]\d+)?)\s*(h|hrs?|hours?|m|mins?|minutes?)\b(?:\s*(\d+)\s*(m|mins?|minutes?)\b)?/i, (m) => {
    durationMin = unitToMinutes(parseFloat(m[1].replace(',', '.')), m[2]) + (m[3] ? parseInt(m[3], 10) : 0);
    return durationMin > 0;
  });

  // Relative: "in 2 hours", "in 30 min", "in an hour", "in 3 days", "in 2 weeks"
  take(/\bin\s+(\d+(?:[.,]\d+)?|an?|half\s+an?)\s*(m|mins?|minutes?|h|hrs?|hours?|d|days?|w|weeks?)\b/i, (m) => {
    const raw = m[1].toLowerCase();
    const n = raw.startsWith('half') ? 0.5 : /^an?$/.test(raw) ? 1 : parseFloat(raw.replace(',', '.'));
    const unit = m[2].toLowerCase();
    if (unit.startsWith('d') || unit.startsWith('w')) {
      baseDate = addDays(startOfDay(now), Math.round(unitToMinutes(n, unit) / 1440));
    } else {
      exact = new Date(now.getTime() + unitToMinutes(n, unit) * 60000);
    }
    return true;
  });

  // Time ranges: "13:00-14:30", "1pm-2pm", "from 9 to 10:30am", "9:30 until 11"
  take(/\b(?:from\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\s*(?:-|–|to|until|till)\s*(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b/i, (m) => {
    if (!(m[2] || m[5] || m[3] || m[6])) return false; // needs a colon or am/pm to be a time
    const endAmPm = m[6];
    const startAmPm = m[3] || (endAmPm && parseInt(m[1], 10) <= parseInt(m[4], 10) ? endAmPm : undefined);
    const sh = to24(parseInt(m[1], 10), startAmPm);
    const eh = to24(parseInt(m[4], 10), endAmPm);
    const sm = m[2] ? parseInt(m[2], 10) : 0;
    const em = m[5] ? parseInt(m[5], 10) : 0;
    if (sh > 23 || eh > 23 || sm > 59 || em > 59) return false;
    time = { h: sh, m: sm };
    let diff = eh * 60 + em - (sh * 60 + sm);
    if (diff <= 0) diff += 24 * 60;
    durationMin = diff;
    return true;
  });

  // Day words
  take(/\b(?:the\s+)?day\s+after\s+(?:tomorrow|tmrw?)\b/i, () => { baseDate = addDays(startOfDay(now), 2); return true; });
  take(/\b(tomorrow|tomorow|tmrw|tmr)\b/i, () => { baseDate = addDays(startOfDay(now), 1); return true; });
  take(/\btonight\b/i, () => { baseDate = startOfDay(now); tonight = true; return true; });
  take(/\btoday\b/i, () => { baseDate = startOfDay(now); return true; });
  take(/\bnext\s+week\b/i, () => {
    const d = startOfDay(now);
    const delta = ((1 - d.getDay() + 7) % 7) || 7; // next Monday
    baseDate = addDays(d, delta);
    return true;
  });

  // Weekdays: full names anywhere; short names only after on/this/next.
  take(/\b(?:(on|this|next)\s+)?(monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues?|wed|thu(?:rs?)?|fri|sat|sun)\b/i, (m) => {
    const word = m[2].toLowerCase();
    const isFull = word.length > 4 && word.endsWith('day');
    // "mon", "wed", "sat", "sun" are ordinary words too: only treat them as days after on/this/next.
    if (!isFull && !m[1] && ['mon', 'wed', 'sat', 'sun'].includes(word)) return false;
    const target = WEEKDAYS[word];
    if (target === undefined) return false;
    const d = startOfDay(now);
    let delta = (target - d.getDay() + 7) % 7;
    if (m[1]?.toLowerCase() === 'next' && delta === 0) delta = 7;
    weekdayIsToday = delta === 0;
    baseDate = addDays(d, delta);
    return true;
  });

  // Dates: ISO, "dec 25", "25 dec", "12/25", "25.12.2026"
  take(/\b(\d{4})-(\d{1,2})-(\d{1,2})\b/, (m) => {
    const d = makeDate(+m[1], +m[2] - 1, +m[3]);
    if (d) baseDate = d;
    return Boolean(d);
  });
  take(new RegExp(`\\b(?:on\\s+)?${MONTH_RE}\\.?\\s+(\\d{1,2})(?:st|nd|rd|th)?(?:,?\\s+(\\d{4}))?\\b`, 'i'), (m) => {
    const mi = monthIndex(m[1]);
    const d = m[3] ? makeDate(+m[3], mi, +m[2]) : upcoming(mi, +m[2], now);
    if (d) baseDate = d;
    return Boolean(d);
  });
  take(new RegExp(`\\b(?:on\\s+)?(\\d{1,2})(?:st|nd|rd|th)?\\s+(?:of\\s+)?${MONTH_RE}\\.?(?:,?\\s+(\\d{4}))?\\b`, 'i'), (m) => {
    const mi = monthIndex(m[2]);
    const d = m[3] ? makeDate(+m[3], mi, +m[1]) : upcoming(mi, +m[1], now);
    if (d) baseDate = d;
    return Boolean(d);
  });
  take(/\b(?:on\s+)?(\d{1,2})[/.](\d{1,2})(?:[/.](\d{2,4}))?\b/, (m) => {
    const a = +m[1];
    const b = +m[2];
    const build = (day: number, month: number): Date | null => {
      if (m[3]) {
        const y = m[3].length === 2 ? 2000 + +m[3] : +m[3];
        return makeDate(y, month - 1, day);
      }
      return upcoming(month - 1, day, now);
    };
    // Day-first (e.g. 25/12) unless the locale is US-style; fall back to the other order if invalid.
    const d = dayFirstLocale() ? build(a, b) ?? build(b, a) : build(b, a) ?? build(a, b);
    if (d) baseDate = d;
    return Boolean(d);
  });

  // Times: "13:00", "at 9:30pm", "1pm", "@ 3pm", "at 9", "noon", "midnight"
  if (!time) {
    take(/\b(noon|midday|midnight)\b/i, (m) => {
      time = m[1].toLowerCase() === 'midnight' ? { h: 0, m: 0 } : { h: 12, m: 0 };
      return true;
    });
  }
  if (!time) {
    take(/(?:\bat\s+|@\s*|\b)(\d{1,2}):(\d{2})\s*(am|pm)?\b/i, (m) => {
      const h = to24(+m[1], m[3]);
      if (h > 23 || +m[2] > 59) return false;
      time = { h, m: +m[2] };
      return true;
    });
  }
  if (!time) {
    take(/(?:\bat\s+|@\s*|\b)(\d{1,2})\s*(am|pm)\b/i, (m) => {
      if (+m[1] < 1 || +m[1] > 12) return false;
      time = { h: to24(+m[1], m[2]), m: 0 };
      return true;
    });
  }
  if (!time) {
    take(/(?:\bat|@)\s*(\d{1,2})\b(?![:/.])/i, (m) => {
      let h = +m[1];
      if (h > 23) return false;
      if (h >= 1 && h <= 7) h += 12; // "at 3" almost always means 15:00
      time = { h, m: 0 };
      return true;
    });
  }

  // Clean up the remaining title
  let title = s.replace(/\s+/g, ' ').trim();
  for (let i = 0; i < 3; i++) {
    title = title
      .replace(/(?:^|\s)(?:on|at|by|due|from|for|in|@|,|-|–)\s*$/i, '')
      .replace(/^(?:on|at|by|due)\s+/i, '')
      .trim();
  }
  title = title.replace(/[,;\s]+$/, '').trim();

  // Combine
  let start: Date | null = null;
  let hasTime = false;
  let hasDate = false;
  const t = time as { h: number; m: number } | null;
  const bd = baseDate as Date | null;
  const ex = exact as Date | null;
  if (ex) {
    start = ex;
    hasTime = true;
    hasDate = true;
  } else if (bd || t) {
    hasDate = true;
    const day = bd ?? startOfDay(now);
    start = new Date(day);
    if (t) {
      start.setHours(t.h, t.m, 0, 0);
      hasTime = true;
      if (!bd && start.getTime() < now.getTime()) start = addDays(start, 1);
      else if (weekdayIsToday && start.getTime() < now.getTime()) start = addDays(start, 7);
    } else if (tonight) {
      start.setHours(20, 0, 0, 0);
      hasTime = true;
    }
  }

  const dur = durationMin as number | null;
  let end: Date | null = null;
  if (start) {
    end = hasTime ? new Date(start.getTime() + (dur ?? 60) * 60000) : addDays(startOfDay(start), 1);
  }

  return { title, start, end, hasDate, hasTime, durationMin: dur };
}

/** Event defaults: no date/time given → starts at the next full hour today. */
export function resolveEventTimes(p: ParsedWhen, now: Date = new Date()): { start: Date; end: Date; allDay: boolean; defaulted: boolean } {
  if (p.start && p.end) return { start: p.start, end: p.end, allDay: !p.hasTime, defaulted: false };
  const start = new Date(now);
  start.setMinutes(0, 0, 0);
  start.setHours(start.getHours() + 1);
  const end = new Date(start.getTime() + (p.durationMin ?? 60) * 60000);
  return { start, end, allDay: false, defaulted: true };
}

const pad = (n: number) => String(n).padStart(2, '0');

export function formatTime(d: Date): string {
  return d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', hour12: false });
}

export function formatDay(d: Date, now: Date = new Date()): string {
  const diff = Math.round((startOfDay(d).getTime() - startOfDay(now).getTime()) / 86400000);
  const label = d.toLocaleDateString('en-GB', { weekday: 'short', month: 'short', day: 'numeric', year: d.getFullYear() !== now.getFullYear() ? 'numeric' : undefined });
  if (diff === 0) return `Today (${label})`;
  if (diff === 1) return `Tomorrow (${label})`;
  if (diff === -1) return `Yesterday (${label})`;
  return label;
}

export function formatEventWhen(start: Date, end: Date, allDay: boolean): string {
  if (allDay) return `${formatDay(start)} · all day`;
  const sameDay = startOfDay(start).getTime() === startOfDay(end).getTime();
  const mins = Math.round((end.getTime() - start.getTime()) / 60000);
  const len = mins % 60 === 0 ? `${mins / 60}h` : mins > 60 ? `${Math.floor(mins / 60)}h ${mins % 60}m` : `${mins}m`;
  return sameDay
    ? `${formatDay(start)} · ${formatTime(start)}–${formatTime(end)} (${len})`
    : `${formatDay(start)} ${formatTime(start)} → ${formatDay(end)} ${formatTime(end)}`;
}

export function formatDue(dueAt: number | null, hasTime: boolean): string {
  if (!dueAt) return '';
  const d = new Date(dueAt);
  return hasTime ? `${formatDay(d)} ${formatTime(d)}` : formatDay(d);
}

/** Local wall-clock timestamp for Google Calendar ("20261205T130000") or ISO-ish for the host. */
export function gcalStamp(d: Date, allDay: boolean): string {
  const day = `${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}`;
  return allDay ? day : `${day}T${pad(d.getHours())}${pad(d.getMinutes())}00`;
}

export function localIso(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:00`;
}

export function googleCalendarUrl(title: string, start: Date, end: Date, allDay: boolean, details = ''): string {
  const params = new URLSearchParams();
  params.set('action', 'TEMPLATE');
  params.set('text', title);
  params.set('dates', `${gcalStamp(start, allDay)}/${gcalStamp(end, allDay)}`);
  if (details) params.set('details', details);
  try {
    const tz = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (tz && !allDay) params.set('ctz', tz);
  } catch {
    /* ignore */
  }
  return `https://calendar.google.com/calendar/render?${params.toString()}`;
}

export function isOverdue(t: LocalTask, now: Date = new Date()): boolean {
  if (!t.dueAt || t.completed) return false;
  if (t.hasTime) return t.dueAt < now.getTime();
  return t.dueAt < startOfDay(now).getTime();
}

/** Root-search prefixes. */
export const TASK_PREFIX = /^(?:task|todo|add\s+task)\s+(.+)$/i;
export const EVENT_PREFIX = /^(?:event|cal|calendar|add\s+event)\s+(.+)$/i;

export function capitalizeFirst(s: string): string {
  return s ? s.charAt(0).toUpperCase() + s.slice(1) : s;
}
