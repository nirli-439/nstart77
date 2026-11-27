import React, { useEffect, useState } from 'react';
import { BookOpen, Copy } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface DefinitionResult {
  word: string;
  phonetic?: string;
  found: boolean;
  error?: string;
  meanings: {
    partOfSpeech: string;
    definitions: { definition: string; example?: string }[];
    synonyms: string[];
  }[];
}

interface Props {
  query: string;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const DictionaryView: React.FC<Props> = ({ query, setActions, showToast }) => {
  const [result, setResult] = useState<DefinitionResult | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    const w = query.trim();
    if (!w) {
      setResult(null);
      return;
    }
    let cancelled = false;
    setLoading(true);
    const t = setTimeout(async () => {
      try {
        const res = await callBridge<DefinitionResult>('dictionary.define', { word: w });
        if (!cancelled) setResult(res);
      } finally {
        if (!cancelled) setLoading(false);
      }
    }, 220);
    return () => {
      cancelled = true;
      clearTimeout(t);
    };
  }, [query]);

  useEffect(() => {
    const firstDef = result?.meanings?.[0]?.definitions?.[0]?.definition;
    if (!firstDef) {
      setActions([]);
      return;
    }
    setActions([
      {
        id: 'copy-def',
        title: 'Copy Top Definition',
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: `${result!.word}: ${firstDef}` });
          showToast('Definition Copied');
        },
      },
    ]);
  }, [result, setActions, showToast]);

  if (!query.trim()) {
    return (
      <div className="ray-empty">
        <BookOpen size={28} opacity={0.45} />
        <div>Type a word in the search bar to look up its definition</div>
      </div>
    );
  }

  if (loading && !result) {
    return <div className="ray-empty">Looking up "{query.trim()}"...</div>;
  }

  if (!result?.found) {
    return (
      <div className="ray-empty">
        <BookOpen size={28} opacity={0.45} />
        <div>No definition found for "{query.trim()}"</div>
      </div>
    );
  }

  return (
    <div className="ray-scroll" style={{ padding: '14px 18px', userSelect: 'text' }}>
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, marginBottom: 14 }}>
        <h2 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>{result.word}</h2>
        {result.phonetic && (
          <span style={{ fontFamily: 'var(--font-mono)', fontSize: 13, color: 'var(--color-text-secondary)' }}>
            {result.phonetic}
          </span>
        )}
      </div>

      {result.meanings.map((m, idx) => (
        <div key={idx} style={{ marginBottom: 16 }}>
          <span className="ray-tag accent" style={{ textTransform: 'capitalize', marginBottom: 8, display: 'inline-block' }}>
            {m.partOfSpeech}
          </span>
          <ol style={{ margin: '4px 0 0', paddingLeft: 18, display: 'flex', flexDirection: 'column', gap: 8 }}>
            {m.definitions.map((d, di) => (
              <li key={di} style={{ fontSize: 13, lineHeight: 1.5, color: 'var(--color-text-primary)' }}>
                <div>{d.definition}</div>
                {d.example && (
                  <div style={{ fontSize: 12, color: 'var(--color-text-tertiary)', marginTop: 2, fontStyle: 'italic' }}>
                    "{d.example}"
                  </div>
                )}
              </li>
            ))}
          </ol>
          {m.synonyms.length > 0 && (
            <div style={{ marginTop: 8, display: 'flex', flexWrap: 'wrap', gap: 5 }}>
              {m.synonyms.map((s) => (
                <span key={s} className="ray-tag">{s}</span>
              ))}
            </div>
          )}
        </div>
      ))}
    </div>
  );
};
