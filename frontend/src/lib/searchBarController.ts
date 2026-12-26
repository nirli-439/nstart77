import { useCallback, useEffect, useMemo, useRef } from 'react';
import type { BuiltinRoute } from '../data/commands';
import {
  detectScopePrefix, findScope, ghostCompletion, loadSearchHistory, pushSearchHistory, rootPlaceholderHints,
  SearchScope, serializeScopedQuery, settingOn,
} from './searchBar';
import { useRotatingHint } from '../components/SearchBarField';

/**
 * Glue between the launcher state and the search-bar features: scope chips, query history,
 * ghost completion, rotating placeholder hints and the extra keyboard handling
 * (Tab/→ complete, ↑ history, Home/End, Backspace removes chip, Esc clears chip).
 */
interface Options {
  route: BuiltinRoute | 'root';
  query: string;
  setQuery: (q: string) => void;
  setRoute: (r: BuiltinRoute | 'root') => void;
  scopeId: string | null;
  setScopeId: (id: string | null) => void;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  /** Number of keyboard-navigable root rows. */
  navCount: number;
  /** Selected root row (null when the calculator card or nothing is selected). */
  currentRow: { title: string; hasInlineArg?: boolean } | null;
  inlinePromptOpen: boolean;
  agentPrompt: boolean;
  launcherVisible: boolean;
  settings: Record<string, string | undefined>;
  searchRef: React.RefObject<HTMLInputElement>;
}

export function useSearchBarController(o: Options) {
  const { route, query, setQuery, setRoute, scopeId, setScopeId, settings, searchRef } = o;
  const scope = route === 'root' ? findScope(scopeId) : null;
  const scopesOn = settingOn(settings, 'searchScopes');
  const simple = settingOn(settings, 'simpleMode');
  const historyOn = settingOn(settings, 'searchHistoryEnabled');
  const ghostOn = settingOn(settings, 'searchGhostComplete');
  const hintsOn = settingOn(settings, 'searchRotatingHints');

  const histPosRef = useRef(-1);
  /** Alias whose auto-scoping is suppressed after the user removed its chip with Backspace. */
  const suppressAliasRef = useRef<string | null>(null);

  // A fresh launcher session or leaving root drops the chip.
  useEffect(() => {
    if (!o.launcherVisible || route !== 'root') setScopeId(null);
  }, [o.launcherVisible, route, setScopeId]);

  const ghost = useMemo(() => {
    if (!ghostOn || route !== 'root' || o.inlinePromptOpen || !o.currentRow) return '';
    return ghostCompletion(query, o.currentRow.title);
  }, [ghostOn, route, o.inlinePromptOpen, o.currentRow, query]);

  const applyScope = useCallback((s: SearchScope, rest: string) => {
    if (s.kind === 'route' && s.route) {
      setScopeId(null);
      setRoute(s.route);
      setQuery(rest);
    } else {
      setScopeId(s.id);
      setQuery(rest);
    }
    o.setSelectedIndex(0);
  }, [setQuery, setRoute, setScopeId, o]);

  const handleInputChange = useCallback((text: string) => {
    histPosRef.current = -1;
    if (route === 'root' && scopesOn && !scope) {
      const alias = text.trimStart().split(/\s/)[0].toLowerCase();
      if (suppressAliasRef.current && suppressAliasRef.current !== alias) suppressAliasRef.current = null;
      const hit = detectScopePrefix(text, simple);
      if (hit && suppressAliasRef.current !== alias) {
        // "file explorer", "game bar": if the selected result's title literally starts with
        // "<alias> ", the user is typing a title, so don't hijack it into a scope.
        const title = o.currentRow?.title.toLowerCase() ?? '';
        if (!title.startsWith(`${alias} `)) {
          applyScope(hit.scope, hit.rest);
          return;
        }
      }
    }
    setQuery(text);
  }, [route, scopesOn, scope, simple, applyScope, setQuery, o.currentRow]);

  const fullText = serializeScopedQuery(scope, query);

  const recordHistory = useCallback(() => {
    if (!historyOn || route !== 'root' || o.agentPrompt) return;
    if (/^!\S*$/.test(fullText.trim())) return; // half-typed bang picker, not a real search
    pushSearchHistory(fullText);
  }, [historyOn, route, fullText, o.agentPrompt]);

  const recallText = useCallback((text: string) => {
    const hit = scopesOn ? detectScopePrefix(text, simple) : null;
    if (hit && hit.scope.kind === 'filter') {
      setScopeId(hit.scope.id);
      setQuery(hit.rest);
    } else {
      setScopeId(null);
      setQuery(text);
    }
  }, [scopesOn, simple, setQuery, setScopeId]);

  const clearAll = useCallback(() => {
    histPosRef.current = -1;
    if (query) setQuery('');
    else setScopeId(null);
  }, [query, setQuery, setScopeId]);

  /** Returns true when the key was consumed. */
  const handleKeyDown = useCallback((e: KeyboardEvent): boolean => {
    if (route !== 'root' || o.inlinePromptOpen) return false;
    const plain = !e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey;
    const input = searchRef.current;
    const inSearch = document.activeElement === input;

    if (e.key === 'Escape' && scope && !query) {
      e.preventDefault();
      setScopeId(null);
      return true;
    }
    if (e.key === 'Backspace' && plain && inSearch && scope && query === '') {
      e.preventDefault();
      const alias = scope.aliases[0];
      suppressAliasRef.current = alias;
      setScopeId(null);
      setQuery(alias);
      return true;
    }
    if (e.key === 'Tab' && plain) {
      if (ghost && !(o.currentRow as { onTab?: unknown } | undefined)?.onTab) {
        e.preventDefault();
        setQuery(query + ghost);
        return true;
      }
      const alias = query.trim().toLowerCase();
      const s = scopesOn && !scope ? detectScopePrefix(alias + ' ', simple)?.scope : undefined;
      if (s && !o.currentRow?.hasInlineArg) {
        e.preventDefault();
        applyScope(s, '');
        return true;
      }
      return false;
    }
    if (e.key === 'ArrowRight' && plain && inSearch && ghost && input && input.selectionStart === query.length && input.selectionEnd === query.length) {
      e.preventDefault();
      setQuery(query + ghost);
      return true;
    }
    if (e.key === 'ArrowUp' && plain && historyOn && o.selectedIndex === 0) {
      const list = loadSearchHistory();
      if (list.length === 0) return false;
      const empty = query === '' && !scope;
      const cur = histPosRef.current >= 0 ? list[histPosRef.current] : undefined;
      if (!empty && cur !== fullText) return false;
      const next = empty ? 0 : Math.min(histPosRef.current + 1, list.length - 1);
      e.preventDefault();
      histPosRef.current = next;
      recallText(list[next]);
      window.setTimeout(() => {
        const el = searchRef.current;
        if (el) el.setSelectionRange(el.value.length, el.value.length);
      }, 0);
      return true;
    }
    if ((e.key === 'Home' || e.key === 'End') && !e.altKey && !e.shiftKey && (e.ctrlKey || query === '') && o.navCount > 0) {
      e.preventDefault();
      o.setSelectedIndex(e.key === 'Home' ? 0 : o.navCount - 1);
      return true;
    }
    if (e.key === 'Enter' && !e.altKey && query.trim()) recordHistory();
    return false;
  }, [route, o, searchRef, scope, query, setScopeId, setQuery, ghost, scopesOn, applyScope, historyOn, fullText, recallText, recordHistory]);

  const hints = useMemo(() => rootPlaceholderHints({
    simple,
    herdr: settingOn(settings, 'herdrEnabled'),
    bangs: settingOn(settings, 'searchBangsEnabled'),
    scopes: scopesOn,
    history: historyOn,
    paths: settingOn(settings, 'searchPathDetect'),
    colors: settingOn(settings, 'searchColorPreview'),
  }), [settings, scopesOn, historyOn]);
  const rotating = useRotatingHint(hints, hintsOn && route === 'root' && !query && !scope && o.launcherVisible);
  const rootPlaceholder = scope
    ? `Search ${scope.label}…`
    : hintsOn ? rotating.hint : hints[0];

  return { scope, ghost, handleInputChange, handleKeyDown, recordHistory, clearAll, rootPlaceholder };
}
