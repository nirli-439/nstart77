// Pure, synchronous parsing for root-search "smart answers" (bilingual Hebrew + English).
// No React and no bridge calls here, so it stays easy to test.

export type SmartLang = 'he' | 'en';

const HE = '\\u0590-\\u05FF';
const HEB_RE = /[֐-׿]/;

export function isHebrew(s: string): boolean {
  return HEB_RE.test(s);
}

export function queryLang(s: string): SmartLang {
  return isHebrew(s) ? 'he' : 'en';
}

/** Hebrew geresh/gershayim variants -> ASCII quotes, collapse whitespace, drop trailing ?/!. */
function clean(raw: string): string {
  return raw
    .replace(/[׳’‘`]/g, "'")
    .replace(/[״“”]/g, '"')
    .replace(/\s+/g, ' ')
    .trim()
    .replace(/[?؟!.]+$/, '')
    .trim();
}

// ---------------------------------------------------------------------------
// Calculator normalization: "100 דולר לשקל" -> "100 usd to ils"
// ---------------------------------------------------------------------------

/** Hebrew (and a few English) unit / currency words -> tokens evaluateCalculator understands. Longest first. */
const HE_TERMS: { re: string; code: string }[] = [
  { re: 'לירה שטרלינג|לירות שטרלינג|ליש"ט', code: 'gbp' },
  { re: 'מעלות צלזיוס|צלזיוס', code: 'c' },
  { re: 'מעלות פרנהייט|פרנהייט', code: 'f' },
  { re: 'קלווין', code: 'k' },
  { re: 'קילומטרים|קילומטר|ק"מ', code: 'km' },
  { re: 'קילוגרמים|קילוגרם|קילו|ק"ג', code: 'kg' },
  { re: 'סנטימטרים|סנטימטר|ס"מ', code: 'cm' },
  { re: 'מילימטרים|מילימטר|מ"מ', code: 'mm' },
  { re: 'מיליגרם|מ"ג', code: 'mg' },
  { re: 'מטרים|מטר', code: 'm' },
  { re: 'גרמים|גרם', code: 'g' },
  { re: 'מיילים|מייל', code: 'mi' },
  { re: 'רגליים|רגל|פיט', code: 'ft' },
  { re: "אינצ'ים|אינץ'|אינצ'|אינץ", code: 'in' },
  { re: 'יארדים|יארד', code: 'yd' },
  { re: 'אונקיות|אונקיה|אונקייה', code: 'oz' },
  { re: 'פאונדים|פאונד|ליברות|ליברה', code: '__pound' },
  { re: 'דולרים|דולר', code: 'usd' },
  { re: 'שקלים|שקל|ש"ח|שח', code: 'ils' },
  { re: 'יורו', code: 'eur' },
  { re: 'ין יפני|יין יפני', code: 'jpy' },
  { re: 'פרנקים|פרנק', code: 'chf' },
  { re: 'ביטקוין', code: 'btc' },
  { re: 'אתריום', code: 'eth' },
  { re: 'שעות|שעה', code: 'hours' },
  { re: 'דקות|דקה', code: 'minutes' },
  { re: 'שניות|שנייה|שניה', code: 'seconds' },
  { re: 'ימים|יום', code: 'days' },
  { re: 'שבועות|שבוע', code: 'weeks' },
  { re: 'ג\'יגה|גיגה', code: 'gb' },
  { re: 'מגה', code: 'mb' },
];

const EN_TERMS: [RegExp, string][] = [
  [/\b(?:degrees?\s+)?celsius\b|\bdeg\s*c\b|°c\b/gi, 'c'],
  [/\b(?:degrees?\s+)?fahrenheit\b|\bdeg\s*f\b|°f\b/gi, 'f'],
  [/\b(?:degrees?\s+)?kelvin\b/gi, 'k'],
  [/\bkilos?\b|\bkgs\b/gi, 'kg'],
  [/\bkms\b|\bkilometres?\b/gi, 'km'],
  [/\bmetres\b/gi, 'm'],
];

const PREFIX_PHRASES_EN = /^(?:(?:so\s+)?what(?:'s|\s+is|\s+are)\s+|how\s+much\s+(?:is|are)\s+|convert\s+|calculate\s+|calc\s+|compute\s+)/i;
const PREFIX_PHRASES_HE = /^(?:כמה זה יוצא|כמה יוצא|כמה זה|כמה הם|כמה היא|כמה הוא|מה זה|תמיר|המר|תחשב לי|תחשב|חשב)\s+/;

/**
 * Rewrites natural / Hebrew phrasing into the calculator's syntax. Returns null when nothing changed
 * or when the query does not look like a conversion/calculation (must contain a digit).
 */
export function normalizeCalcQuery(raw: string): string | null {
  if (!/\d/.test(raw)) return null;
  let s = clean(raw);
  if (!s) return null;

  // "how many pounds is 5 kg" / "how many shekels are 100 dollars"
  const howMany = s.match(/^how\s+many\s+(.+?)\s+(?:is|are|in)\s+(.+)$/i);
  if (howMany) s = `${howMany[2]} to ${howMany[1]}`;
  // "כמה שקלים זה 100 דולר" / "כמה פאונד הם 5 קילו"
  const kama = s.match(/^כמה\s+(\S+(?:\s\S+)?)\s+(?:זה|הם|יוצא|יוצאים|יש ב|יש ב-|ב-?)\s*(\d.+)$/);
  if (kama) s = `${kama[2]} ל${kama[1]}`;

  s = s.replace(PREFIX_PHRASES_EN, '').replace(PREFIX_PHRASES_HE, '');
  s = s.replace(/\s+(?:בבקשה|please)$/i, '');

  for (const [re, code] of EN_TERMS) s = s.replace(re, ` ${code} `);

  if (isHebrew(s)) {
    for (const t of HE_TERMS) {
      const re = new RegExp(`(?<![${HE}a-zA-Z])([בל]-?)?(?:${t.re})(?![${HE}])`, 'g');
      s = s.replace(re, (_m, pre?: string) => (pre ? ` to ${t.code} ` : ` ${t.code} `));
    }
    // "ב-ILS", "לUSD", "ב $"
    s = s.replace(new RegExp(`(?<![${HE}])[בל]-?\\s*(?=[a-zA-Z$€£₪¥])`, 'g'), ' to ');
    // stand-alone connectors: "100 usd ל ils", "100 usd בתור ils"
    s = s.replace(new RegExp(`(?<![${HE}])(?:ל|ב|בתור|לתוך|ל-|ב-)(?![${HE}])`, 'g'), ' to ');
  }

  // Pound: mass when the other side is a mass unit, otherwise the currency.
  if (s.includes('__pound')) {
    const massy = /\b(kg|g|mg|oz|lb|lbs)\b/i.test(s.replace(/__pound/g, ''));
    s = s.replace(/__pound/g, massy ? 'lb' : 'gbp');
  }

  s = s.replace(/\s+/g, ' ').replace(/\bto\s+to\b/gi, 'to').trim();
  s = s.replace(/^to\s+/i, '');
  if (isHebrew(s)) return null; // leftover Hebrew words -> we didn't understand it
  if (!s || s.toLowerCase() === raw.trim().toLowerCase()) return null;
  return s;
}

// ---------------------------------------------------------------------------
// Places: Hebrew city names (for the calculator's built-in time zones)
// ---------------------------------------------------------------------------

export const HE_PLACES: Record<string, string> = {
  'תל אביב': 'tel aviv', 'תל-אביב': 'tel aviv', 'ת"א': 'tel aviv', 'ירושלים': 'jerusalem', 'ישראל': 'israel',
  'ניו יורק': 'new york', 'ניו-יורק': 'new york', 'לונדון': 'london', 'פריז': 'paris', 'ברלין': 'berlin',
  'טוקיו': 'tokyo', "לוס אנג'לס": 'los angeles', 'לוס אנגלס': 'los angeles', 'סן פרנסיסקו': 'san francisco',
  'דובאי': 'dubai', 'אמסטרדם': 'amsterdam', 'רומא': 'rome', 'מדריד': 'madrid', 'סידני': 'sydney',
  'הונג קונג': 'hong kong', 'סינגפור': 'singapore', 'שיקגו': 'chicago', 'טורונטו': 'toronto', 'בוסטון': 'boston',
  'סיאטל': 'seattle', 'אתונה': 'athens', 'איסטנבול': 'istanbul', 'יפן': 'japan', 'גרמניה': 'germany',
  'צרפת': 'france', 'אנגליה': 'uk', 'בריטניה': 'uk', 'הודו': 'india', 'מומבאי': 'mumbai', 'סיאול': 'seoul',
  'מלבורן': 'melbourne', 'ציריך': 'zurich', 'ליסבון': 'lisbon', 'דבלין': 'dublin', 'דנבר': 'denver',
};

/** City candidates for geocoding: "בחיפה" -> ["חיפה", "בחיפה"]. */
export function cityCandidates(rawCity: string): string[] {
  const c = rawCity.trim().replace(/^(?:in|at|for)\s+/i, '').replace(/[,.]+$/, '').trim();
  if (!c) return [];
  const out: string[] = [];
  if (isHebrew(c)) {
    const m = c.match(/^[בלו]-?(.+)$/);
    if (m && m[1].length >= 2) out.push(m[1].trim());
  }
  out.push(c);
  return [...new Set(out)];
}

// ---------------------------------------------------------------------------
// Time in a place: "time in tokyo", "מה השעה בניו יורק"
// ---------------------------------------------------------------------------

export interface TimeQuery {
  /** Raw city text (may still carry a Hebrew ב prefix); empty = local time. */
  city: string;
  candidates: string[];
  /** Calculator-compatible rewrite when the city is a known Hebrew name ("time in new york"). */
  calcRewrite?: string;
}

export function parseTimeQuery(raw: string): TimeQuery | null {
  const s = clean(raw);
  let city: string | null = null;
  const en = s.match(/^(?:what(?:'s|\s+is)\s+the\s+time|what\s+time\s+is\s+it|current\s+time|local\s+time|the\s+time|time\s+now|time)\s+(?:now\s+)?(?:in|at)\s+(.+)$/i)
    || s.match(/^what\s+time\s+is\s+it\s+(?:now\s+)?(?:in|at)\s+(.+)$/i);
  if (en) city = en[1];
  const he = s.match(/^(?:מה\s+)?(?:ה)?שעה\s+(?:עכשיו\s+)?(?:ב-?|ב)\s*(.+)$/);
  if (!city && he) city = he[1];
  const heNow = s.match(/^(?:מה\s+)?(?:ה)?שעה\s+עכשיו\s+(.+)$/);
  if (!city && heNow) city = heNow[1].replace(/^ב-?/, '');
  if (!city) {
    if (/^(?:מה השעה|מה השעה עכשיו|השעה|what time is it|what's the time)$/i.test(s)) return { city: '', candidates: [], calcRewrite: 'time' };
    return null;
  }
  city = city.replace(/\s+(?:now|right now|עכשיו)$/i, '').trim();
  if (!city) return null;
  const candidates = cityCandidates(city);
  let calcRewrite: string | undefined;
  for (const c of candidates) {
    const en2 = HE_PLACES[c] ?? (isHebrew(c) ? undefined : c.toLowerCase());
    if (en2) { calcRewrite = `time in ${en2}`; break; }
  }
  return { city, candidates, calcRewrite };
}

// ---------------------------------------------------------------------------
// Weather: "weather tel aviv", "מזג אוויר בחיפה", "weather tomorrow london"
// ---------------------------------------------------------------------------

export interface WeatherQuery {
  /** Raw city ('' = use the default / last city). */
  city: string;
  candidates: string[];
  /** 0 = today, 1 = tomorrow ... 6 */
  day: number;
  lang: SmartLang;
}

const EN_WEEKDAYS = ['sunday', 'monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday'];
const HE_WEEKDAYS = ['ראשון', 'שני', 'שלישי', 'רביעי', 'חמישי', 'שישי', 'שבת'];

function daysAheadTo(weekday: number): number {
  return (weekday - new Date().getDay() + 7) % 7;
}

export function parseWeatherQuery(raw: string): WeatherQuery | null {
  const s = clean(raw);
  const lang = queryLang(s);
  let rest: string | null = null;

  const en = s.match(/^(?:what(?:'s|\s+is)\s+the\s+|how(?:'s|\s+is)\s+the\s+)?(?:weather|forecast|temperature)(?:\s+(?:like|forecast|today|now))?(?:\s+(?:in|for|at))?(?:\s+(.*))?$/i);
  if (en) rest = en[1] ?? '';
  const enSuffix = !en && s.match(/^(.+?)\s+(?:weather|forecast)(?:\s+(today|tomorrow|now))?$/i);
  if (enSuffix) rest = `${enSuffix[1]} ${enSuffix[2] ?? ''}`;

  const he = s.match(/^(?:מה\s+|איך\s+|איך\s+יהיה\s+|מה\s+יהיה\s+)?(?:תחזית\s+)?(?:מזג[\s-]*(?:ה)?אוו?יר|מז"א|תחזית|טמפרטורה|כמה\s+מעלות)(?:\s+(?:יהיה|יש|עכשיו))?(?:\s+(.*))?$/);
  if (!en && !enSuffix && he) rest = he[1] ?? '';
  const heSuffix = rest === null && s.match(/^(.+?)\s+מזג[\s-]*(?:ה)?אוו?יר$/);
  if (heSuffix) rest = heSuffix[1];

  if (rest === null) return null;
  let r = ` ${rest.trim()} `;
  let day = 0;
  const take = (re: RegExp, d: number) => {
    if (re.test(r)) {
      day = d;
      r = r.replace(re, ' ');
    }
  };
  take(/\s(?:the\s+)?day\s+after\s+tomorrow\s/i, 2);
  take(/\s(?:ב-?)?מחרתיים\s/, 2);
  take(/\stomorrow\s/i, 1);
  take(/\s(?:ו?ב?-?)מחר\s/, 1);
  take(/\s(?:today|now|tonight)\s/i, 0);
  take(/\s(?:ה|ב)?היום\s|\sהערב\s|\sעכשיו\s/, 0);
  for (let i = 0; i < 7; i++) {
    take(new RegExp(`\\s(?:on\\s+|this\\s+)?${EN_WEEKDAYS[i]}\\s`, 'i'), daysAheadTo(i));
    take(new RegExp(`\\s(?:[בל]?יום\\s+)${HE_WEEKDAYS[i]}\\s`), daysAheadTo(i));
  }
  take(/\s[בל]?שבת\s/, daysAheadTo(6));
  const city = r.replace(/\s(?:in|for|at|like|will be|be)\s/gi, ' ').replace(/\s+/g, ' ').trim()
    .replace(/^(?:in|for|at)\s+/i, '');
  // Guard against generic phrases being read as a city
  if (/^(?:app|application|widget|settings|אפליקציה)$/i.test(city)) return null;
  return { city, candidates: cityCandidates(city), day, lang };
}

/** WMO weather code -> emoji + text. */
export function describeWeatherCode(code: number, lang: SmartLang, isDay = true): { emoji: string; text: string } {
  const t = (en: string, he: string) => (lang === 'he' ? he : en);
  if (code === 0) return { emoji: isDay ? '☀️' : '🌙', text: t('Clear sky', 'שמיים בהירים') };
  if (code === 1) return { emoji: isDay ? '🌤️' : '🌙', text: t('Mainly clear', 'בהיר ברובו') };
  if (code === 2) return { emoji: '⛅', text: t('Partly cloudy', 'מעונן חלקית') };
  if (code === 3) return { emoji: '☁️', text: t('Overcast', 'מעונן') };
  if (code === 45 || code === 48) return { emoji: '🌫️', text: t('Fog', 'ערפל') };
  if (code >= 51 && code <= 55) return { emoji: '🌦️', text: t('Drizzle', 'טפטוף') };
  if (code === 56 || code === 57) return { emoji: '🌧️', text: t('Freezing drizzle', 'טפטוף קופא') };
  if (code === 61) return { emoji: '🌦️', text: t('Light rain', 'גשם קל') };
  if (code === 63) return { emoji: '🌧️', text: t('Rain', 'גשם') };
  if (code === 65) return { emoji: '🌧️', text: t('Heavy rain', 'גשם כבד') };
  if (code === 66 || code === 67) return { emoji: '🌧️', text: t('Freezing rain', 'גשם קופא') };
  if (code === 71) return { emoji: '🌨️', text: t('Light snow', 'שלג קל') };
  if (code === 73) return { emoji: '🌨️', text: t('Snow', 'שלג') };
  if (code === 75) return { emoji: '❄️', text: t('Heavy snow', 'שלג כבד') };
  if (code === 77) return { emoji: '🌨️', text: t('Snow grains', 'גרגרי שלג') };
  if (code === 80 || code === 81) return { emoji: '🌦️', text: t('Rain showers', 'ממטרים') };
  if (code === 82) return { emoji: '⛈️', text: t('Violent rain showers', 'ממטרים עזים') };
  if (code === 85 || code === 86) return { emoji: '🌨️', text: t('Snow showers', 'ממטרי שלג') };
  if (code === 95) return { emoji: '⛈️', text: t('Thunderstorm', 'סופת רעמים') };
  if (code === 96 || code === 99) return { emoji: '⛈️', text: t('Thunderstorm with hail', 'סופת רעמים וברד') };
  return { emoji: '🌡️', text: t('Weather', 'מזג אוויר') };
}

// ---------------------------------------------------------------------------
// Dates: "days until 2027-01-01", "עוד כמה ימים לפסח", "what's the date"
// ---------------------------------------------------------------------------

interface Holiday { names: string[]; he: string; en: string; hebrew?: { months: string[]; day: number }; greg?: { month: number; day: number } }

const HOLIDAYS: Holiday[] = [
  { names: ['פסח', 'pesach', 'passover'], he: 'פסח', en: 'Passover', hebrew: { months: ['Nisan'], day: 15 } },
  { names: ['ראש השנה', 'rosh hashana', 'rosh hashanah'], he: 'ראש השנה', en: 'Rosh Hashanah', hebrew: { months: ['Tishri'], day: 1 } },
  { names: ['יום כיפור', 'יום הכיפורים', 'כיפור', 'yom kippur'], he: 'יום כיפור', en: 'Yom Kippur', hebrew: { months: ['Tishri'], day: 10 } },
  { names: ['סוכות', 'sukkot', 'sukkos'], he: 'סוכות', en: 'Sukkot', hebrew: { months: ['Tishri'], day: 15 } },
  { names: ['שמחת תורה', 'simchat torah'], he: 'שמחת תורה', en: 'Simchat Torah', hebrew: { months: ['Tishri'], day: 22 } },
  { names: ['חנוכה', 'hanukkah', 'chanukah', 'hanukah', 'chanuka'], he: 'חנוכה', en: 'Hanukkah', hebrew: { months: ['Kislev'], day: 25 } },
  { names: ['ט"ו בשבט', 'טו בשבט', 'tu bishvat', "tu b'shvat"], he: 'ט״ו בשבט', en: "Tu BiShvat", hebrew: { months: ['Shevat'], day: 15 } },
  { names: ['פורים', 'purim'], he: 'פורים', en: 'Purim', hebrew: { months: ['Adar', 'Adar II'], day: 14 } },
  { names: ['ל"ג בעומר', 'לג בעומר', 'lag baomer', "lag b'omer"], he: 'ל״ג בעומר', en: 'Lag BaOmer', hebrew: { months: ['Iyar'], day: 18 } },
  { names: ['שבועות', 'shavuot', 'shavuos'], he: 'שבועות', en: 'Shavuot', hebrew: { months: ['Sivan'], day: 6 } },
  { names: ['תשעה באב', "ט' באב", 'tisha bav', "tisha b'av"], he: 'תשעה באב', en: "Tisha B'Av", hebrew: { months: ['Av'], day: 9 } },
  { names: ['christmas', 'xmas', 'כריסמס', 'חג המולד'], he: 'כריסמס', en: 'Christmas', greg: { month: 11, day: 25 } },
  { names: ['new year', 'new years', "new year's", 'סילבסטר', 'השנה האזרחית', 'השנה החדשה'], he: 'השנה האזרחית החדשה', en: "New Year's Day", greg: { month: 0, day: 1 } },
  { names: ['halloween', 'הלווין'], he: 'הלווין', en: 'Halloween', greg: { month: 9, day: 31 } },
  { names: ['valentine', 'valentines', "valentine's day", 'ולנטיין'], he: 'יום האהבה', en: "Valentine's Day", greg: { month: 1, day: 14 } },
];

let hebFmt: Intl.DateTimeFormat | null = null;
function hebrewParts(d: Date): { month: string; day: number } | null {
  try {
    hebFmt ??= new Intl.DateTimeFormat('en-u-ca-hebrew', { month: 'long', day: 'numeric' });
    const parts = hebFmt.formatToParts(d);
    const month = parts.find((p) => p.type === 'month')?.value ?? '';
    const day = Number(parts.find((p) => p.type === 'day')?.value ?? NaN);
    return month && Number.isFinite(day) ? { month, day } : null;
  } catch {
    return null;
  }
}

function startOfToday(): Date {
  const d = new Date();
  d.setHours(0, 0, 0, 0);
  return d;
}

function nextHolidayDate(h: Holiday): Date | null {
  const today = startOfToday();
  if (h.greg) {
    let d = new Date(today.getFullYear(), h.greg.month, h.greg.day);
    if (d < today) d = new Date(today.getFullYear() + 1, h.greg.month, h.greg.day);
    return d;
  }
  if (h.hebrew) {
    for (let i = 0; i < 400; i++) {
      const d = new Date(today.getFullYear(), today.getMonth(), today.getDate() + i);
      const p = hebrewParts(d);
      if (p && p.day === h.hebrew.day && h.hebrew.months.includes(p.month)) return d;
    }
  }
  return null;
}

function parseDateText(raw: string): Date | null {
  const s = raw.trim();
  let m = s.match(/^(\d{4})-(\d{1,2})-(\d{1,2})$/);
  if (m) return new Date(+m[1], +m[2] - 1, +m[3]);
  // Day-first (Israeli/European): 1.1.2027, 01/01/2027, 1/1/27
  m = s.match(/^(\d{1,2})[./](\d{1,2})[./](\d{2,4})$/);
  if (m) {
    const y = m[3].length === 2 ? 2000 + +m[3] : +m[3];
    return new Date(y, +m[2] - 1, +m[1]);
  }
  m = s.match(/^(\d{1,2})[./](\d{1,2})$/);
  if (m) {
    const today = startOfToday();
    let d = new Date(today.getFullYear(), +m[2] - 1, +m[1]);
    if (d < today) d = new Date(today.getFullYear() + 1, +m[2] - 1, +m[1]);
    return d;
  }
  if (/[a-z]/i.test(s) && /\d/.test(s)) {
    const d = new Date(s);
    if (!Number.isNaN(d.getTime())) {
      d.setHours(0, 0, 0, 0);
      return d;
    }
  }
  return null;
}

export interface LocalAnswer {
  kind: 'date' | 'time';
  title: string;
  subtitle: string;
  copyValue: string;
  lang: SmartLang;
}

function fmtDate(d: Date, lang: SmartLang): string {
  return d.toLocaleDateString(lang === 'he' ? 'he-IL' : 'en-US', { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' });
}

/** Days until/since a date or (Jewish / civil) holiday. */
export function parseDaysUntil(raw: string): LocalAnswer | null {
  const s = clean(raw);
  const lang = queryLang(s);
  let target = '';
  let since = false;
  const en = s.match(/^(?:how\s+many\s+)?days\s+(?:are\s+)?(?:left\s+)?(until|till|til|to|before|since)\s+(.+)$/i)
    || s.match(/^(?:how\s+long|how\s+many\s+days)\s+(?:until|till|to|before)\s+(.+)$/i)
    || s.match(/^when\s+is\s+(.+)$/i);
  if (en) {
    since = /since/i.test(en[1] ?? '');
    target = en[en.length - 1];
  }
  const he = !en && (s.match(/^(?:עוד\s+)?כמה\s+(?:ימים|זמן)\s+(?:נשארו\s+|נשאר\s+|יש\s+)?(?:עד\s+)?(?:ל-?|עד\s+)?(.+)$/)
    || s.match(/^(?:ימים|זמן)\s+(?:עד|ל-?)\s*(.+)$/)
    || s.match(/^(?:מתי|באיזה תאריך)\s+(?:יהיה\s+|חל\s+|יוצא\s+|זה\s+)?(.+)$/)
    || s.match(/^כמה\s+ימים\s+עברו\s+(?:מאז|מ-?)\s*(.+)$/));
  if (he) {
    since = /עברו/.test(s);
    target = he[1].replace(/^(?:חג\s+(?:ה)?)/, '').trim();
  }
  if (!target) return null;
  target = target.replace(/^(?:the\s+)?/i, '').trim();
  const asksWhen = /^when\s+is/i.test(s) || /^(?:מתי|באיזה תאריך)/.test(s);

  const lowTarget = target.toLowerCase();
  const holiday = HOLIDAYS.find((h) => h.names.some((n) => lowTarget === n || lowTarget === `ה${n}` || lowTarget.replace(/^ל-?/, '') === n));
  let date: Date | null = null;
  let label = target;
  if (holiday) {
    date = nextHolidayDate(holiday);
    label = lang === 'he' ? holiday.he : holiday.en;
  } else {
    if (asksWhen) return null; // "when is ..." without a known holiday is a question for the AI
    date = parseDateText(target.replace(/^ל-?/, ''));
  }
  if (!date) return null;
  const today = startOfToday();
  const diff = Math.round((date.getTime() - today.getTime()) / 86400000);
  const n = Math.abs(diff);
  const dateText = fmtDate(date, lang);
  let title: string;
  if (lang === 'he') {
    if (diff === 0) title = `${label} היום!`;
    else if (diff > 0 && !since) title = n === 1 ? `מחר ${label}` : `עוד ${n} ימים ל${/^\d/.test(label) ? '-' : ''}${label}`;
    else title = `עברו ${n} ימים מאז ${label}`;
  } else {
    if (diff === 0) title = `${label} is today!`;
    else if (diff > 0 && !since) title = n === 1 ? `1 day until ${label}` : `${n} days until ${label}`;
    else title = `${n} days since ${label}`;
  }
  const weeks = n >= 14 ? (lang === 'he' ? ` · ${(n / 7).toFixed(1)} שבועות` : ` · ${(n / 7).toFixed(1)} weeks`) : '';
  return { kind: 'date', title, subtitle: `${dateText}${weeks}`, copyValue: String(n), lang };
}

/** "מה התאריך היום", "what's the date", "איזה יום היום" */
export function parseTodayQuery(raw: string): LocalAnswer | null {
  const s = clean(raw);
  if (/^(?:מה\s+)?(?:ה)?תאריך(?:\s+(?:היום|של היום))?$|^איזה\s+יום\s+(?:היום|זה היום)$|^מה\s+היום$/.test(s)) {
    const d = new Date();
    const he = fmtDate(d, 'he');
    let hebDate = '';
    try { hebDate = new Intl.DateTimeFormat('he-u-ca-hebrew', { day: 'numeric', month: 'long', year: 'numeric' }).format(d); } catch { }
    return { kind: 'date', title: he, subtitle: hebDate, copyValue: he, lang: 'he' };
  }
  if (/^(?:what(?:'s|\s+is)\s+)?(?:the\s+)?(?:date|today's date)(?:\s+today)?$|^what\s+day\s+is\s+(?:it|today)$/i.test(s)) {
    const d = new Date();
    const en = fmtDate(d, 'en');
    let hebDate = '';
    try { hebDate = new Intl.DateTimeFormat('en-u-ca-hebrew', { day: 'numeric', month: 'long', year: 'numeric' }).format(d); } catch { }
    return { kind: 'date', title: en, subtitle: hebDate ? `Hebrew date: ${hebDate}` : '', copyValue: en, lang: 'en' };
  }
  return null;
}

// ---------------------------------------------------------------------------
// "Is this a question for the AI?"
// ---------------------------------------------------------------------------

const EN_QUESTION_WORDS = new Set([
  'what', "what's", 'whats', 'who', "who's", 'whom', 'whose', 'why', 'how', "how's", 'when', 'where', "where's", 'which',
  'is', 'are', 'was', 'were', 'can', 'could', 'should', 'would', 'will', 'do', 'does', 'did', 'explain', 'tell', 'define',
  'describe', 'summarize', 'translate', 'write', 'give', 'list', 'compare', 'suggest', 'recommend', 'help',
]);
const HE_QUESTION_WORDS = new Set([
  'מה', 'מי', 'למה', 'מדוע', 'איך', 'כיצד', 'מתי', 'איפה', 'היכן', 'כמה', 'האם', 'איזה', 'איזו', 'אילו', 'הסבר', 'תסביר',
  'ספר', 'תספר', 'תכתוב', 'כתוב', 'תרגם', 'תתרגם', 'תן', 'תני', 'תמליץ', 'המלץ', 'השווה', 'תשווה', 'יש', 'יהיה', 'אפשר', 'מהו', 'מהי', 'מהם',
]);

export function isQuestionLike(raw: string): boolean {
  const s = raw.trim();
  if (s.length < 5) return false;
  const words = s.split(/\s+/);
  if (/[?؟]$/.test(s) && words.length >= 2) return true;
  const first = words[0].toLowerCase().replace(/[,:]$/, '');
  return words.length >= 3 && (EN_QUESTION_WORDS.has(first) || HE_QUESTION_WORDS.has(first));
}

export function wordCount(raw: string): number {
  return raw.trim().split(/\s+/).filter(Boolean).length;
}

// ---------------------------------------------------------------------------
// AI prompt + intent JSON
// ---------------------------------------------------------------------------

export type SmartIntent =
  | { intent: 'weather'; city?: string; day?: number }
  | { intent: 'currency'; amount: number; from: string; to: string }
  | { intent: 'unit'; value: number; from: string; to: string }
  | { intent: 'time'; city: string };

export function buildAiPrompt(question: string): string {
  const now = new Date();
  let tz = '';
  try { tz = Intl.DateTimeFormat().resolvedOptions().timeZone; } catch { }
  return [
    "You are the quick-answer box inside a desktop launcher. Answer the user's question below.",
    'Rules: reply in the same language as the question (a Hebrew question gets a Hebrew answer). Be concise: 1-4 short sentences or a short list, plain text, no markdown headings, no preamble, no follow-up offers. Do not read, create or change files and do not run commands.',
    'Special case: if the question is only about the weather / forecast / rain / temperature in a place, a currency conversion, a unit conversion, or the current time in a place, reply with ONLY one line of minified JSON and nothing else, with place names in English:',
    '{"intent":"weather","city":"Haifa","day":1}  (day: 0 = today, 1 = tomorrow, up to 6; omit city if none was given)',
    '{"intent":"currency","amount":100,"from":"USD","to":"ILS"}',
    '{"intent":"unit","value":5,"from":"kg","to":"lb"}',
    '{"intent":"time","city":"Tokyo"}',
    `Current local date and time: ${now.toLocaleString('en-GB')}${tz ? ` (${tz})` : ''}.`,
    '',
    'Question:',
    question.trim(),
  ].join('\n');
}

/** Detects the intent JSON reply; returns null for a normal text answer. */
export function parseIntentReply(answer: string): SmartIntent | null {
  const t = answer.trim().replace(/^```(?:json)?\s*/i, '').replace(/\s*```$/, '').trim();
  if (!t.startsWith('{') || t.length > 400) return null;
  try {
    const o = JSON.parse(t.slice(0, t.lastIndexOf('}') + 1));
    if (!o || typeof o.intent !== 'string') return null;
    if (o.intent === 'weather') {
      return { intent: 'weather', city: typeof o.city === 'string' ? o.city : undefined, day: Math.max(0, Math.min(6, Number(o.day) || 0)) };
    }
    if (o.intent === 'currency' && Number.isFinite(Number(o.amount)) && o.from && o.to) {
      return { intent: 'currency', amount: Number(o.amount), from: String(o.from), to: String(o.to) };
    }
    if (o.intent === 'unit' && Number.isFinite(Number(o.value)) && o.from && o.to) {
      return { intent: 'unit', value: Number(o.value), from: String(o.from), to: String(o.to) };
    }
    if (o.intent === 'time' && typeof o.city === 'string' && o.city.trim()) return { intent: 'time', city: o.city };
  } catch { }
  return null;
}
