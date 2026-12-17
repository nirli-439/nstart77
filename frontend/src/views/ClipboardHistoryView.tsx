import React, { useEffect, useMemo, useRef, useState } from 'react';
import { AtSign, Clipboard, Copy, CornerDownLeft, ExternalLink, File, FileText, Globe, Pin, Trash2 } from 'lucide-react';
import { callBridge, ClipboardItem, onBridgeEvent } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  filterKind: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  timeFormat?: '12h' | '24h';
  /** 'addon' = the standalone Clipboard Manager window: Enter pastes into the app you came from and hides it. */
  surface?: 'launcher' | 'addon';
}

function getDateSection(ts: number): string {
  const now = new Date();
  const d = new Date(ts);
  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
  const startOfYesterday = startOfToday - 86400000;
  const startOfWeek = startOfToday - 6 * 86400000;
  if (d.getTime() >= startOfToday) return 'Today';
  if (d.getTime() >= startOfYesterday) return 'Yesterday';
  if (d.getTime() >= startOfWeek) return 'This Week';
  return 'Earlier';
}

function formatCopiedTime(ts: number, timeFormat: '12h' | '24h' = '24h'): string {
  const d = new Date(ts);
  const sec = getDateSection(ts);
  const hhmm = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hour12: timeFormat === '12h' });
  if (sec === 'Today') return `Today at ${hhmm}`;
  if (sec === 'Yesterday') return `Yesterday at ${hhmm}`;
  return d.toLocaleDateString([], { month: 'short', day: 'numeric' }) + ` at ${hhmm}`;
}

function isEmail(text: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(text.trim());
}

export const ClipboardHistoryView: React.FC<Props> = ({
  query,
  filterKind,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
  timeFormat = '24h',
  surface = 'launcher',
}) => {
  const inWindow = surface === 'addon';
  const pasteParams = inWindow ? { surface: 'addon' } : {};
  const [items, setItems] = useState<ClipboardItem[]>([]);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = async () => {
    const res = await callBridge<ClipboardItem[]>('clipboard.list', { query: '', kind: 'all', limit: 300 });
    setItems(res);
  };

  useEffect(() => {
    load();
    return onBridgeEvent('clipboard:updated', () => load());
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return items.filter((it) => {
      if (filterKind !== 'all') {
        if (filterKind === 'pinned' && !it.pinned) return false;
        if (filterKind !== 'pinned' && it.kind !== filterKind) return false;
      }
      if (!q) return true;
      return (
        it.content.toLowerCase().includes(q) ||
        it.preview.toLowerCase().includes(q) ||
        (it.ocrText ?? '').toLowerCase().includes(q) ||
        (it.sourceApp ?? '').toLowerCase().includes(q)
      );
    });
  }, [items, query, filterKind]);

  const sections = useMemo(() => {
    const groups: { title: string; entries: { item: ClipboardItem; idx: number }[] }[] = [];
    filtered.forEach((item, idx) => {
      const title = item.pinned ? 'Pinned' : getDateSection(item.updatedAt);
      let g = groups.find((x) => x.title === title);
      if (!g) {
        g = { title, entries: [] };
        groups.push(g);
      }
      g.entries.push({ item, idx });
    });
    return groups;
  }, [filtered]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = filtered[selectedIndex];

  useEffect(() => {
    if (!current) {
      setActions([]);
      return;
    }
    const copyAction = {
      id: 'copy',
      title: 'Copy to Clipboard',
      shortcut: inWindow ? ['Ctrl', '↵'] : ['↵'],
      icon: <Copy size={14} />,
      onSelect: async () => {
        await callBridge('clipboard.copy', { id: current.id });
        showToast('Copied to Clipboard');
      },
    };
    const pasteAction = {
      id: 'paste',
      title: 'Paste to Active App',
      shortcut: inWindow ? ['↵'] : ['Ctrl', '↵'],
      icon: <CornerDownLeft size={14} />,
      onSelect: () => { callBridge('clipboard.paste', { id: current.id, ...pasteParams }); },
    };
    setActions([
      ...(inWindow ? [pasteAction, copyAction] : [copyAction, pasteAction]),
      {
        id: 'paste-plain',
        title: 'Paste as Plain Text',
        shortcut: ['Ctrl', 'Shift', '↵'],
        onSelect: () => { callBridge('clipboard.pasteText', { text: current.content, ...pasteParams }); },
      },
      ...(current.kind === 'link' || /^https?:\/\//i.test(current.content.trim())
        ? [
            {
              id: 'open-url',
              title: 'Open URL in Browser',
              shortcut: ['Ctrl', 'O'],
              icon: <ExternalLink size={14} />,
              onSelect: () => callBridge('quicklinks.open', { url: current.content.trim() }),
            },
          ]
        : []),
      ...(current.ocrText
        ? [
            {
              id: 'copy-ocr',
              title: 'Copy Text from Image (OCR)',
              shortcut: ['Ctrl', 'O'],
              icon: <FileText size={14} />,
              onSelect: async () => {
                await callBridge('clipboard.copyText', { text: current.ocrText! });
                showToast('Extracted Image Text Copied');
              },
            },
          ]
        : []),
      {
        id: 'pin',
        title: current.pinned ? 'Unpin Entry' : 'Pin Entry',
        shortcut: ['Ctrl', 'P'],
        icon: <Pin size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.togglePin', { id: current.id });
          await load();
          showToast(current.pinned ? 'Unpinned' : 'Pinned');
        },
      },
      {
        id: 'delete',
        title: 'Delete Entry',
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Trash2 size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.delete', { id: current.id });
          await load();
          showToast('Entry Deleted');
        },
      },
      {
        id: 'clear',
        title: 'Clear Unpinned History',
        danger: true,
        onSelect: async () => {
          await callBridge('clipboard.clear', { includePinned: false });
          await load();
          showToast('History Cleared');
        },
      },
    ]);
  }, [current, setActions, showToast]);

  const renderRowIcon = (it: ClipboardItem) => {
    if (it.kind === 'color') {
      return (
        <span
          style={{
            width: 17,
            height: 17,
            borderRadius: 4,
            background: it.content,
            border: '1px solid rgba(255,255,255,0.2)',
            display: 'inline-block',
          }}
        />
      );
    }
    if (it.kind === 'image' && it.imageUrl) {
      return (
        <img
          src={it.imageUrl}
          alt=""
          style={{ width: 18, height: 18, borderRadius: 4, objectFit: 'cover', border: '1px solid rgba(255,255,255,0.12)' }}
        />
      );
    }
    if (it.kind === 'link') return <Globe size={15} style={{ color: 'var(--color-text-secondary)' }} />;
    if (it.kind === 'files') return <File size={15} />;
    if (isEmail(it.content)) return <AtSign size={15} style={{ color: 'var(--color-text-secondary)' }} />;
    return <FileText size={15} style={{ color: 'var(--color-text-secondary)' }} />;
  };

  return (
    <div className="ray-split">
      <div className="ray-split-left">
        {filtered.length === 0 ? (
          <div className="ray-empty">
            <Clipboard size={26} opacity={0.45} />
            <div>No clipboard entries yet</div>
          </div>
        ) : (
          sections.map((sec) => (
            <div key={sec.title}>
              <div className="ray-section-title">{sec.title}</div>
              {sec.entries.map(({ item: it, idx }) => (
                <div
                  key={it.id}
                  ref={(el) => { rowRefs.current[idx] = el; }}
                  className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(idx)}
                  onDoubleClick={() => callBridge('clipboard.paste', { id: it.id, ...pasteParams })}
                >
                  <div className="ray-row-icon">{renderRowIcon(it)}</div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">
                      {it.kind === 'image' && it.imageWidth ? `Image (${it.imageWidth}×${it.imageHeight})` : it.preview}
                    </span>
                  </div>
                  {it.pinned && <Pin size={12} style={{ color: 'var(--accent)', flexShrink: 0 }} />}
                </div>
              ))}
            </div>
          ))
        )}
      </div>

      <div className="ray-split-right">
        {current ? (
          <>
            <div className="ray-preview-body" style={{ display: 'flex', alignItems: current.kind === 'color' || current.kind === 'image' ? 'center' : 'flex-start', justifyContent: current.kind === 'color' || current.kind === 'image' ? 'center' : 'flex-start' }}>
              {current.kind === 'image' && current.imageUrl ? (
                <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 10, width: '100%' }}>
                  <img
                    src={current.imageUrl}
                    alt="Clipboard preview"
                    style={{ maxWidth: '100%', maxHeight: current.ocrText ? 165 : 210, borderRadius: 8, border: '1px solid var(--fg-10)' }}
                  />
                  {current.ocrText && (
                    <div style={{ width: '100%', padding: '8px 10px', borderRadius: 7, background: 'rgba(255,255,255,0.04)', border: '1px solid var(--fg-10)', fontSize: 11.5, color: 'var(--color-text-secondary)', maxHeight: 62, overflow: 'hidden' }}>
                      <strong style={{ color: 'var(--color-text-tertiary)', fontSize: 10.5, display: 'block', marginBottom: 2 }}>OCR Text</strong>
                      {current.ocrText}
                    </div>
                  )}
                </div>
              ) : current.kind === 'color' ? (
                <div className="ray-pantone-card">
                  <div className="ray-pantone-swatch" style={{ background: current.content }} />
                  <div className="ray-pantone-label">{current.content.toUpperCase()}</div>
                </div>
              ) : (
                <pre
                  style={{
                    margin: 0,
                    width: '100%',
                    whiteSpace: 'pre-wrap',
                    wordBreak: 'break-word',
                    fontFamily: current.content.includes('{') || current.content.includes('=>') ? 'var(--font-mono)' : 'inherit',
                    fontSize: 12.5,
                    lineHeight: 1.55,
                    color: 'var(--color-text-primary)',
                  }}
                >
                  {current.content}
                </pre>
              )}
            </div>
            <div className="ray-preview-meta">
              <div className="ray-info-header">Information</div>
              <div className="ray-meta-row">
                <span className="ray-meta-label">Source</span>
                <span>{current.sourceApp || 'Desktop'}</span>
              </div>
              <div className="ray-meta-row">
                <span className="ray-meta-label">Type</span>
                <span style={{ textTransform: 'capitalize' }}>{current.kind}</span>
              </div>
              {current.kind === 'image' ? (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Dimensions</span>
                  <span>{current.imageWidth} × {current.imageHeight} px</span>
                </div>
              ) : current.kind !== 'color' ? (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Characters</span>
                  <span>{current.charCount}</span>
                </div>
              ) : null}
              <div className="ray-meta-row">
                <span className="ray-meta-label">Copied</span>
                <span>{formatCopiedTime(current.updatedAt, timeFormat)}</span>
              </div>
            </div>
          </>
        ) : (
          <div className="ray-empty">
            <Clipboard size={24} opacity={0.4} />
            <div>Select an item to preview</div>
          </div>
        )}
      </div>
    </div>
  );
};
