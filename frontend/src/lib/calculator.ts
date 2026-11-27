import type { CurrencyConfig } from './bridge';

export interface CalcResult {
  expression: string;
  answer: string;
  copyValue: string;
  kind: 'Equation' | 'Unit Conversion' | 'Currency' | 'Date & Time' | 'Number Base' | 'Color';
  subtext?: string;
  leftMeta?: string;
  rightMeta?: string;
  leftSegments?: { text: string; muted?: boolean }[];
  alternatives?: { code: string; label: string; copyValue: string }[];
}

export interface CurrencyCatalogEntry {
  code: string;
  name: string;
  symbol: string;
  fallbackRate: number; // per 1 USD
  aliases?: string[];
}

export interface CurrencyContext {
  currencies: CurrencyConfig[];
  defaultTarget?: string;
  liveRates?: Record<string, number>;
  ratesUpdatedAt?: number;
  ratesSource?: 'live' | 'cached' | 'offline';
}

export const CURRENCY_CATALOG: CurrencyCatalogEntry[] = [
  { code: 'USD', name: 'US Dollar', symbol: '$', fallbackRate: 1, aliases: ['dollar', 'dollars', 'us$', 'buck', 'bucks'] },
  { code: 'ILS', name: 'Israeli New Shekel', symbol: '₪', fallbackRate: 3.68, aliases: ['shekel', 'shekels', 'nis', 'sheqel', 'sheqels'] },
  { code: 'EUR', name: 'Euro', symbol: '€', fallbackRate: 0.92, aliases: ['euro', 'euros'] },
  { code: 'GBP', name: 'British Pound', symbol: '£', fallbackRate: 0.79, aliases: ['pound', 'pounds', 'sterling'] },
  { code: 'JPY', name: 'Japanese Yen', symbol: '¥', fallbackRate: 153.5, aliases: ['yen'] },
  { code: 'CAD', name: 'Canadian Dollar', symbol: 'CA$', fallbackRate: 1.4 },
  { code: 'AUD', name: 'Australian Dollar', symbol: 'A$', fallbackRate: 1.54 },
  { code: 'CHF', name: 'Swiss Franc', symbol: 'CHF ', fallbackRate: 0.88, aliases: ['franc', 'francs'] },
  { code: 'CNY', name: 'Chinese Yuan', symbol: 'CN¥', fallbackRate: 7.24, aliases: ['yuan', 'rmb'] },
  { code: 'INR', name: 'Indian Rupee', symbol: '₹', fallbackRate: 84.4, aliases: ['rupee', 'rupees'] },
  { code: 'KRW', name: 'South Korean Won', symbol: '₩', fallbackRate: 1395, aliases: ['won'] },
  { code: 'BRL', name: 'Brazilian Real', symbol: 'R$', fallbackRate: 5.8 },
  { code: 'MXN', name: 'Mexican Peso', symbol: 'MX$', fallbackRate: 20.3 },
  { code: 'SEK', name: 'Swedish Krona', symbol: 'kr', fallbackRate: 10.9, aliases: ['krona'] },
  { code: 'NOK', name: 'Norwegian Krone', symbol: 'NOK ', fallbackRate: 11.0, aliases: ['krone'] },
  { code: 'DKK', name: 'Danish Krone', symbol: 'DKK ', fallbackRate: 6.86 },
  { code: 'PLN', name: 'Polish Zloty', symbol: 'zł', fallbackRate: 4.08, aliases: ['zloty'] },
  { code: 'CZK', name: 'Czech Koruna', symbol: 'Kč', fallbackRate: 23.9 },
  { code: 'HUF', name: 'Hungarian Forint', symbol: 'Ft', fallbackRate: 386 },
  { code: 'TRY', name: 'Turkish Lira', symbol: '₺', fallbackRate: 34.6, aliases: ['lira'] },
  { code: 'AED', name: 'UAE Dirham', symbol: 'AED ', fallbackRate: 3.6725, aliases: ['dirham'] },
  { code: 'SAR', name: 'Saudi Riyal', symbol: 'SAR ', fallbackRate: 3.75 },
  { code: 'SGD', name: 'Singapore Dollar', symbol: 'S$', fallbackRate: 1.34 },
  { code: 'HKD', name: 'Hong Kong Dollar', symbol: 'HK$', fallbackRate: 7.78 },
  { code: 'TWD', name: 'New Taiwan Dollar', symbol: 'NT$', fallbackRate: 32.5 },
  { code: 'THB', name: 'Thai Baht', symbol: '฿', fallbackRate: 34.5, aliases: ['baht'] },
  { code: 'ZAR', name: 'South African Rand', symbol: 'R', fallbackRate: 18.1, aliases: ['rand'] },
  { code: 'NZD', name: 'New Zealand Dollar', symbol: 'NZ$', fallbackRate: 1.69 },
  { code: 'UAH', name: 'Ukrainian Hryvnia', symbol: '₴', fallbackRate: 41.3 },
  { code: 'ARS', name: 'Argentine Peso', symbol: 'ARS ', fallbackRate: 1005 },
  { code: 'COP', name: 'Colombian Peso', symbol: 'COP ', fallbackRate: 4400 },
  { code: 'CLP', name: 'Chilean Peso', symbol: 'CLP ', fallbackRate: 975 },
  { code: 'PHP', name: 'Philippine Peso', symbol: '₱', fallbackRate: 58.9 },
  { code: 'IDR', name: 'Indonesian Rupiah', symbol: 'Rp', fallbackRate: 15900 },
  { code: 'MYR', name: 'Malaysian Ringgit', symbol: 'RM', fallbackRate: 4.46 },
  { code: 'VND', name: 'Vietnamese Dong', symbol: '₫', fallbackRate: 25400 },
  { code: 'EGP', name: 'Egyptian Pound', symbol: 'E£', fallbackRate: 49.6 },
  { code: 'RON', name: 'Romanian Leu', symbol: 'lei', fallbackRate: 4.58 },
  { code: 'BGN', name: 'Bulgarian Lev', symbol: 'лв', fallbackRate: 1.8 },
  { code: 'ISK', name: 'Icelandic Krona', symbol: 'ISK ', fallbackRate: 138 },
  { code: 'BTC', name: 'Bitcoin', symbol: '₿', fallbackRate: 0.0000105, aliases: ['bitcoin', 'sats'] },
  { code: 'ETH', name: 'Ethereum', symbol: 'Ξ', fallbackRate: 0.0003, aliases: ['ether', 'ethereum'] },
];

const CATALOG_MAP = new Map<string, CurrencyCatalogEntry>(
  CURRENCY_CATALOG.map((c) => [c.code, c])
);

export const DEFAULT_CURRENCIES: CurrencyConfig[] = ['USD', 'ILS', 'EUR', 'GBP'].map((code) => {
  const c = CATALOG_MAP.get(code)!;
  return { code: c.code, name: c.name, symbol: c.symbol };
});

export function parseCurrenciesSetting(raw?: string): CurrencyConfig[] {
  if (!raw) return DEFAULT_CURRENCIES;
  try {
    const parsed = JSON.parse(raw);
    if (Array.isArray(parsed) && parsed.length > 0) {
      const cleaned: CurrencyConfig[] = [];
      const seen = new Set<string>();
      for (const item of parsed) {
        if (!item || typeof item.code !== 'string') continue;
        const code = item.code.trim().toUpperCase();
        if (!code || seen.has(code)) continue;
        seen.add(code);
        const cat = CATALOG_MAP.get(code);
        cleaned.push({
          code,
          name: typeof item.name === 'string' && item.name.trim() ? item.name.trim() : (cat?.name ?? code),
          symbol: typeof item.symbol === 'string' && item.symbol.trim() ? item.symbol : (cat?.symbol ?? `${code} `),
          customRate: typeof item.customRate === 'number' && Number.isFinite(item.customRate) && item.customRate > 0 ? item.customRate : undefined,
        });
      }
      if (cleaned.length > 0) return cleaned;
    }
  } catch { }
  return DEFAULT_CURRENCIES;
}

export function getEffectiveRate(
  code: string,
  ctx?: CurrencyContext
): { rate: number; isCustom: boolean; isLive: boolean } | null {
  const upper = code.trim().toUpperCase();
  const userEntry = ctx?.currencies.find((c) => c.code === upper);
  if (userEntry?.customRate && userEntry.customRate > 0) {
    return { rate: userEntry.customRate, isCustom: true, isLive: false };
  }
  const live = ctx?.liveRates?.[upper];
  if (typeof live === 'number' && Number.isFinite(live) && live > 0) {
    return { rate: live, isCustom: false, isLive: true };
  }
  const cat = CATALOG_MAP.get(upper);
  if (cat) {
    return { rate: cat.fallbackRate, isCustom: false, isLive: false };
  }
  return null;
}

export function formatCurrencyAmount(
  amount: number,
  symbol: string,
  code: string
): { display: string; copyValue: string } {
  const abs = Math.abs(amount);
  const isCrypto = code === 'BTC' || code === 'ETH';
  let formatted: string;
  if (abs > 0 && abs < 0.01) {
    formatted = amount.toLocaleString('en-US', { minimumFractionDigits: 4, maximumFractionDigits: isCrypto ? 8 : 6 });
  } else if (isCrypto && abs < 10) {
    formatted = amount.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 6 });
  } else {
    formatted = amount.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }
  const sym = symbol || `${code} `;
  return {
    display: `${sym}${formatted}`,
    copyValue: formatted.replace(/,/g, ''),
  };
}

const LENGTH_TO_M: Record<string, number> = {
  mm: 0.001, millimeter: 0.001, millimeters: 0.001,
  cm: 0.01, centimeter: 0.01, centimeters: 0.01,
  m: 1, meter: 1, meters: 1, metre: 1, metres: 1,
  km: 1000, kilometer: 1000, kilometers: 1000,
  in: 0.0254, inch: 0.0254, inches: 0.0254,
  ft: 0.3048, foot: 0.3048, feet: 0.3048,
  yd: 0.9144, yard: 0.9144, yards: 0.9144,
  mi: 1609.344, mile: 1609.344, miles: 1609.344,
};

const MASS_TO_G: Record<string, number> = {
  mg: 0.001, g: 1, gram: 1, grams: 1,
  kg: 1000, kilogram: 1000, kilograms: 1000,
  oz: 28.349523125, ounce: 28.349523125, ounces: 28.349523125,
  lb: 453.59237, lbs: 453.59237, pound: 453.59237, pounds: 453.59237,
};

const DATA_TO_BYTES: Record<string, number> = {
  b: 1, byte: 1, bytes: 1,
  kb: 1e3, mb: 1e6, gb: 1e9, tb: 1e12,
  kib: 1024, mib: 1024 ** 2, gib: 1024 ** 3, tib: 1024 ** 4,
};

const TIME_TO_SEC: Record<string, number> = {
  ms: 0.001, s: 1, sec: 1, secs: 1, second: 1, seconds: 1,
  min: 60, mins: 60, minute: 60, minutes: 60,
  h: 3600, hr: 3600, hrs: 3600, hour: 3600, hours: 3600,
  d: 86400, day: 86400, days: 86400,
  wk: 604800, week: 604800, weeks: 604800,
};

const CSS_TO_PX: Record<string, number> = {
  px: 1,
  rem: 16,
  em: 16,
  pt: 4 / 3,
};

const TIMEZONES: Record<string, string> = {
  utc: 'UTC',
  gmt: 'UTC',
  london: 'Europe/London',
  uk: 'Europe/London',
  bst: 'Europe/London',
  dublin: 'Europe/Dublin',
  lisbon: 'Europe/Lisbon',
  paris: 'Europe/Paris',
  france: 'Europe/Paris',
  berlin: 'Europe/Berlin',
  germany: 'Europe/Berlin',
  amsterdam: 'Europe/Amsterdam',
  madrid: 'Europe/Madrid',
  rome: 'Europe/Rome',
  zurich: 'Europe/Zurich',
  cet: 'Europe/Berlin',
  cest: 'Europe/Berlin',
  athens: 'Europe/Athens',
  istanbul: 'Europe/Istanbul',
  israel: 'Asia/Jerusalem',
  jerusalem: 'Asia/Jerusalem',
  'tel aviv': 'Asia/Jerusalem',
  telaviv: 'Asia/Jerusalem',
  tlv: 'Asia/Jerusalem',
  ist: 'Asia/Jerusalem',
  dubai: 'Asia/Dubai',
  india: 'Asia/Kolkata',
  mumbai: 'Asia/Kolkata',
  delhi: 'Asia/Kolkata',
  bangalore: 'Asia/Kolkata',
  singapore: 'Asia/Singapore',
  'hong kong': 'Asia/Hong_Kong',
  hk: 'Asia/Hong_Kong',
  tokyo: 'Asia/Tokyo',
  japan: 'Asia/Tokyo',
  jst: 'Asia/Tokyo',
  seoul: 'Asia/Seoul',
  sydney: 'Australia/Sydney',
  melbourne: 'Australia/Melbourne',
  auckland: 'Pacific/Auckland',
  nyc: 'America/New_York',
  'new york': 'America/New_York',
  ny: 'America/New_York',
  boston: 'America/New_York',
  toronto: 'America/Toronto',
  est: 'America/New_York',
  edt: 'America/New_York',
  chicago: 'America/Chicago',
  cst: 'America/Chicago',
  denver: 'America/Denver',
  la: 'America/Los_Angeles',
  'los angeles': 'America/Los_Angeles',
  sf: 'America/Los_Angeles',
  'san francisco': 'America/Los_Angeles',
  seattle: 'America/Los_Angeles',
  pst: 'America/Los_Angeles',
  pdt: 'America/Los_Angeles',
};

export function evaluateCalculator(
  raw: string,
  timeFormat: '12h' | '24h' = '24h',
  currencyCtx?: CurrencyContext
): CalcResult | null {
  const input = raw.trim();
  if (!input || input.length < 2) return null;

  // 1. Hex / Bin / Oct / Decimal base conversions
  const baseMatch = input.match(/^(0x[0-9a-f]+|0b[01]+|0o[0-7]+|\d+)\s+(?:to|in)\s+(hex|bin|binary|oct|octal|dec|decimal)$/i);
  if (baseMatch) {
    const num = parseBaseNum(baseMatch[1]);
    if (num !== null) {
      const target = baseMatch[2].toLowerCase();
      let formatted = '';
      if (target.startsWith('hex')) formatted = '0x' + num.toString(16).toUpperCase();
      else if (target.startsWith('bin')) formatted = '0b' + num.toString(2);
      else if (target.startsWith('oct')) formatted = '0o' + num.toString(8);
      else formatted = num.toString(10);
      return { expression: input, answer: formatted, copyValue: formatted, kind: 'Number Base' };
    }
  }

  // Literal 0x... / 0b... quick decimal inspect
  if (/^(0x[0-9a-f]+|0b[01]+)$/i.test(input)) {
    const num = parseBaseNum(input);
    if (num !== null) {
      return {
        expression: input,
        answer: num.toLocaleString('en-US'),
        copyValue: String(num),
        kind: 'Number Base',
        rightMeta: `Binary: ${num.toString(2)}`,
      };
    }
  }

  // 2. Unix timestamp <-> ISO Date
  if (/^unix\s+\d{10,13}$/i.test(input)) {
    const num = Number(input.split(/\s+/)[1]);
    const ms = num < 1e12 ? num * 1000 : num;
    const d = new Date(ms);
    if (!Number.isNaN(d.getTime())) {
      const iso = d.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'medium' });
      return { expression: input, answer: iso, copyValue: d.toISOString(), kind: 'Date & Time' };
    }
  }

  // 3. Natural-language Time & Timezone conversions + Date math
  const dateMath = tryDateMath(input, timeFormat);
  if (dateMath) return dateMath;

  // 4. Currency conversions ("100 usd to ils", "$100", "250 ils", "50+25 eur in usd")
  const curConv = tryCurrencyConversion(input, currencyCtx);
  if (curConv) return curConv;

  // 5. Unit conversions: "25 km in miles", "72 f to c"
  const convMatch = input.match(/^(-?\d+(?:\.\d+)?)\s*([a-zA-Z°]+)\s+(?:to|in|as)\s+([a-zA-Z°]+)$/i);
  if (convMatch) {
    const val = parseFloat(convMatch[1]);
    const from = convMatch[2].toLowerCase();
    const to = convMatch[3].toLowerCase();
    const conv = convertUnits(val, from, to);
    if (conv) return { expression: input, ...conv };
  }

  // 5. Natural percentages: "20% of 450" or "120 + 15%" or "120 - 15%"
  const pctOf = input.match(/^(-?\d+(?:\.\d+)?)\s*%\s+of\s+(-?\d+(?:\.\d+)?)$/i);
  if (pctOf) {
    const ans = (parseFloat(pctOf[1]) / 100) * parseFloat(pctOf[2]);
    return { expression: input, answer: formatNum(ans), copyValue: String(ans), kind: 'Equation' };
  }
  const pctPlusMinus = input.match(/^(-?\d+(?:\.\d+)?)\s*([+-])\s*(\d+(?:\.\d+)?)\s*%$/);
  if (pctPlusMinus) {
    const base = parseFloat(pctPlusMinus[1]);
    const delta = base * (parseFloat(pctPlusMinus[3]) / 100);
    const ans = pctPlusMinus[2] === '+' ? base + delta : base - delta;
    return { expression: input, answer: formatNum(ans), copyValue: String(ans), kind: 'Equation' };
  }

  // 6. Math expression evaluator (safe recursive-descent parser — no eval)
  if (/[+\-*/^()%]|\b(sqrt|sin|cos|tan|log|ln|abs|round|floor|ceil|pi|e)\b/i.test(input)) {
    const val = evalMathExpression(input);
    if (val !== null && Number.isFinite(val)) {
      const formatted = formatNum(val);
      if (formatted !== input) {
        return { expression: input, answer: formatted, copyValue: String(Number(val.toFixed(10))), kind: 'Equation' };
      }
    }
  }

  return null;
}

function parseBaseNum(s: string): number | null {
  if (/^0x/i.test(s)) return parseInt(s.slice(2), 16);
  if (/^0b/i.test(s)) return parseInt(s.slice(2), 2);
  if (/^0o/i.test(s)) return parseInt(s.slice(2), 8);
  if (/^\d+$/.test(s)) return parseInt(s, 10);
  return null;
}

function resolveTimezone(name: string): string | null {
  const key = name.trim().toLowerCase();
  if (key === 'here' || key === 'local') {
    return Intl.DateTimeFormat().resolvedOptions().timeZone;
  }
  return TIMEZONES[key] ?? null;
}

function getTzOffsetMinutes(date: Date, timeZone: string): number {
  try {
    const parts = new Intl.DateTimeFormat('en-US', {
      timeZone,
      timeZoneName: 'shortOffset',
    }).formatToParts(date);
    const tzPart = parts.find((p) => p.type === 'timeZoneName')?.value ?? 'GMT';
    const m = tzPart.match(/GMT([+-]\d{1,2})(?::?(\d{2}))?/i);
    if (!m) return 0;
    const hrs = parseInt(m[1], 10);
    const mins = m[2] ? parseInt(m[2], 10) : 0;
    return hrs * 60 + (hrs >= 0 ? mins : -mins);
  } catch {
    return 0;
  }
}

function formatPillDate(date: Date, timeZone: string, timeFormat: '12h' | '24h' = '24h'): string {
  try {
    const month = new Intl.DateTimeFormat('en-US', { timeZone, month: 'long' }).format(date);
    const day = new Intl.DateTimeFormat('en-US', { timeZone, day: 'numeric' }).format(date);
    const time = new Intl.DateTimeFormat('en-US', { timeZone, hour: 'numeric', minute: '2-digit', hour12: timeFormat !== '24h' }).format(date);
    const tzParts = new Intl.DateTimeFormat('en-US', { timeZone, timeZoneName: 'shortOffset' }).formatToParts(date);
    const tzLabel = tzParts.find((p) => p.type === 'timeZoneName')?.value ?? '';
    return `${month}, ${day}, ${time}${tzLabel ? `, ${tzLabel}` : ''}`;
  } catch {
    return date.toLocaleString();
  }
}

function tryDateMath(input: string, timeFormat: '12h' | '24h' = '24h'): CalcResult | null {
  const low = input.trim().toLowerCase();
  const localZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const hour12 = timeFormat !== '24h';

  if (low === 'now' || low === 'today' || low === 'time' || low === 'unix now') {
    const d = new Date();
    if (low === 'unix now') {
      const sec = Math.floor(d.getTime() / 1000).toString();
      return { expression: 'Unix Timestamp', answer: sec, copyValue: sec, kind: 'Date & Time' };
    }
    const ans = low === 'today'
      ? d.toLocaleDateString(undefined, { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' })
      : d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' });
    return { expression: input, answer: ans, copyValue: ans, kind: 'Date & Time' };
  }

  // e.g. "12pm here in london", "3:30pm est in tokyo", "14:00 berlin to here"
  const timeConv = input.trim().match(/^(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\s+([a-zA-Z\s]+?)\s+(?:in|to|as)\s+([a-zA-Z\s]+)$/i);
  if (timeConv) {
    let hour = parseInt(timeConv[1], 10);
    const min = timeConv[2] ? parseInt(timeConv[2], 10) : 0;
    const ampm = timeConv[3]?.toLowerCase();
    const fromRaw = timeConv[4].trim();
    const toRaw = timeConv[5].trim();

    if (ampm === 'pm' && hour < 12) hour += 12;
    if (ampm === 'am' && hour === 12) hour = 0;

    if (hour >= 0 && hour <= 23 && min >= 0 && min <= 59) {
      const fromZone = resolveTimezone(fromRaw);
      const toZone = resolveTimezone(toRaw);
      if (fromZone && toZone) {
        const now = new Date();
        // Construct UTC instant corresponding to hour:min today in fromZone
        const approxUtc = new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate(), hour, min, 0));
        const fromOff = getTzOffsetMinutes(approxUtc, fromZone);
        const instant = new Date(approxUtc.getTime() - fromOff * 60000);

        try {
          const answerTime = new Intl.DateTimeFormat('en-US', {
            timeZone: toZone,
            hour: 'numeric',
            minute: '2-digit',
            hour12,
          }).format(instant);

          const connector = input.match(/\s+(in|to|as)\s+/i)?.[1] ?? 'in';
          const timeToken = `${timeConv[1]}${timeConv[2] ? ':' + timeConv[2] : ''}${timeConv[3] ? timeConv[3].toLowerCase() : ''}`;
          return {
            expression: input,
            answer: answerTime,
            copyValue: answerTime,
            kind: 'Date & Time',
            leftSegments: [
              { text: timeToken },
              { text: ` ${fromRaw} ${connector} `, muted: true },
              { text: toRaw },
            ],
            leftMeta: formatPillDate(instant, fromZone, timeFormat),
            rightMeta: formatPillDate(instant, toZone, timeFormat),
          };
        } catch {
          return null;
        }
      }
    }
  }

  // e.g. "now in london" or "time in tokyo"
  const tzMatch = low.match(/^(?:now|time)\s+(?:in\s+)?(.+)$/);
  if (tzMatch) {
    const zone = resolveTimezone(tzMatch[1]);
    if (zone) {
      const now = new Date();
      try {
        const answerTime = new Intl.DateTimeFormat('en-US', {
          timeZone: zone,
          hour: 'numeric',
          minute: '2-digit',
          hour12,
        }).format(now);
        return {
          expression: input,
          answer: answerTime,
          copyValue: answerTime,
          kind: 'Date & Time',
          leftMeta: formatPillDate(now, localZone, timeFormat),
          rightMeta: formatPillDate(now, zone, timeFormat),
        };
      } catch {
        return null;
      }
    }
  }

  const addMatch = low.match(/^today\s*([+-])\s*(\d+)\s*(day|days|week|weeks|month|months|year|years)$/);
  if (addMatch) {
    const sign = addMatch[1] === '+' ? 1 : -1;
    const n = parseInt(addMatch[2], 10) * sign;
    const unit = addMatch[3];
    const d = new Date();
    if (unit.startsWith('day')) d.setDate(d.getDate() + n);
    else if (unit.startsWith('week')) d.setDate(d.getDate() + n * 7);
    else if (unit.startsWith('month')) d.setMonth(d.getMonth() + n);
    else if (unit.startsWith('year')) d.setFullYear(d.getFullYear() + n);
    const ans = d.toLocaleDateString(undefined, { weekday: 'short', year: 'numeric', month: 'short', day: 'numeric' });
    return { expression: input, answer: ans, copyValue: d.toISOString().slice(0, 10), kind: 'Date & Time' };
  }

  const relMatch =
    low.match(/^(\d+)\s+(day|days|week|weeks|month|months|year|years)\s+(ago|from now)$/) ||
    low.match(/^in\s+(\d+)\s+(day|days|week|weeks|month|months|year|years)$/);
  if (relMatch) {
    const sign = relMatch[3] === 'ago' ? -1 : 1;
    const n = parseInt(relMatch[1], 10) * sign;
    const unit = relMatch[2];
    const d = new Date();
    if (unit.startsWith('day')) d.setDate(d.getDate() + n);
    else if (unit.startsWith('week')) d.setDate(d.getDate() + n * 7);
    else if (unit.startsWith('month')) d.setMonth(d.getMonth() + n);
    else if (unit.startsWith('year')) d.setFullYear(d.getFullYear() + n);
    const ans = d.toLocaleDateString(undefined, { weekday: 'short', year: 'numeric', month: 'short', day: 'numeric' });
    return { expression: input, answer: ans, copyValue: d.toISOString().slice(0, 10), kind: 'Date & Time' };
  }

  const untilMatch = input.match(/^days\s+(?:until|to|since)\s+(.+)$/i);
  if (untilMatch) {
    const label = untilMatch[1].trim().toLowerCase();
    const now = new Date();
    now.setHours(0, 0, 0, 0);
    let target: Date | null = null;
    if (label === 'christmas' || label === 'xmas') {
      target = new Date(now.getFullYear(), 11, 25);
      if (target < now) target = new Date(now.getFullYear() + 1, 11, 25);
    } else if (label === 'new year' || label === 'new years') {
      target = new Date(now.getFullYear() + 1, 0, 1);
    } else if (label === 'halloween') {
      target = new Date(now.getFullYear(), 9, 31);
      if (target < now) target = new Date(now.getFullYear() + 1, 9, 31);
    } else {
      const parsed = new Date(untilMatch[1]);
      if (!Number.isNaN(parsed.getTime())) target = parsed;
    }
    if (target) {
      target.setHours(0, 0, 0, 0);
      const diff = Math.round((target.getTime() - now.getTime()) / 86400000);
      const ans = `${Math.abs(diff)} days`;
      return { expression: input, answer: ans, copyValue: String(Math.abs(diff)), kind: 'Date & Time' };
    }
  }

  return null;
}

function convertUnits(val: number, fromRaw: string, toRaw: string): Omit<CalcResult, 'expression'> | null {
  const from = fromRaw.replace('°', '');
  const to = toRaw.replace('°', '');

  // Temperature
  if ((from === 'c' || from === 'f' || from === 'k') && (to === 'c' || to === 'f' || to === 'k')) {
    let c = val;
    if (from === 'f') c = (val - 32) * (5 / 9);
    else if (from === 'k') c = val - 273.15;

    let out = c;
    if (to === 'f') out = c * (9 / 5) + 32;
    else if (to === 'k') out = c + 273.15;

    const unitLabel = to === 'k' ? 'K' : `°${to.toUpperCase()}`;
    const ans = `${formatNum(out)} ${unitLabel}`;
    return { answer: ans, copyValue: formatNum(out), kind: 'Unit Conversion' };
  }

  // Length
  if (LENGTH_TO_M[from] && LENGTH_TO_M[to]) {
    const out = (val * LENGTH_TO_M[from]) / LENGTH_TO_M[to];
    return { answer: `${formatNum(out)} ${to}`, copyValue: formatNum(out), kind: 'Unit Conversion' };
  }

  // Mass
  if (MASS_TO_G[from] && MASS_TO_G[to]) {
    const out = (val * MASS_TO_G[from]) / MASS_TO_G[to];
    return { answer: `${formatNum(out)} ${to}`, copyValue: formatNum(out), kind: 'Unit Conversion' };
  }

  // Data
  if (DATA_TO_BYTES[from] && DATA_TO_BYTES[to]) {
    const out = (val * DATA_TO_BYTES[from]) / DATA_TO_BYTES[to];
    return { answer: `${formatNum(out)} ${to.toUpperCase()}`, copyValue: formatNum(out), kind: 'Unit Conversion' };
  }

  // Time
  if (TIME_TO_SEC[from] && TIME_TO_SEC[to]) {
    const out = (val * TIME_TO_SEC[from]) / TIME_TO_SEC[to];
    return { answer: `${formatNum(out)} ${to}`, copyValue: formatNum(out), kind: 'Unit Conversion' };
  }

  // CSS Units (base 16px = 1rem)
  if (CSS_TO_PX[from] && CSS_TO_PX[to]) {
    const out = (val * CSS_TO_PX[from]) / CSS_TO_PX[to];
    return { answer: `${formatNum(out)} ${to}`, copyValue: formatNum(out), kind: 'Unit Conversion', rightMeta: 'Base 16px = 1rem' };
  }

  return null;
}

function resolveCurrencyToken(rawToken: string, ctx?: CurrencyContext): CurrencyConfig | null {
  const tok = rawToken.trim();
  if (!tok) return null;
  const low = tok.toLowerCase();
  if (low === 'in' || low === 'to' || low === 'as') return null;

  const symbolMap: Record<string, string> = {
    $: 'USD',
    '€': 'EUR',
    '£': 'GBP',
    '₪': 'ILS',
    '¥': 'JPY',
    '₹': 'INR',
    '₿': 'BTC',
    '₩': 'KRW',
    '₺': 'TRY',
    '₴': 'UAH',
    '₫': 'VND',
    '₱': 'PHP',
    '฿': 'THB',
    'zł': 'PLN',
    kr: 'SEK',
  };

  let code: string | null = symbolMap[tok] ?? symbolMap[low] ?? null;

  if (!code && ctx?.currencies) {
    const bySym = ctx.currencies.find((c) => c.symbol.trim().toLowerCase() === low);
    if (bySym) code = bySym.code;
  }

  const upper = tok.toUpperCase();
  if (!code) {
    if (ctx?.currencies.some((c) => c.code === upper)) code = upper;
    else if (CATALOG_MAP.has(upper)) code = upper;
    else if (ctx?.liveRates && upper in ctx.liveRates) code = upper;
  }

  if (!code) {
    for (const c of CURRENCY_CATALOG) {
      if (c.aliases?.includes(low)) {
        code = c.code;
        break;
      }
    }
  }

  if (!code) return null;
  const rateInfo = getEffectiveRate(code, ctx);
  if (!rateInfo) return null;

  const userEntry = ctx?.currencies.find((c) => c.code === code);
  const cat = CATALOG_MAP.get(code);
  return {
    code,
    name: userEntry?.name ?? cat?.name ?? code,
    symbol: userEntry?.symbol ?? cat?.symbol ?? `${code} `,
    customRate: userEntry?.customRate,
  };
}

function parseCurrencyAmount(rawNum: string): number | null {
  const cleaned = rawNum.replace(/,/g, '').trim();
  if (!cleaned) return null;
  if (/^-?\d+(?:\.\d+)?$/.test(cleaned)) {
    const n = parseFloat(cleaned);
    return Number.isFinite(n) ? n : null;
  }
  const evaluated = evalMathExpression(cleaned);
  return evaluated !== null && Number.isFinite(evaluated) ? evaluated : null;
}

function tryCurrencyConversion(input: string, ctx?: CurrencyContext): CalcResult | null {
  const activeCurrencies = ctx?.currencies?.length ? ctx.currencies : DEFAULT_CURRENCIES;
  const curSymbols = '$€£₪¥₹₿₩₺₴₫₱฿';

  let amountRaw = '';
  let fromTok = '';
  let toTok = '';

  // 1. Explicit pair with connector or space:
  // "100 usd to ils", "$100 in eur", "100$ -> ils", "50+25 eur ils", "€ 50 to gbp"
  const pairRegex = new RegExp(
    `^(?:([${curSymbols}])\\s*([\\d,.+\\-*/()\\s]+?)|([\\d,.+\\-*/()\\s]+?)\\s*([${curSymbols}]|[a-zA-Z]{2,12}))\\s*(?:(?:to|in|as|->|=>|=)\\s+|\\s+)([${curSymbols}]|[a-zA-Z]{2,12})$`,
    'i'
  );
  const pairMatch = input.match(pairRegex);
  if (pairMatch) {
    if (pairMatch[1]) {
      fromTok = pairMatch[1];
      amountRaw = pairMatch[2];
    } else {
      amountRaw = pairMatch[3];
      fromTok = pairMatch[4];
    }
    toTok = pairMatch[5];
  } else {
    // 2. Single currency shorthand: "$100", "100$", "€50", "100 usd", "250 nis", "usd 100"
    const prefixSymMatch = input.match(new RegExp(`^([${curSymbols}])\\s*([\\d,.+\\-*/()\\s]+)$`));
    if (prefixSymMatch) {
      fromTok = prefixSymMatch[1];
      amountRaw = prefixSymMatch[2];
    } else {
      const suffixMatch = input.match(new RegExp(`^([\\d,.+\\-*/()\\s]+?)\\s*([${curSymbols}]|[a-zA-Z]{2,12})$`, 'i'));
      if (suffixMatch) {
        amountRaw = suffixMatch[1];
        fromTok = suffixMatch[2];
      } else {
        const prefixWordMatch = input.match(/^([a-zA-Z]{2,12})\s+([\d,.+\-*/()\s]+)$/i);
        if (prefixWordMatch) {
          fromTok = prefixWordMatch[1];
          amountRaw = prefixWordMatch[2];
        }
      }
    }
  }

  if (!amountRaw || !fromTok) return null;

  const amount = parseCurrencyAmount(amountRaw);
  if (amount === null) return null;

  const fromCur = resolveCurrencyToken(fromTok, ctx);
  if (!fromCur) return null;

  let toCur: CurrencyConfig | null = null;
  if (toTok) {
    toCur = resolveCurrencyToken(toTok, ctx);
    if (!toCur) return null;
  } else {
    const preferredCode = ctx?.defaultTarget?.trim().toUpperCase();
    const preferred =
      preferredCode && preferredCode !== fromCur.code
        ? resolveCurrencyToken(preferredCode, ctx)
        : null;
    toCur =
      preferred ??
      activeCurrencies.find((c) => c.code !== fromCur.code) ??
      resolveCurrencyToken(fromCur.code === 'USD' ? 'ILS' : 'USD', ctx);
    if (!toCur) return null;
  }

  const fromRate = getEffectiveRate(fromCur.code, ctx);
  const toRate = getEffectiveRate(toCur.code, ctx);
  if (!fromRate || !toRate) return null;

  const converted = (amount / fromRate.rate) * toRate.rate;
  const fromFormatted = formatCurrencyAmount(amount, fromCur.symbol, fromCur.code);
  const toFormatted = formatCurrencyAmount(converted, toCur.symbol, toCur.code);

  const alternatives: { code: string; label: string; copyValue: string }[] = [];
  for (const alt of activeCurrencies) {
    if (alt.code === fromCur.code || alt.code === toCur.code) continue;
    const altRate = getEffectiveRate(alt.code, ctx);
    if (!altRate) continue;
    const altVal = (amount / fromRate.rate) * altRate.rate;
    const altFmt = formatCurrencyAmount(altVal, alt.symbol, alt.code);
    alternatives.push({
      code: alt.code,
      label: altFmt.display,
      copyValue: altFmt.copyValue,
    });
  }

  const rateSourceLabel =
    fromRate.isCustom || toRate.isCustom
      ? 'Custom rate'
      : ctx?.ratesSource === 'live'
        ? 'Live rate'
        : ctx?.ratesSource === 'cached'
          ? 'Cached rate'
          : 'Offline rate';

  return {
    expression: fromFormatted.display,
    answer: toFormatted.display,
    copyValue: toFormatted.copyValue,
    kind: 'Currency',
    leftMeta: `${fromCur.code} · ${fromCur.name}`,
    rightMeta: `${toCur.code} · ${rateSourceLabel}`,
    alternatives,
  };
}

function formatNum(n: number): string {
  if (Number.isInteger(n) && Math.abs(n) < 1e15) return n.toLocaleString('en-US');
  const rounded = Number(n.toFixed(6));
  return rounded.toLocaleString('en-US', { maximumFractionDigits: 6 });
}

// Safe recursive-descent math parser
function evalMathExpression(expr: string): number | null {
  const tokens: string[] = [];
  const re = /\s*(\d+(?:\.\d+)?|[a-zA-Z]+|\*\*|[+\-*/%^()])\s*/g;
  let m: RegExpExecArray | null;
  let consumed = 0;
  while ((m = re.exec(expr)) !== null) {
    if (m.index !== consumed) return null;
    consumed = re.lastIndex;
    tokens.push(m[1]);
  }
  if (consumed !== expr.length || tokens.length === 0) return null;

  let pos = 0;
  const peek = () => tokens[pos];
  const next = () => tokens[pos++];

  function parseExpr(): number {
    let left = parseTerm();
    while (peek() === '+' || peek() === '-') {
      const op = next();
      const right = parseTerm();
      left = op === '+' ? left + right : left - right;
    }
    return left;
  }

  function parseTerm(): number {
    let left = parsePower();
    while (peek() === '*' || peek() === '/' || peek() === '%') {
      const op = next();
      const right = parsePower();
      if (op === '*') left *= right;
      else if (op === '/') left /= right;
      else left %= right;
    }
    return left;
  }

  function parsePower(): number {
    const left = parseUnary();
    if (peek() === '^' || peek() === '**') {
      next();
      return Math.pow(left, parsePower());
    }
    return left;
  }

  function parseUnary(): number {
    if (peek() === '-') { next(); return -parseUnary(); }
    if (peek() === '+') { next(); return parseUnary(); }
    return parsePrimary();
  }

  function parsePrimary(): number {
    const t = peek();
    if (!t) throw new Error('Unexpected end');
    if (t === '(') {
      next();
      const v = parseExpr();
      if (next() !== ')') throw new Error('Expected )');
      return v;
    }
    if (/^\d/.test(t)) {
      next();
      return parseFloat(t);
    }
    const fn = t.toLowerCase();
    next();
    if (fn === 'pi') return Math.PI;
    if (fn === 'e') return Math.E;
    if (peek() !== '(') throw new Error('Expected (');
    next();
    const arg = parseExpr();
    if (next() !== ')') throw new Error('Expected )');
    switch (fn) {
      case 'sqrt': return Math.sqrt(arg);
      case 'sin': return Math.sin(arg);
      case 'cos': return Math.cos(arg);
      case 'tan': return Math.tan(arg);
      case 'log': return Math.log10(arg);
      case 'ln': return Math.log(arg);
      case 'abs': return Math.abs(arg);
      case 'round': return Math.round(arg);
      case 'floor': return Math.floor(arg);
      case 'ceil': return Math.ceil(arg);
      default: throw new Error('Unknown fn');
    }
  }

  try {
    const res = parseExpr();
    return pos === tokens.length ? res : null;
  } catch {
    return null;
  }
}
