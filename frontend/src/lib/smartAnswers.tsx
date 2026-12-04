// Root-search "smart answers": instant local answers (weather, time in a city, date math) and an
// "Ask Claude Code / Codex / Gemini CLI" row that runs the CLI headless on the host and shows the
// answer inline. Kept out of LauncherApp so that file only needs a few hooks.
import React, { useCallback, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { Bot, Copy, Gem, LoaderCircle, RefreshCw, Sparkles, SquareTerminal, X } from 'lucide-react';
import { callBridge } from './bridge';
import type { CalcResult } from './calculator';
import type { ActionItem } from '../components/ActionPanel';
import { installTool } from './requiredTools';
import { useInstalledAiClis, type AiCliInfo } from './devLaunch';
import {
  buildAiPrompt, cityCandidates, describeWeatherCode, isQuestionLike, normalizeCalcQuery, parseDaysUntil,
  parseIntentReply, parseTimeQuery, parseTodayQuery, parseWeatherQuery, queryLang, wordCount,
  type LocalAnswer, type SmartIntent, type SmartLang,
} from './smartParse';
import '../styles/smartAnswers.css';

export { normalizeCalcQuery } from './smartParse';

/** Shape-compatible with LauncherApp's RootRow. */
export interface SmartRow {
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

export const SMART_SECTION = 'Answer';
const LAST_CITY_KEY = 'nstart77.smart.lastWeatherCity';
const DEBOUNCE_MS = 350;

/**
 * Calculator with natural-language / Hebrew fallback: tries the raw query first, then the
 * normalized form ("100 דולר לשקל" -> "100 usd to ils", "מה השעה בניו יורק" -> "time in new york").
 */
export function evaluateSmartCalc(query: string, evalCalc: (s: string) => CalcResult | null): CalcResult | null {
  const direct = evalCalc(query);
  if (direct) return direct;
  const norm = normalizeCalcQuery(query);
  if (norm) {
    const r = evalCalc(norm);
    if (r) return r;
  }
  const t = parseTimeQuery(query);
  if (t?.calcRewrite) return evalCalc(t.calcRewrite);
  return null;
}

// ---------------------------------------------------------------------------
// CLI selection
// ---------------------------------------------------------------------------

const CLI_ORDER = ['claude', 'codex', 'gemini'] as const;
const CLI_NAMES: Record<string, string> = { claude: 'Claude Code', codex: 'Codex', gemini: 'Gemini CLI' };
const CLI_TOOL: Record<string, 'claude-code' | 'codex' | 'gemini-cli'> = { claude: 'claude-code', codex: 'codex', gemini: 'gemini-cli' };

function cliIcon(id: string, size = 14): React.ReactNode {
  if (id === 'codex') return <Bot size={size} style={{ color: '#10A37F' }} />;
  if (id === 'gemini') return <Gem size={size} style={{ color: '#4285F4' }} />;
  return <Sparkles size={size} style={{ color: '#D97757' }} />;
}

/** Preferred CLI: the `smartCli` setting when installed, else the first installed of claude, codex, gemini. */
export function pickSmartCli(clis: AiCliInfo[], preferred?: string): { id: string; installed: boolean } {
  const installed = (id: string) => clis.some((c) => c.id === id && c.installed);
  if (preferred && CLI_NAMES[preferred] && installed(preferred)) return { id: preferred, installed: true };
  for (const id of CLI_ORDER) if (installed(id)) return { id, installed: true };
  return { id: preferred && CLI_NAMES[preferred] ? preferred : 'claude', installed: false };
}

// ---------------------------------------------------------------------------
// AI ask store (module-level so the answer survives re-renders)
// ---------------------------------------------------------------------------

interface AskState {
  query: string;
  cli: string;
  requestId: string;
  status: 'loading' | 'done' | 'error';
  answer?: string;
  error?: string;
  intent?: SmartIntent | null;
  startedAt: number;
}

let askState: AskState | null = null;
const askListeners = new Set<() => void>();
function setAsk(next: AskState | null) {
  askState = next;
  for (const l of askListeners) l();
}
function subscribeAsk(cb: () => void) {
  askListeners.add(cb);
  return () => askListeners.delete(cb);
}
function useAskState(): AskState | null {
  return useSyncExternalStore(subscribeAsk, () => askState);
}

let reqSeq = 0;

export function cancelSmartAsk() {
  const s = askState;
  if (s?.status === 'loading') {
    callBridge('smart.cancel', { requestId: s.requestId }).catch(() => {});
    setAsk(null);
  }
}

async function startAsk(query: string, cli: string) {
  cancelSmartAsk();
  const requestId = `smart_${Date.now()}_${++reqSeq}`;
  setAsk({ query, cli, requestId, status: 'loading', startedAt: Date.now() });
  let res: { ok: boolean; answer?: string; message?: string; cancelled?: boolean } | null = null;
  try {
    res = await callBridge('smart.ask', { cli, prompt: buildAiPrompt(query), requestId, timeoutSeconds: 60 });
  } catch (err) {
    res = { ok: false, message: err instanceof Error ? err.message : 'Request failed' };
  }
  if (askState?.requestId !== requestId) return; // superseded or cancelled
  if (res?.ok && res.answer) {
    setAsk({ ...askState, status: 'done', answer: res.answer, intent: parseIntentReply(res.answer) });
  } else if (res?.cancelled) {
    setAsk(null);
  } else {
    setAsk({ ...askState, status: 'error', error: res?.message || 'No answer' });
  }
}

// ---------------------------------------------------------------------------
// Weather / geocode fetching (debounced, cached host-side for 10 minutes)
// ---------------------------------------------------------------------------

export interface WeatherDay { date: string; code: number; max: number | null; min: number | null; precipitation: number | null }
export interface WeatherResponse {
  ok: boolean;
  message?: string;
  city?: string;
  country?: string;
  admin1?: string;
  timezone?: string;
  current?: { temperature: number | null; feelsLike: number | null; humidity: number | null; windSpeed: number | null; code: number; isDay: boolean } | null;
  daily?: WeatherDay[];
}
interface GeoResponse { ok: boolean; name?: string; country?: string; timezone?: string; message?: string }

type Fetched<T> = { key: string; status: 'loading' | 'done'; data?: T };

/** Debounced async lookup keyed by `key` (null = nothing to fetch). */
function useDebouncedFetch<T>(key: string | null, fetcher: () => Promise<T>): Fetched<T> | null {
  const [state, setState] = useState<Fetched<T> | null>(null);
  useEffect(() => {
    if (!key) {
      setState(null);
      return;
    }
    let alive = true;
    setState((prev) => (prev?.key === key && prev.status === 'done' ? prev : { key, status: 'loading' }));
    const t = window.setTimeout(() => {
      fetcher()
        .then((data) => { if (alive) setState({ key, status: 'done', data }); })
        .catch(() => { if (alive) setState({ key, status: 'done' }); });
    }, DEBOUNCE_MS);
    return () => {
      alive = false;
      window.clearTimeout(t);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  return state && state.key === key ? state : null;
}

function round(n: number | null | undefined): string {
  return n === null || n === undefined || !Number.isFinite(n) ? '–' : String(Math.round(n));
}

function dayLabel(date: string, offset: number, lang: SmartLang): string {
  if (offset === 0) return lang === 'he' ? 'היום' : 'Today';
  if (offset === 1) return lang === 'he' ? 'מחר' : 'Tomorrow';
  const d = new Date(`${date}T12:00:00`);
  return d.toLocaleDateString(lang === 'he' ? 'he-IL' : 'en-US', { weekday: 'long' });
}

function weatherBadge(emoji: string) {
  return <span className="ray-cmd-badge smart-emoji-badge">{emoji}</span>;
}

function buildWeatherRow(
  w: WeatherResponse,
  day: number,
  lang: SmartLang,
  showToast: (m: string) => void,
  saveCity: (city: string) => void,
): SmartRow | null {
  if (!w.ok || !w.city) return null;
  const he = lang === 'he';
  const place = [w.city, w.country].filter(Boolean).join(', ');
  const d = w.daily?.[Math.min(day, (w.daily?.length ?? 1) - 1)];
  let title: string;
  let subtitle: string;
  let emoji: string;
  if (day === 0 && w.current) {
    const desc = describeWeatherCode(w.current.code, lang, w.current.isDay);
    emoji = desc.emoji;
    title = `${round(w.current.temperature)}° ${desc.text} · ${place}`;
    const parts = he
      ? [`מקס׳ ${round(d?.max)}°`, `מינ׳ ${round(d?.min)}°`, `מרגיש כמו ${round(w.current.feelsLike)}°`, `לחות ${round(w.current.humidity)}%`]
      : [`H ${round(d?.max)}°`, `L ${round(d?.min)}°`, `Feels ${round(w.current.feelsLike)}°`, `Humidity ${round(w.current.humidity)}%`];
    if (d?.precipitation !== null && d?.precipitation !== undefined) parts.push(he ? `סיכוי לגשם ${round(d.precipitation)}%` : `Rain ${round(d.precipitation)}%`);
    subtitle = parts.join(' · ');
  } else if (d) {
    const desc = describeWeatherCode(d.code, lang);
    emoji = desc.emoji;
    title = `${dayLabel(d.date, day, lang)}: ${round(d.max)}° / ${round(d.min)}° ${desc.text} · ${place}`;
    subtitle = he
      ? `מקס׳ ${round(d.max)}° · מינ׳ ${round(d.min)}° · סיכוי לגשם ${round(d.precipitation)}%`
      : `High ${round(d.max)}° · Low ${round(d.min)}° · Rain ${round(d.precipitation)}%`;
  } else {
    return null;
  }
  const copyText = `${emoji} ${title} — ${subtitle}`;
  const week = (w.daily ?? []).map((x, i) => {
    const desc = describeWeatherCode(x.code, lang);
    return `${dayLabel(x.date, i, lang)}: ${desc.emoji} ${round(x.max)}°/${round(x.min)}° ${desc.text}`;
  }).join('\n');
  return {
    id: 'smart:weather',
    title: `${emoji} ${title}`,
    subtitle,
    section: SMART_SECTION,
    tag: he ? 'מזג אוויר' : 'Weather',
    score: 5000,
    icon: weatherBadge(emoji),
    primaryLabel: 'Copy Weather',
    onExecute: async () => {
      await callBridge('clipboard.copyText', { text: copyText });
      showToast(he ? 'הועתק' : 'Copied weather');
    },
    extraActions: [
      {
        id: 'smart-weather-week',
        title: 'Copy 7-Day Forecast',
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `${place}\n${week}` });
          showToast('Copied 7-day forecast');
        },
      },
      {
        id: 'smart-weather-browser',
        title: 'Open Forecast in Browser',
        shortcut: ['Ctrl', 'O'],
        onSelect: () => callBridge('quicklinks.open', { url: `https://www.google.com/search?q=${encodeURIComponent(`${he ? 'מזג אוויר' : 'weather'} ${w.city}`)}` }),
      },
      {
        id: 'smart-weather-default',
        title: `Set ${w.city} as Default Weather City`,
        onSelect: () => {
          saveCity(w.city!);
          showToast(`Default weather city: ${w.city}`);
        },
      },
    ],
  };
}

function localAnswerRow(a: LocalAnswer, showToast: (m: string) => void): SmartRow {
  return {
    id: `smart:${a.kind}`,
    title: a.title,
    subtitle: a.subtitle,
    section: SMART_SECTION,
    tag: a.lang === 'he' ? 'תשובה' : 'Answer',
    score: 5000,
    icon: weatherBadge(a.kind === 'date' ? '📅' : '🕐'),
    primaryLabel: 'Copy Answer',
    onExecute: async () => {
      await callBridge('clipboard.copyText', { text: a.copyValue });
      showToast(`Copied ${a.copyValue}`);
    },
    extraActions: [
      {
        id: 'smart-copy-full',
        title: 'Copy Full Answer',
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `${a.title} — ${a.subtitle}` });
          showToast('Copied');
        },
      },
    ],
  };
}

function cityTimeRow(g: GeoResponse, lang: SmartLang, timeFormat: string, showToast: (m: string) => void): SmartRow | null {
  if (!g.ok || !g.timezone) return null;
  const now = new Date();
  const loc = lang === 'he' ? 'he-IL' : 'en-US';
  let time = '';
  let date = '';
  try {
    time = new Intl.DateTimeFormat(loc, { timeZone: g.timezone, hour: 'numeric', minute: '2-digit', hour12: timeFormat === '12h' }).format(now);
    date = new Intl.DateTimeFormat(loc, { timeZone: g.timezone, weekday: 'long', month: 'long', day: 'numeric' }).format(now);
  } catch {
    return null;
  }
  const place = [g.name, g.country].filter(Boolean).join(', ');
  const title = lang === 'he' ? `השעה ב${g.name}: ${time}` : `${time} in ${place}`;
  return localAnswerRow({ kind: 'time', title, subtitle: `${date} · ${g.timezone}`, copyValue: time, lang }, showToast);
}

// ---------------------------------------------------------------------------
// The hook
// ---------------------------------------------------------------------------

export interface SmartAnswersResult {
  /** Rows for the top "Answer" section (render before every other section). */
  topRows: SmartRow[];
  /** Low-priority rows to append at the end (inside the `Use "q" with...` fallback group). */
  bottomRows: SmartRow[];
  /** Inline AI answer panel (null when there is nothing to show). */
  panel: React.ReactNode;
}

export function useSmartAnswers(opts: {
  query: string;
  settings: Record<string, string>;
  /** The calculator card is already showing an answer. */
  calcActive: boolean;
  /** Other root rows, to tell whether the query matched apps/commands. */
  baseRows: { id: string }[];
  evalCalc: (s: string) => CalcResult | null;
  showToast: (m: string) => void;
}): SmartAnswersResult {
  const { settings, calcActive, baseRows, evalCalc, showToast } = opts;
  const q = opts.query.trim();
  const lang = queryLang(q);
  const enabled = settings.smartAnswers !== 'false';
  const ask = useAskState();
  const clis = useInstalledAiClis();
  // Until detection has loaded, assume the CLI is there (the host reports "not installed" on Enter).
  const cli = clis.length ? pickSmartCli(clis, settings.smartCli) : { id: settings.smartCli || 'claude', installed: true };
  const cliName = CLI_NAMES[cli.id] ?? cli.id;

  const [lastCity, setLastCity] = useState<string>(() => {
    try { return localStorage.getItem(LAST_CITY_KEY) ?? ''; } catch { return ''; }
  });
  const rememberCity = useCallback((c: string) => {
    setLastCity(c);
    try { localStorage.setItem(LAST_CITY_KEY, c); } catch { }
  }, []);
  const saveDefaultCity = useCallback((c: string) => {
    callBridge('settings.set', { key: 'weatherCity', value: c }).catch(() => {});
  }, []);

  // The AI answer that belongs to this exact query (if any)
  const askForQuery = ask && ask.query === q ? ask : null;
  const aiIntent = askForQuery?.status === 'done' ? askForQuery.intent ?? null : null;

  // Cancel an in-flight ask when the user changes the query.
  useEffect(() => {
    if (askState && askState.status === 'loading' && askState.query !== q) cancelSmartAsk();
  }, [q]);

  // ---- local parse ----
  const parsed = useMemo(() => {
    if (!enabled || !q || calcActive) return null;
    const today = parseTodayQuery(q);
    if (today) return { kind: 'local' as const, answer: today };
    const days = parseDaysUntil(q);
    if (days) return { kind: 'local' as const, answer: days };
    const wx = parseWeatherQuery(q);
    if (wx) return { kind: 'weather' as const, candidates: wx.candidates, day: wx.day, lang: wx.lang };
    const t = parseTimeQuery(q);
    if (t && t.candidates.length) return { kind: 'time' as const, candidates: t.candidates, lang };
    return null;
  }, [enabled, q, calcActive, lang]);

  // AI intents feed the same local renderers.
  const effective = useMemo(() => {
    if (parsed) return parsed;
    if (!aiIntent) return null;
    if (aiIntent.intent === 'weather') {
      return { kind: 'weather' as const, candidates: aiIntent.city ? cityCandidates(aiIntent.city) : [], day: aiIntent.day ?? 0, lang };
    }
    if (aiIntent.intent === 'time') return { kind: 'time' as const, candidates: cityCandidates(aiIntent.city), lang };
    const expr = aiIntent.intent === 'currency'
      ? `${aiIntent.amount} ${aiIntent.from} to ${aiIntent.to}`
      : `${aiIntent.value} ${aiIntent.from} to ${aiIntent.to}`;
    return { kind: 'calc' as const, expr };
  }, [parsed, aiIntent, lang]);

  const weatherCandidates = effective?.kind === 'weather'
    ? (effective.candidates.length ? effective.candidates : [settings.weatherCity || lastCity].filter(Boolean))
    : [];
  const weatherLang = effective?.kind === 'weather' ? effective.lang : 'en';
  const weatherKey = weatherCandidates.length ? `${weatherLang}|${weatherCandidates.join('|')}` : null;
  const weather = useDebouncedFetch<WeatherResponse>(weatherKey, () =>
    callBridge<WeatherResponse>('smart.weather', { names: weatherCandidates, lang: weatherLang }));

  useEffect(() => {
    // Remember an explicitly named city as the fallback for a bare "weather".
    if (weather?.status === 'done' && weather.data?.ok && weather.data.city && effective?.kind === 'weather' && effective.candidates.length) {
      if (weather.data.city !== lastCity) rememberCity(weather.data.city);
    }
  }, [weather, effective, lastCity, rememberCity]);

  const timeCandidates = effective?.kind === 'time' ? effective.candidates : [];
  const geoKey = timeCandidates.length ? `${lang}|${timeCandidates.join('|')}` : null;
  const geo = useDebouncedFetch<GeoResponse>(geoKey, () =>
    callBridge<GeoResponse>('smart.geocode', { names: timeCandidates, lang }));

  return useMemo<SmartAnswersResult>(() => {
    const topRows: SmartRow[] = [];
    const bottomRows: SmartRow[] = [];
    if (!enabled || !q) return { topRows, bottomRows, panel: null };

    // ---- local answers ----
    let hasLocal = calcActive;
    if (effective?.kind === 'local') {
      topRows.push(localAnswerRow(effective.answer, showToast));
      hasLocal = true;
    } else if (effective?.kind === 'weather') {
      if (!weatherKey) {
        topRows.push({
          id: 'smart:weather-city',
          title: lang === 'he' ? 'מזג אוויר: הקלד שם עיר, למשל "מזג אוויר תל אביב"' : 'Weather: add a city, e.g. "weather Tel Aviv"',
          subtitle: 'Or set a default city in Settings › Calculator › Smart Answers',
          section: SMART_SECTION,
          tag: 'Weather',
          score: 5000,
          icon: weatherBadge('🌤️'),
          primaryLabel: 'Open Settings',
          onExecute: () => {
            callBridge('window.hide');
            callBridge('window.openSettings', { tab: 'calculator' });
          },
        });
        hasLocal = true;
      } else if (!weather || weather.status === 'loading') {
        topRows.push({
          id: 'smart:weather',
          title: lang === 'he' ? `טוען מזג אוויר: ${weatherCandidates[0]}…` : `Loading weather for ${weatherCandidates[0]}…`,
          subtitle: 'Open-Meteo',
          section: SMART_SECTION,
          tag: 'Weather',
          score: 5000,
          icon: weatherBadge('🌤️'),
          primaryLabel: 'Copy Weather',
          onExecute: () => {},
        });
        hasLocal = true;
      } else if (weather.data) {
        const row = buildWeatherRow(weather.data, effective.day, effective.lang, showToast, saveDefaultCity);
        if (row) {
          topRows.push(row);
          hasLocal = true;
        } else if (!parsed || parsed.kind !== 'weather' || effective.candidates.length) {
          topRows.push({
            id: 'smart:weather',
            title: lang === 'he' ? `לא נמצאה העיר "${weatherCandidates[0]}"` : `Couldn't find weather for "${weatherCandidates[0]}"`,
            subtitle: weather.data.message || 'Open-Meteo',
            section: SMART_SECTION,
            tag: 'Weather',
            score: 5000,
            icon: weatherBadge('🌤️'),
            primaryLabel: 'Search Google',
            onExecute: () => callBridge('quicklinks.open', { url: `https://www.google.com/search?q=${encodeURIComponent(q)}` }),
          });
        }
      }
    } else if (effective?.kind === 'time' && geo?.status === 'done' && geo.data) {
      const row = cityTimeRow(geo.data, lang, settings.timeFormat ?? '24h', showToast);
      if (row) {
        topRows.push(row);
        hasLocal = true;
      }
    } else if (effective?.kind === 'calc') {
      const r = evalCalc(effective.expr);
      if (r) {
        topRows.push(localAnswerRow({ kind: 'date', title: `${r.expression} = ${r.answer}`, subtitle: r.rightMeta || r.kind, copyValue: r.copyValue, lang }, showToast));
        topRows[topRows.length - 1].icon = weatherBadge('🧮');
        hasLocal = true;
      }
    }

    // ---- AI row ----
    const intentHandled = Boolean(aiIntent && hasLocal);
    const question = isQuestionLike(q);
    const otherMatches = baseRows.some((r) => !r.id.startsWith('fallback:') && !r.id.startsWith('ai-custom:'));
    const promote = !hasLocal && (question || (wordCount(q) > 4 && !otherMatches));
    const status = askForQuery?.status;
    const answer = askForQuery?.status === 'done' && !intentHandled ? askForQuery.answer ?? '' : '';
    const askCli = askForQuery?.cli ?? cli.id;
    const askCliName = CLI_NAMES[askCli] ?? askCli;

    const otherClis = clis.filter((c) => c.installed && c.id !== cli.id && CLI_NAMES[c.id]);
    const extra: ActionItem[] = [];
    if (status === 'loading') {
      extra.push({ id: 'smart-ask-cancel', title: 'Cancel', icon: <X size={14} />, onSelect: () => cancelSmartAsk() });
    }
    if (answer) {
      extra.push({
        id: 'smart-ask-again',
        title: `Ask ${askCliName} Again`,
        icon: <RefreshCw size={14} />,
        onSelect: () => { void startAsk(q, askCli); },
      });
    }
    if (cli.installed) {
      extra.push({
        id: 'smart-ask-terminal',
        title: `Continue in Terminal (${askCliName})`,
        icon: <SquareTerminal size={14} />,
        onSelect: () => continueInTerminal(q, askCli, showToast),
      });
    }
    for (const c of otherClis) {
      extra.push({
        id: `smart-ask-${c.id}`,
        title: `Ask ${CLI_NAMES[c.id]} Instead`,
        icon: cliIcon(c.id),
        onSelect: () => { void startAsk(q, c.id); },
      });
    }
    for (const id of CLI_ORDER) {
      if (clis.length && !clis.some((c) => c.id === id && c.installed)) {
        extra.push({
          id: `smart-install-${id}`,
          title: `Install ${CLI_NAMES[id]}`,
          onSelect: () => { void installTool(CLI_TOOL[id], showToast); },
        });
      }
    }

    let aiRow: SmartRow;
    if (!cli.installed) {
      aiRow = {
        id: 'smart:ask',
        title: `Install ${cliName} to answer: ${q}`,
        subtitle: 'One-click install, then ask questions right from the search bar',
        section: promote ? SMART_SECTION : `Use "${q}" with...`,
        tag: 'AI',
        score: promote ? 4000 : -7,
        icon: cliIcon(cli.id),
        primaryLabel: `Install ${cliName}`,
        onExecute: () => { void installTool(CLI_TOOL[cli.id] ?? 'claude-code', showToast); },
        extraActions: extra,
      };
    } else {
      const loading = status === 'loading';
      aiRow = {
        id: 'smart:ask',
        title: loading ? `Asking ${askCliName}: ${q}` : answer ? firstLine(answer) : `Ask ${cliName}: ${q}`,
        subtitle: loading
          ? 'Thinking… (edit the query to cancel)'
          : answer
            ? `${askCliName} · Enter to copy the answer`
            : status === 'error'
              ? `Failed: ${askForQuery?.error ?? ''}`.slice(0, 140)
              : 'Runs the CLI headless · Enter to ask',
        section: promote || status ? SMART_SECTION : `Use "${q}" with...`,
        tag: 'AI',
        score: promote ? 4000 : -7,
        icon: loading ? <LoaderCircle size={14} className="smart-spin" /> : cliIcon(askCli),
        primaryLabel: loading ? 'Asking…' : answer ? 'Copy Answer' : status === 'error' ? 'Try Again' : `Ask ${cliName}`,
        onExecute: () => {
          if (loading) return;
          if (answer) {
            callBridge('clipboard.copyText', { text: answer }).then(() => showToast('Copied answer'));
            return;
          }
          // Fire and forget: the row runner must not wait up to 60s.
          void startAsk(q, cli.id);
        },
        extraActions: extra,
      };
    }
    // An AI intent that rendered locally doesn't need the AI row on top anymore.
    if (intentHandled) {
      aiRow.section = `Use "${q}" with...`;
      aiRow.score = -7;
      aiRow.title = `Ask ${askCliName}: ${q}`;
      aiRow.subtitle = 'Runs the CLI headless · Enter to ask';
    }
    if (aiRow.section === SMART_SECTION) topRows.push(aiRow);
    else if (q.length >= 3) bottomRows.push(aiRow);

    const panel = askForQuery && !intentHandled ? (
      <SmartAnswerPanel
        state={askForQuery}
        onCancel={cancelSmartAsk}
        onRetry={() => { void startAsk(q, askForQuery.cli); }}
        onCopy={() => {
          if (askForQuery.answer) callBridge('clipboard.copyText', { text: askForQuery.answer }).then(() => showToast('Copied answer'));
        }}
        onTerminal={() => continueInTerminal(q, askForQuery.cli, showToast)}
        onClose={() => setAsk(null)}
      />
    ) : null;

    return { topRows, bottomRows, panel };
  }, [enabled, q, lang, calcActive, effective, parsed, weather, weatherKey, weatherCandidates.join('|'), geo, aiIntent, askForQuery,
    baseRows, clis, cli.id, cli.installed, cliName, settings.timeFormat, evalCalc, showToast, saveDefaultCity]);
}

function firstLine(s: string): string {
  const line = s.split(/\r?\n/).find((l) => l.trim()) ?? s;
  return line.length > 110 ? `${line.slice(0, 107)}…` : line;
}

async function continueInTerminal(q: string, cli: string, showToast: (m: string) => void) {
  await callBridge('clipboard.copyText', { text: q }).catch(() => {});
  const res = await callBridge<{ ok: boolean; message: string }>('smart.continueInTerminal', { cli }).catch(() => null);
  showToast(res?.ok ? `Question copied — paste it into ${CLI_NAMES[cli] ?? cli}` : res?.message || 'Could not open the terminal');
}

// ---------------------------------------------------------------------------
// Inline answer panel
// ---------------------------------------------------------------------------

function useElapsed(active: boolean, since: number): number {
  const [, force] = useState(0);
  useEffect(() => {
    if (!active) return;
    const t = window.setInterval(() => force((n) => n + 1), 1000);
    return () => window.clearInterval(t);
  }, [active]);
  return Math.floor((Date.now() - since) / 1000);
}

const SmartAnswerPanel: React.FC<{
  state: AskState;
  onCancel: () => void;
  onRetry: () => void;
  onCopy: () => void;
  onTerminal: () => void;
  onClose: () => void;
}> = ({ state, onCancel, onRetry, onCopy, onTerminal, onClose }) => {
  const loading = state.status === 'loading';
  const elapsed = useElapsed(loading, state.startedAt);
  const name = CLI_NAMES[state.cli] ?? state.cli;
  const stop = (e: React.MouseEvent) => e.stopPropagation();
  return (
    <div className={`smart-panel ${state.status === 'error' ? 'is-error' : ''}`} onMouseDown={stop}>
      <div className="smart-panel-head">
        <span className="smart-panel-cli">{cliIcon(state.cli, 13)} {name}</span>
        <span className="smart-panel-status">
          {loading ? `Thinking… ${elapsed}s` : state.status === 'error' ? 'Failed' : 'Answer'}
        </span>
        <span style={{ flex: 1 }} />
        {loading ? (
          <button className="smart-panel-btn" onClick={onCancel} title="Cancel"><X size={12} /> Cancel</button>
        ) : (
          <>
            {state.status === 'done' && <button className="smart-panel-btn" onClick={onCopy} title="Copy answer"><Copy size={12} /> Copy</button>}
            {state.status === 'error' && <button className="smart-panel-btn" onClick={onRetry} title="Try again"><RefreshCw size={12} /> Retry</button>}
            <button className="smart-panel-btn" onClick={onTerminal} title="Continue in a terminal"><SquareTerminal size={12} /> Continue in terminal</button>
            <button className="smart-panel-btn is-icon" onClick={onClose} title="Close"><X size={12} /></button>
          </>
        )}
      </div>
      {loading ? (
        <div className="smart-panel-body is-loading"><LoaderCircle size={14} className="smart-spin" /> {name} is answering in the background…</div>
      ) : (
        <div className="smart-panel-body" dir="auto">{state.status === 'error' ? state.error : state.answer}</div>
      )}
    </div>
  );
};
