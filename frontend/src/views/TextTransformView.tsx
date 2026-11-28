import React, { useEffect, useMemo, useState } from 'react';
import { Copy, CornerDownLeft, RefreshCw, Wand2 } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

interface TransformItem {
  id: string;
  title: string;
  subtitle: string;
  tag: string;
  output: string;
}

export const TextTransformView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [clipText, setClipText] = useState('');
  const [nonce, setNonce] = useState(0);

  useEffect(() => {
    callBridge<string>('clipboard.readText')
      .then((t) => setClipText(t ?? ''))
      .catch(() => {});
  }, [nonce]);

  const src = clipText;

  const transforms = useMemo<TransformItem[]>(() => {
    if (!src) return [];
    const lines = src.split(/\r?\n/);
    const nonEmpty = lines.filter((l) => l.trim().length > 0);
    const unique = Array.from(new Set(lines));
    const urls = Array.from(new Set(src.match(/https?:\/\/[^\s"'<>()]+/gi) ?? []));
    const emails = Array.from(new Set(src.match(/[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}/g) ?? []));
    const ips = Array.from(new Set(src.match(/\b(?:\d{1,3}\.){3}\d{1,3}\b/g) ?? []));
    const strippedHtml = src.replace(/<[^>]+>/g, '').replace(/\s+\n/g, '\n').trim();
    const slug = src.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
    const titleCase = src.replace(/\w\S*/g, (w) => w[0].toUpperCase() + w.slice(1).toLowerCase());

    const all: TransformItem[] = [
      { id: 'sort-asc', title: 'Sort Lines (A → Z)', subtitle: `${lines.length} lines`, tag: 'Lines', output: [...lines].sort((a, b) => a.localeCompare(b)).join('\n') },
      { id: 'sort-desc', title: 'Sort Lines (Z → A)', subtitle: `${lines.length} lines`, tag: 'Lines', output: [...lines].sort((a, b) => b.localeCompare(a)).join('\n') },
      { id: 'dedupe', title: 'Deduplicate Lines', subtitle: `${lines.length} → ${unique.length} unique lines`, tag: 'Lines', output: unique.join('\n') },
      { id: 'remove-empty', title: 'Remove Empty Lines', subtitle: `${lines.length} → ${nonEmpty.length} lines`, tag: 'Lines', output: nonEmpty.join('\n') },
      { id: 'trim', title: 'Trim Whitespace on Every Line', subtitle: 'Strip leading & trailing spaces', tag: 'Clean', output: lines.map((l) => l.trim()).join('\n') },
      { id: 'reverse', title: 'Reverse Line Order', subtitle: 'Flip top to bottom', tag: 'Lines', output: [...lines].reverse().join('\n') },
      { id: 'single-line', title: 'Join Into Single Line (Space)', subtitle: 'Collapse newlines', tag: 'Clean', output: nonEmpty.map((l) => l.trim()).join(' ') },
      { id: 'csv-join', title: 'Join Lines as Comma-Separated', subtitle: 'a, b, c', tag: 'CSV', output: nonEmpty.map((l) => l.trim()).join(', ') },
      { id: 'json-array', title: 'Lines → JSON String Array', subtitle: 'Convert lines into JSON []', tag: 'JSON', output: JSON.stringify(nonEmpty.map((l) => l.trim()), null, 2) },
      { id: 'upper', title: 'UPPERCASE', subtitle: src.slice(0, 48).toUpperCase(), tag: 'Case', output: src.toUpperCase() },
      { id: 'lower', title: 'lowercase', subtitle: src.slice(0, 48).toLowerCase(), tag: 'Case', output: src.toLowerCase() },
      { id: 'title', title: 'Title Case', subtitle: titleCase.slice(0, 48), tag: 'Case', output: titleCase },
      { id: 'slug', title: 'Slugify (URL-friendly)', subtitle: slug.slice(0, 48), tag: 'URL', output: slug },
      { id: 'strip-html', title: 'Strip HTML Tags', subtitle: 'Plain text only', tag: 'Clean', output: strippedHtml },
    ];
    if (urls.length > 0) all.unshift({ id: 'extract-urls', title: `Extract URLs (${urls.length} found)`, subtitle: urls[0], tag: 'Extract', output: urls.join('\n') });
    if (emails.length > 0) all.unshift({ id: 'extract-emails', title: `Extract Emails (${emails.length} found)`, subtitle: emails[0], tag: 'Extract', output: emails.join('\n') });
    if (ips.length > 0) all.unshift({ id: 'extract-ips', title: `Extract IP Addresses (${ips.length} found)`, subtitle: ips[0], tag: 'Extract', output: ips.join('\n') });

    const q = query.trim().toLowerCase();
    if (!q) return all;
    return all.filter((t) => t.title.toLowerCase().includes(q) || t.tag.toLowerCase().includes(q) || t.subtitle.toLowerCase().includes(q));
  }, [src, query]);

  useEffect(() => {
    if (selectedIndex >= transforms.length) setSelectedIndex(Math.max(0, transforms.length - 1));
  }, [transforms.length, selectedIndex, setSelectedIndex]);

  const current = transforms[selectedIndex];

  useEffect(() => {
    const base: ActionItem[] = [
      { id: 'reload', title: 'Reload Clipboard Text', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => setNonce((n) => n + 1) },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'copy',
        title: `Copy (${current.title})`,
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.output });
          showToast(`Copied: ${current.title}`);
        },
      },
      {
        id: 'paste',
        title: 'Paste Directly to Active App',
        shortcut: ['Ctrl', '↵'],
        icon: <CornerDownLeft size={14} />,
        onSelect: () => callBridge('clipboard.pasteText', { text: current.output }),
      },
      ...base,
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-split">
      <div className="ray-split-left">
        <div className="ray-section-title">Text Transform (Clipboard)</div>
        {transforms.length === 0 ? (
          <div className="ray-empty">
            <Wand2 size={24} opacity={0.45} />
            <div>Copy some text to clipboard first</div>
          </div>
        ) : (
          transforms.map((t, idx) => (
            <div
              key={t.id}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={async () => {
                await callBridge('clipboard.copyText', { text: t.output });
                showToast(`Copied: ${t.title}`);
              }}
            >
              <div className="ray-row-icon"><Wand2 size={14} style={{ color: 'var(--accent)' }} /></div>
              <div className="ray-row-main">
                <span className="ray-row-title">{t.title}</span>
                <span className="ray-row-subtitle">{t.subtitle}</span>
              </div>
              <span className="ray-tag">{t.tag}</span>
            </div>
          ))
        )}
      </div>
      <div className="ray-split-right">
        {current ? (
          <div className="ray-preview-body" style={{ padding: 14 }}>
            <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)', marginBottom: 8 }}>
              Preview · {current.output.length} chars · Enter to Copy / Ctrl+Enter to Paste
            </div>
            <pre style={{ margin: 0, fontFamily: 'var(--font-mono)', fontSize: 12, lineHeight: 1.5, whiteSpace: 'pre-wrap', wordBreak: 'break-word' }}>
              {current.output}
            </pre>
          </div>
        ) : (
          <div className="ray-empty">Live transformed preview</div>
        )}
      </div>
    </div>
  );
};
