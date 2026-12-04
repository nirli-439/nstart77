import React, { useEffect, useState } from 'react';
import { X } from 'lucide-react';
import type { SearchScope } from '../lib/searchBar';
import { isRtlText } from '../lib/searchBar';

/**
 * The launcher's main search input: optional scope chip, inline ghost-text completion,
 * a clear (×) button and automatic RTL direction for Hebrew/Arabic queries.
 * Sits inside .ray-header; it never stretches vertically (compact mode depends on that).
 */
interface Props {
  inputRef: React.RefObject<HTMLInputElement>;
  value: string;
  onChange: (value: string) => void;
  placeholder: string;
  title?: string;
  scope: SearchScope | null;
  onRemoveScope: () => void;
  /** Remainder of the selected result's title when the query is a prefix of it. */
  ghost: string;
  onClear: () => void;
}

export const SearchBarField: React.FC<Props> = ({ inputRef, value, onChange, placeholder, title, scope, onRemoveScope, ghost, onClear }) => {
  const rtl = isRtlText(value);
  const showGhost = Boolean(ghost) && !rtl;
  return (
    <div className={`ray-search-field ${value ? 'has-value' : ''}`}>
      {scope && (
        <span className="ray-scope-chip" title={`Searching ${scope.label} only — Backspace to remove`}>
          {scope.label}
          <button
            type="button"
            className="ray-scope-chip-x"
            aria-label={`Remove ${scope.label} filter`}
            onClick={() => {
              onRemoveScope();
              inputRef.current?.focus();
            }}
          >
            <X size={10} />
          </button>
        </span>
      )}
      <div className="ray-search-wrap">
        <input
          ref={inputRef}
          className="ray-search-input"
          value={value}
          dir={rtl ? 'rtl' : 'ltr'}
          spellCheck={false}
          autoComplete="off"
          onChange={(e) => onChange(e.target.value)}
          placeholder={placeholder}
          title={title}
          autoFocus
        />
        {showGhost && (
          <div className="ray-search-ghost" aria-hidden="true">
            <span className="ray-search-ghost-typed">{value}</span>
            <span className="ray-search-ghost-rest">{ghost}</span>
            <span className="ray-search-ghost-kbd">Tab</span>
          </div>
        )}
      </div>
      {(value || scope) && (
        <button
          type="button"
          className="ray-search-clear"
          title="Clear search (Esc)"
          aria-label="Clear search"
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => {
            onClear();
            inputRef.current?.focus();
          }}
        >
          <X size={12} />
        </button>
      )}
    </div>
  );
};

/** Cycles through `hints` every few seconds while `active`; returns the hint and a change counter. */
export function useRotatingHint(hints: string[], active: boolean, intervalMs = 3600): { hint: string; tick: number } {
  const [tick, setTick] = useState(0);
  useEffect(() => {
    if (!active || hints.length < 2) return;
    const id = window.setInterval(() => setTick((t) => t + 1), intervalMs);
    return () => window.clearInterval(id);
  }, [active, hints.length, intervalMs]);
  const hint = hints.length ? hints[tick % hints.length] : '';
  return { hint, tick };
}
