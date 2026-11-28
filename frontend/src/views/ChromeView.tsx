import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import {
  AppWindow, Bookmark, Clock, Copy, Download, ExternalLink, FileText, FolderOpen,
  Globe, Hash, Link2, Puzzle, RefreshCw, Shield, Star, X,
} from 'lucide-react';
import { callBridge, ChromeEntry, ChromePageContent } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  filterKind: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

function formatBytes(bytes?: number): string {
  if (!bytes || bytes <= 0) return '—';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}

function formatVisitTime(ms?: number): string {
  if (!ms || ms <= 0) return '—';
  return new Date(ms).toLocaleString();
}

export const ChromeView: React.FC<Props> = ({
  query,
  filterKind,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const isPageMode = filterKind === 'page';

  const [entries, setEntries] = useState<ChromeEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [pageContent, setPageContent] = useState<ChromePageContent | null>(null);
  const [pageLoading, setPageLoading] = useState(false);

  const [inspectedContent, setInspectedContent] = useState<Record<string, ChromePageContent>>({});
  const [inspectLoadingKey, setInspectLoadingKey] = useState<string | null>(null);

  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const loadBrowserData = useCallback(async (q: string, kind: string) => {
    setLoading(true);
    try {
      const res = await callBridge<ChromeEntry[]>('chrome.search', { query: q, kind, limit: 150 });
      setEntries(res);
      setSelectedIndex(0);
    } finally {
      setLoading(false);
    }
  }, [setSelectedIndex]);

  const loadActivePage = useCallback(async (windowHandle = 0, url?: string) => {
    setPageLoading(true);
    try {
      const res = await callBridge<ChromePageContent>('chrome.readPage', { windowHandle, url });
      setPageContent(res);
      setSelectedIndex(0);
    } finally {
      setPageLoading(false);
    }
  }, [setSelectedIndex]);

  useEffect(() => {
    if (isPageMode) {
      loadActivePage(0);
      return;
    }

    let cancelled = false;
    setLoading(true);
    const t = setTimeout(async () => {
      try {
        const res = await callBridge<ChromeEntry[]>('chrome.search', { query, kind: filterKind, limit: 150 });
        if (!cancelled) {
          setEntries(res);
          setSelectedIndex(0);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    }, 90);
    return () => {
      cancelled = true;
      clearTimeout(t);
    };
  }, [isPageMode, query, filterKind, setSelectedIndex, loadActivePage]);

  // ==================== PAGE MODE ITEMS ====================
  interface PageItem {
    id: string;
    kind: 'overview' | 'heading' | 'link';
    title: string;
    subtitle?: string;
    url?: string;
  }

  const { pageSections, flatPageItems } = useMemo(() => {
    if (!isPageMode || !pageContent) {
      return { pageSections: [] as { label: string; items: { item: PageItem; flatIdx: number }[] }[], flatPageItems: [] as PageItem[] };
    }
    const q = query.trim().toLowerCase();
    const overview: PageItem[] = [
      {
        id: 'overview',
        kind: 'overview',
        title: pageContent.title || 'Active Chrome Page',
        subtitle: pageContent.url || `${pageContent.wordCount} words · ${pageContent.links.length} links`,
      },
    ];
    const headings: PageItem[] = pageContent.headings
      .filter((h) => !q || h.toLowerCase().includes(q))
      .map((h, i) => ({ id: `h-${i}`, kind: 'heading', title: h }));
    const links: PageItem[] = pageContent.links
      .filter((l) => !q || l.title.toLowerCase().includes(q) || l.url.toLowerCase().includes(q))
      .map((l, i) => ({ id: `l-${i}`, kind: 'link', title: l.title, subtitle: l.url, url: l.url }));

    const groups = [
      { label: 'Overview', list: overview },
      { label: 'Headings', list: headings },
      { label: 'Page Links', list: links },
    ];
    const built: { label: string; items: { item: PageItem; flatIdx: number }[] }[] = [];
    const flat: PageItem[] = [];
    for (const g of groups) {
      if (g.list.length === 0) continue;
      built.push({
        label: g.label,
        items: g.list.map((item) => {
          const flatIdx = flat.length;
          flat.push(item);
          return { item, flatIdx };
        }),
      });
    }
    return { pageSections: built, flatPageItems: flat };
  }, [isPageMode, pageContent, query]);

  // ==================== BROWSER DATA ITEMS ====================
  const { sections, flatEntries } = useMemo(() => {
    if (isPageMode) {
      return { sections: [] as { label: string; items: { entry: ChromeEntry; flatIdx: number }[] }[], flatEntries: [] as ChromeEntry[] };
    }
    const order: { kind: ChromeEntry['kind']; label: string }[] = [
      { kind: 'tab', label: 'Open Tabs' },
      { kind: 'topsite', label: 'Top Sites' },
      { kind: 'history', label: 'History' },
      { kind: 'download', label: 'Downloads' },
      { kind: 'bookmark', label: 'Bookmarks' },
      { kind: 'extension', label: 'Extensions' },
    ];
    const grouped: { label: string; items: { entry: ChromeEntry; flatIdx: number }[] }[] = [];
    const flat: ChromeEntry[] = [];
    for (const sec of order) {
      const matching = entries.filter((e) => e.kind === sec.kind);
      if (matching.length === 0) continue;
      grouped.push({
        label: sec.label,
        items: matching.map((entry) => {
          const flatIdx = flat.length;
          flat.push(entry);
          return { entry, flatIdx };
        }),
      });
    }
    return { sections: grouped, flatEntries: flat };
  }, [isPageMode, entries]);

  const totalCount = isPageMode ? flatPageItems.length : flatEntries.length;

  useEffect(() => {
    if (selectedIndex >= totalCount) {
      setSelectedIndex(Math.max(0, totalCount - 1));
    }
  }, [totalCount, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const currentEntry = !isPageMode ? flatEntries[selectedIndex] : undefined;
  const currentPageItem = isPageMode ? flatPageItems[selectedIndex] : undefined;
  const currentEntryKey = currentEntry ? `${currentEntry.kind}-${currentEntry.windowHandle ?? ''}-${currentEntry.tabIndex ?? ''}-${currentEntry.url}-${currentEntry.title}` : '';

  const inspectEntryPage = useCallback(async (entry: ChromeEntry, key: string) => {
    setInspectLoadingKey(key);
    try {
      const res = await callBridge<ChromePageContent>('chrome.readPage', {
        windowHandle: entry.windowHandle ?? 0,
        url: entry.url || undefined,
      });
      setInspectedContent((prev) => ({ ...prev, [key]: res }));
    } finally {
      setInspectLoadingKey(null);
    }
  }, []);

  const activateEntry = useCallback(async (entry: ChromeEntry) => {
    if (entry.kind === 'tab') {
      await callBridge('chrome.focusTab', {
        windowHandle: entry.windowHandle ?? 0,
        tabIndex: entry.tabIndex ?? 0,
        title: entry.title,
      });
    } else if (entry.kind === 'download' && entry.filePath) {
      await callBridge('files.open', { path: entry.filePath });
    } else {
      await callBridge('chrome.open', { url: entry.url });
    }
  }, []);

  useEffect(() => {
    if (isPageMode) {
      if (!pageContent) {
        setActions([
          {
            id: 'refresh-page',
            title: 'Refresh Page Content',
            shortcut: ['Ctrl', 'R'],
            icon: <RefreshCw size={14} />,
            onSelect: () => loadActivePage(0),
          },
        ]);
        return;
      }

      const actions: ActionItem[] = [];
      if (currentPageItem?.kind === 'link' && currentPageItem.url) {
        actions.push({
          id: 'open-link',
          title: 'Open Link in Chrome',
          shortcut: ['↵'],
          icon: <ExternalLink size={14} />,
          onSelect: () => callBridge('chrome.open', { url: currentPageItem.url }),
        });
      } else {
        actions.push({
          id: 'copy-text',
          title: 'Copy Page Text',
          shortcut: ['↵'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: pageContent.text || pageContent.title });
            showToast('Page Text Copied');
          },
        });
      }

      actions.push(
        {
          id: 'copy-all-text',
          title: 'Copy All Extracted Text',
          shortcut: ['Ctrl', 'C'],
          icon: <FileText size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: pageContent.text });
            showToast('Page Text Copied');
          },
        },
        {
          id: 'copy-md',
          title: 'Copy Markdown Link',
          icon: <Link2 size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: `[${pageContent.title}](${pageContent.url})` });
            showToast('Markdown Link Copied');
          },
        },
        {
          id: 'copy-links',
          title: 'Copy All Page Links',
          icon: <Link2 size={14} />,
          onSelect: async () => {
            const txt = pageContent.links.map((l) => `${l.title}: ${l.url}`).join('\n');
            await callBridge('clipboard.copyText', { text: txt });
            showToast(`Copied ${pageContent.links.length} Links`);
          },
        },
        {
          id: 'copy-url',
          title: 'Copy Page URL',
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: pageContent.url });
            showToast('URL Copied');
          },
        },
        {
          id: 'refresh-page',
          title: 'Refresh Page Content',
          shortcut: ['Ctrl', 'R'],
          icon: <RefreshCw size={14} />,
          onSelect: () => loadActivePage(pageContent.windowHandle || 0),
        }
      );
      setActions(actions);
      return;
    }

    if (!currentEntry) {
      setActions([]);
      return;
    }

    if (currentEntry.kind === 'tab') {
      const actions: ActionItem[] = [
        {
          id: 'focus-tab',
          title: 'Switch to Tab',
          shortcut: ['↵'],
          icon: <AppWindow size={14} />,
          onSelect: () => activateEntry(currentEntry),
        },
        {
          id: 'read-tab',
          title: 'Read Page Inside Info',
          shortcut: ['Ctrl', 'I'],
          icon: <FileText size={14} />,
          onSelect: () => inspectEntryPage(currentEntry, currentEntryKey),
        },
      ];
      if (currentEntry.url) {
        actions.push(
          {
            id: 'copy-url',
            title: 'Copy URL',
            shortcut: ['Ctrl', 'C'],
            icon: <Copy size={14} />,
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: currentEntry.url });
              showToast('URL Copied');
            },
          },
          {
            id: 'copy-md',
            title: 'Copy Markdown Link',
            icon: <Link2 size={14} />,
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: `[${currentEntry.title}](${currentEntry.url})` });
              showToast('Markdown Link Copied');
            },
          },
          {
            id: 'open-url',
            title: 'Open URL in New Tab',
            icon: <ExternalLink size={14} />,
            onSelect: () => callBridge('chrome.open', { url: currentEntry.url }),
          }
        );
      }
      actions.push({
        id: 'close-tab',
        title: 'Close Tab',
        shortcut: ['Ctrl', 'W'],
        danger: true,
        icon: <X size={14} />,
        onSelect: async () => {
          const closed = await callBridge<boolean>('chrome.closeTab', {
            windowHandle: currentEntry.windowHandle ?? 0,
            tabIndex: currentEntry.tabIndex ?? 0,
            title: currentEntry.title,
          });
          if (closed) {
            showToast('Tab Closed');
            await loadBrowserData(query, filterKind);
          }
        },
      });
      setActions(actions);
    } else if (currentEntry.kind === 'download') {
      const actions: ActionItem[] = [
        {
          id: 'open-file',
          title: 'Open Downloaded File',
          shortcut: ['↵'],
          icon: <Download size={14} />,
          onSelect: () => activateEntry(currentEntry),
        },
      ];
      if (currentEntry.filePath) {
        actions.push(
          {
            id: 'reveal-file',
            title: 'Reveal in Explorer',
            icon: <FolderOpen size={14} />,
            onSelect: () => callBridge('files.reveal', { path: currentEntry.filePath }),
          },
          {
            id: 'copy-path',
            title: 'Copy File Path',
            shortcut: ['Ctrl', 'C'],
            icon: <Copy size={14} />,
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: currentEntry.filePath });
              showToast('File Path Copied');
            },
          }
        );
      }
      if (currentEntry.url) {
        actions.push(
          {
            id: 'open-src',
            title: 'Open Source URL in Chrome',
            icon: <ExternalLink size={14} />,
            onSelect: () => callBridge('chrome.open', { url: currentEntry.url }),
          },
          {
            id: 'copy-url',
            title: 'Copy Source URL',
            icon: <Copy size={14} />,
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: currentEntry.url });
              showToast('URL Copied');
            },
          }
        );
      }
      setActions(actions);
    } else if (currentEntry.kind === 'extension') {
      setActions([
        {
          id: 'open-ext',
          title: 'Open Extension in Chrome',
          shortcut: ['↵'],
          icon: <Puzzle size={14} />,
          onSelect: () => activateEntry(currentEntry),
        },
        {
          id: 'copy-url',
          title: 'Copy Extension URL',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: currentEntry.url });
            showToast('URL Copied');
          },
        },
      ]);
    } else {
      setActions([
        {
          id: 'open',
          title: 'Open in Google Chrome',
          shortcut: ['↵'],
          icon: <ExternalLink size={14} />,
          onSelect: () => activateEntry(currentEntry),
        },
        {
          id: 'open-incognito',
          title: 'Open in Incognito Window',
          icon: <Shield size={14} />,
          onSelect: () => callBridge('chrome.openIncognito', { url: currentEntry.url }),
        },
        {
          id: 'read-url',
          title: 'Read Page Content',
          shortcut: ['Ctrl', 'I'],
          icon: <FileText size={14} />,
          onSelect: () => inspectEntryPage(currentEntry, currentEntryKey),
        },
        {
          id: 'copy-url',
          title: 'Copy URL',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: currentEntry.url });
            showToast('URL Copied');
          },
        },
        {
          id: 'copy-md',
          title: 'Copy Markdown Link',
          icon: <Link2 size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: `[${currentEntry.title}](${currentEntry.url})` });
            showToast('Markdown Link Copied');
          },
        },
      ]);
    }
  }, [
    isPageMode,
    pageContent,
    currentPageItem,
    currentEntry,
    currentEntryKey,
    activateEntry,
    inspectEntryPage,
    loadActivePage,
    loadBrowserData,
    query,
    filterKind,
    setActions,
    showToast,
  ]);

  const renderEntryIcon = (e: ChromeEntry) => {
    if (e.faviconUrl) {
      return <img src={e.faviconUrl} alt="" style={{ width: 15, height: 15, borderRadius: 3, objectFit: 'contain' }} />;
    }
    switch (e.kind) {
      case 'tab': return <AppWindow size={14} style={{ color: e.isActive ? 'var(--green)' : 'var(--accent)' }} />;
      case 'topsite': return <Star size={14} style={{ color: 'var(--yellow)' }} />;
      case 'download': return <Download size={14} style={{ color: 'var(--green)' }} />;
      case 'bookmark': return <Bookmark size={14} style={{ color: 'var(--yellow)' }} />;
      case 'extension': return <Puzzle size={14} style={{ color: 'var(--accent)' }} />;
      default: return <Clock size={14} style={{ color: 'var(--blue)' }} />;
    }
  };

  // ==================== RENDER PAGE MODE ====================
  if (isPageMode) {
    return (
      <div className="ray-split" style={{ gridTemplateColumns: '44% 56%' }}>
        <div className="ray-split-left">
          {pageLoading && !pageContent ? (
            <div className="ray-empty">
              <Globe size={28} opacity={0.45} />
              <div>Reading live Chrome page...</div>
            </div>
          ) : !pageContent || (pageContent.source === 'empty' && !pageContent.title) ? (
            <div className="ray-empty">
              <Globe size={28} opacity={0.45} />
              <div>No open Chrome window detected</div>
            </div>
          ) : (
            pageSections.map((sec) => (
              <div key={sec.label}>
                <div className="ray-section-title">{sec.label}</div>
                {sec.items.map(({ item, flatIdx }) => (
                  <div
                    key={item.id}
                    ref={(el) => { rowRefs.current[flatIdx] = el; }}
                    className={`ray-row ${flatIdx === selectedIndex ? 'is-selected' : ''}`}
                    onMouseMove={(e) => selectOnHover(e, flatIdx, selectedIndex, setSelectedIndex)}
                    onClick={() => setSelectedIndex(flatIdx)}
                    onDoubleClick={() => {
                      if (item.kind === 'link' && item.url) callBridge('chrome.open', { url: item.url });
                    }}
                  >
                    <div className="ray-row-icon">
                      {item.kind === 'overview' ? <FileText size={14} style={{ color: 'var(--accent)' }} />
                        : item.kind === 'heading' ? <Hash size={14} style={{ color: 'var(--yellow)' }} />
                        : <Link2 size={14} style={{ color: 'var(--blue)' }} />}
                    </div>
                    <div className="ray-row-main">
                      <span className="ray-row-title">{item.title}</span>
                      {item.subtitle && <span className="ray-row-subtitle">{item.subtitle}</span>}
                    </div>
                  </div>
                ))}
              </div>
            ))
          )}
        </div>

        <div className="ray-split-right">
          {pageContent ? (
            <>
              <div className="ray-preview-body">
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: 8, marginBottom: 8 }}>
                  <div>
                    <div style={{ fontSize: 14, fontWeight: 600 }}>{pageContent.title || 'Untitled Page'}</div>
                    {pageContent.url && (
                      <div style={{ fontSize: 11.5, color: 'var(--blue)', wordBreak: 'break-all', marginTop: 2 }}>{pageContent.url}</div>
                    )}
                  </div>
                  <button
                    className="ray-btn"
                    style={{ height: 26, padding: '0 8px', flexShrink: 0 }}
                    onClick={() => loadActivePage(pageContent.windowHandle || 0)}
                  >
                    <RefreshCw size={12} /> Refresh
                  </button>
                </div>

                {currentPageItem?.kind === 'link' && currentPageItem.url ? (
                  <div style={{ marginTop: 12, padding: 12, borderRadius: 8, background: 'var(--fg-5)', border: '1px solid var(--fg-10)' }}>
                    <div style={{ fontSize: 12.5, fontWeight: 600, marginBottom: 4 }}>{currentPageItem.title}</div>
                    <div style={{ fontSize: 11.5, color: 'var(--color-text-secondary)', wordBreak: 'break-all' }}>{currentPageItem.url}</div>
                  </div>
                ) : (
                  <pre style={{
                    margin: '10px 0 0',
                    whiteSpace: 'pre-wrap',
                    fontFamily: 'inherit',
                    fontSize: 12.5,
                    lineHeight: 1.55,
                    color: 'var(--color-text-secondary)',
                  }}>
                    {pageContent.text || 'No readable text extracted from this page.'}
                  </pre>
                )}
              </div>

              <div className="ray-preview-meta">
                <div className="ray-info-header">Page Information ({pageContent.source})</div>
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Words / Characters</span>
                  <span>{pageContent.wordCount.toLocaleString()} / {pageContent.charCount.toLocaleString()}</span>
                </div>
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Headings / Links</span>
                  <span>{pageContent.headings.length} / {pageContent.links.length}</span>
                </div>
              </div>
            </>
          ) : (
            <div className="ray-empty">Select Overview or any link to inspect page content.</div>
          )}
        </div>
      </div>
    );
  }

  // ==================== RENDER BROWSER DATA INSPECTOR ====================
  const inspected = currentEntryKey ? inspectedContent[currentEntryKey] : undefined;

  return (
    <div className="ray-split" style={{ gridTemplateColumns: '52% 48%' }}>
      <div className="ray-split-left">
        {loading && flatEntries.length === 0 ? (
          <div className="ray-empty">
            <Globe size={28} opacity={0.45} />
            <div>Loading Chrome data...</div>
          </div>
        ) : flatEntries.length === 0 ? (
          <div className="ray-empty">
            <Globe size={28} opacity={0.45} />
            <div>No Chrome items matched "{query}"</div>
          </div>
        ) : (
          sections.map((sec) => (
            <div key={sec.label}>
              <div className="ray-section-title">{sec.label}</div>
              {sec.items.map(({ entry: e, flatIdx }) => (
                <div
                  key={`${e.kind}-${e.windowHandle ?? ''}-${e.tabIndex ?? ''}-${e.profile}-${e.url}-${flatIdx}`}
                  ref={(el) => { rowRefs.current[flatIdx] = el; }}
                  className={`ray-row ${flatIdx === selectedIndex ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, flatIdx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(flatIdx)}
                  onDoubleClick={() => activateEntry(e)}
                >
                  <div className="ray-row-icon">{renderEntryIcon(e)}</div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">{e.title}</span>
                    {(e.url || e.filePath) && (
                      <span className="ray-row-subtitle">{e.filePath || e.url}</span>
                    )}
                  </div>
                  <div className="ray-row-accessories">
                    {e.kind === 'tab' && e.isActive && <span className="ray-tag">Active</span>}
                    <span className="ray-tag">{e.profile}</span>
                  </div>
                </div>
              ))}
            </div>
          ))
        )}
      </div>

      <div className="ray-split-right">
        {currentEntry ? (
          <>
            <div className="ray-preview-body">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 10 }}>
                <div style={{
                  width: 30,
                  height: 30,
                  borderRadius: 8,
                  background: 'var(--fg-10)',
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'center',
                  flexShrink: 0,
                }}>
                  {renderEntryIcon(currentEntry)}
                </div>
                <div style={{ minWidth: 0 }}>
                  <div style={{ fontSize: 13.5, fontWeight: 600, wordBreak: 'break-word' }}>{currentEntry.title}</div>
                  <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)', textTransform: 'capitalize' }}>
                    {currentEntry.kind} · {currentEntry.profile}
                  </div>
                </div>
              </div>

              {(currentEntry.url || currentEntry.filePath) && (
                <div style={{
                  padding: '8px 10px',
                  borderRadius: 7,
                  background: 'var(--fg-5)',
                  border: '1px solid var(--fg-10)',
                  fontSize: 11.5,
                  color: 'var(--color-text-secondary)',
                  wordBreak: 'break-all',
                  marginBottom: 10,
                }}>
                  {currentEntry.filePath || currentEntry.url}
                </div>
              )}

              {currentEntry.description && (
                <div style={{ fontSize: 12.5, color: 'var(--color-text-secondary)', marginBottom: 12, lineHeight: 1.5 }}>
                  {currentEntry.description}
                </div>
              )}

              {(currentEntry.kind === 'tab' || currentEntry.url.startsWith('http')) && (
                <div style={{ marginTop: 8 }}>
                  <button
                    className="ray-btn"
                    disabled={inspectLoadingKey === currentEntryKey}
                    onClick={() => inspectEntryPage(currentEntry, currentEntryKey)}
                  >
                    <FileText size={13} />
                    {inspectLoadingKey === currentEntryKey ? 'Reading Page Content...' : 'Read Page Content'}
                  </button>

                  {inspected && (
                    <div style={{ marginTop: 12, paddingTop: 10, borderTop: '1px solid var(--color-border-separator)' }}>
                      <div style={{ fontSize: 11.5, fontWeight: 600, color: 'var(--color-text-secondary)', marginBottom: 6 }}>
                        Inside Page ({inspected.wordCount} words · {inspected.links.length} links · {inspected.source})
                      </div>
                      {inspected.headings.length > 0 && (
                        <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)', marginBottom: 8 }}>
                          {inspected.headings.slice(0, 4).map((h, i) => (
                            <div key={i}>• {h}</div>
                          ))}
                        </div>
                      )}
                      <div style={{ fontSize: 12, color: 'var(--color-text-secondary)', whiteSpace: 'pre-wrap', lineHeight: 1.5 }}>
                        {inspected.text ? inspected.text.slice(0, 1200) : 'No text extracted from this target.'}
                      </div>
                    </div>
                  )}
                </div>
              )}
            </div>

            <div className="ray-preview-meta">
              <div className="ray-info-header">Details</div>
              <div className="ray-meta-row">
                <span className="ray-meta-label">Profile</span>
                <span>{currentEntry.profile}</span>
              </div>
              {currentEntry.visitCount > 0 && (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Visits</span>
                  <span>{currentEntry.visitCount}</span>
                </div>
              )}
              {currentEntry.lastVisitAt > 0 && (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">{currentEntry.kind === 'download' ? 'Downloaded' : 'Last Visited'}</span>
                  <span>{formatVisitTime(currentEntry.lastVisitAt)}</span>
                </div>
              )}
              {currentEntry.fileSizeBytes && currentEntry.fileSizeBytes > 0 ? (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Size</span>
                  <span>{formatBytes(currentEntry.fileSizeBytes)}</span>
                </div>
              ) : null}
              {currentEntry.folder && (
                <div className="ray-meta-row">
                  <span className="ray-meta-label">Folder</span>
                  <span>{currentEntry.folder}</span>
                </div>
              )}
            </div>
          </>
        ) : (
          <div className="ray-empty">Select any tab, history item, download, bookmark or extension to inspect details.</div>
        )}
      </div>
    </div>
  );
};
