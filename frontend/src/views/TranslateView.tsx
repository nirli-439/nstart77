import React, { useEffect, useState } from 'react';
import { ArrowLeftRight, Copy, CornerDownLeft, ExternalLink, Languages } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

const LANGUAGES = [
  { code: 'auto', label: 'Auto Detect' },
  { code: 'en', label: 'English' },
  { code: 'he', label: 'Hebrew' },
  { code: 'es', label: 'Spanish' },
  { code: 'fr', label: 'French' },
  { code: 'de', label: 'German' },
  { code: 'it', label: 'Italian' },
  { code: 'pt', label: 'Portuguese' },
  { code: 'nl', label: 'Dutch' },
  { code: 'ar', label: 'Arabic' },
  { code: 'ru', label: 'Russian' },
  { code: 'ja', label: 'Japanese' },
  { code: 'zh', label: 'Chinese' },
];

interface Props {
  query: string;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  defaultSource?: string;
  defaultTarget?: string;
}

export const TranslateView: React.FC<Props> = ({
  query,
  setActions,
  showToast,
  defaultSource = 'auto',
  defaultTarget = 'he',
}) => {
  const [sourceLang, setSourceLang] = useState(defaultSource);
  const [targetLang, setTargetLang] = useState(defaultTarget);
  const [translated, setTranslated] = useState('');
  const [detected, setDetected] = useState('');
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    setSourceLang(defaultSource);
  }, [defaultSource]);

  useEffect(() => {
    setTargetLang(defaultTarget);
  }, [defaultTarget]);

  useEffect(() => {
    const q = query.trim();
    if (!q) {
      setTranslated('');
      setDetected('');
      return;
    }
    let cancelled = false;
    setLoading(true);
    const t = setTimeout(async () => {
      try {
        const res = await callBridge<{ translatedText: string; detectedSource: string }>('translate.run', {
          text: q,
          sourceLang,
          targetLang,
        });
        if (!cancelled) {
          setTranslated(res.translatedText || '');
          setDetected(res.detectedSource || '');
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    }, 260);
    return () => {
      cancelled = true;
      clearTimeout(t);
    };
  }, [query, sourceLang, targetLang]);

  const swap = () => {
    const prevSrc = sourceLang === 'auto' ? (detected || 'en') : sourceLang;
    setSourceLang(targetLang);
    setTargetLang(prevSrc);
  };

  useEffect(() => {
    const list: ActionItem[] = [
      {
        id: 'swap',
        title: 'Swap Languages',
        shortcut: ['Ctrl', 'S'],
        icon: <ArrowLeftRight size={14} />,
        onSelect: swap,
      },
    ];
    if (translated) {
      list.unshift(
        {
          id: 'copy',
          title: 'Copy Translation',
          shortcut: ['↵'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: translated });
            showToast('Translation Copied');
          },
        },
        {
          id: 'paste',
          title: 'Paste Translation to Active App',
          shortcut: ['Ctrl', '↵'],
          icon: <CornerDownLeft size={14} />,
          onSelect: () => callBridge('clipboard.pasteText', { text: translated }),
        }
      );
    }
    if (query.trim()) {
      list.push({
        id: 'open-web',
        title: 'Open in Google Translate',
        icon: <ExternalLink size={14} />,
        onSelect: () =>
          callBridge('quicklinks.open', {
            url: `https://translate.google.com/?sl=${sourceLang}&tl=${targetLang}&text=${encodeURIComponent(query.trim())}&op=translate`,
          }),
      });
    }
    setActions(list);
  }, [translated, query, sourceLang, targetLang, detected, setActions, showToast]);

  return (
    <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 14, flex: 1 }}>
      {/* Language Selector Bar */}
      <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
        <select className="ray-header-filter" style={{ flex: 1, height: 32 }} value={sourceLang} onChange={(e) => setSourceLang(e.target.value)}>
          {LANGUAGES.map((l) => (
            <option key={l.code} value={l.code}>{l.label}</option>
          ))}
        </select>

        <button className="ray-back-btn" style={{ width: 32, height: 32 }} onClick={swap} title="Swap Languages">
          <ArrowLeftRight size={14} />
        </button>

        <select className="ray-header-filter" style={{ flex: 1, height: 32 }} value={targetLang} onChange={(e) => setTargetLang(e.target.value)}>
          {LANGUAGES.filter((l) => l.code !== 'auto').map((l) => (
            <option key={l.code} value={l.code}>{l.label}</option>
          ))}
        </select>
      </div>

      {/* Translation Output Card */}
      {!query.trim() ? (
        <div className="ray-empty">
          <Languages size={30} opacity={0.45} />
          <div>Type text in the search bar above to translate instantaneously</div>
        </div>
      ) : (
        <div
          style={{
            flex: 1,
            borderRadius: 12,
            background: 'linear-gradient(160deg, rgba(66, 133, 244, 0.14), rgba(255, 255, 255, 0.03))',
            border: '1px solid var(--fg-10)',
            padding: 20,
            display: 'flex',
            flexDirection: 'column',
            justifyContent: 'space-between',
            userSelect: 'text',
          }}
        >
          <div>
            <div style={{ fontSize: 12, color: 'var(--color-text-tertiary)', marginBottom: 8 }}>
              {detected ? `Detected: ${LANGUAGES.find((l) => l.code === detected)?.label ?? detected}` : 'Translation'}
            </div>
            <div style={{ fontSize: 22, fontWeight: 600, lineHeight: 1.45, color: 'var(--color-text-primary)' }}>
              {loading && !translated ? 'Translating...' : translated || '—'}
            </div>
          </div>

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 12, color: 'var(--color-text-secondary)' }}>
            <span>Source: "{query.trim()}"</span>
            {translated && (
              <button
                className="ray-btn primary"
                style={{ height: 28, fontSize: 12 }}
                onClick={async () => {
                  await callBridge('clipboard.copyText', { text: translated });
                  showToast('Translation Copied');
                }}
              >
                <Copy size={12} /> Copy
              </button>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
