import React, { useCallback, useEffect, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { Copy, EyeOff, File, Folder, FolderOpen, RefreshCw, Terminal } from 'lucide-react';
import { callBridge, FileIndexStatus, FilePreview, FileSearchResult, onBridgeEvent } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';
import { buildAiCliActions, parentFolder, useInstalledAiClis } from '../lib/devLaunch';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 ** 3) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / 1024 ** 3).toFixed(2)} GB`;
}

export const FileSearchView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [results, setResults] = useState<FileSearchResult[]>([]);
  const [preview, setPreview] = useState<FilePreview | null>(null);
  const [loading, setLoading] = useState(false);
  const [indexStatus, setIndexStatus] = useState<FileIndexStatus | null>(null);
  const aiClis = useInstalledAiClis();
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);
  const wasIndexingRef = useRef(false);
  const queryRef = useRef(query);
  queryRef.current = query;

  const runSearch = useCallback(async (q: string) => {
    setLoading(true);
    try {
      const res = await callBridge<FileSearchResult[]>('files.search', { query: q, limit: 60 });
      setResults(Array.isArray(res) ? res : []);
      setSelectedIndex(0);
    } finally {
      setLoading(false);
    }
  }, [setSelectedIndex]);

  useEffect(() => {
    callBridge<FileIndexStatus>('files.indexStatus').then((st) => {
      if (st) {
        setIndexStatus(st);
        wasIndexingRef.current = st.isIndexing;
      }
    }).catch(() => {});

    return onBridgeEvent<FileIndexStatus>('files:indexProgress', (st) => {
      if (!st) return;
      setIndexStatus(st);
      if (wasIndexingRef.current && !st.isIndexing) {
        runSearch(queryRef.current);
      }
      wasIndexingRef.current = st.isIndexing;
    });
  }, [runSearch]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  useEffect(() => {
    const timer = setTimeout(() => {
      runSearch(query);
    }, 90);
    return () => clearTimeout(timer);
  }, [query, runSearch]);

  const current = results[selectedIndex];
  const currentRef = useRef<FileSearchResult | undefined>(current);
  currentRef.current = current;

  const ignoreSelectedFolder = useCallback(async (item: FileSearchResult) => {
    const target = item.isDirectory ? item.path : item.directory;
    if (!target) return;
    const res = await callBridge<{ ok: boolean; message: string }>('files.ignoreFolder', { path: target });
    showToast(res?.message || 'Folder ignored from indexing');
    await runSearch(queryRef.current);
  }, [runSearch, showToast]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key.toLowerCase() === 'i') {
        const item = currentRef.current;
        if (item) {
          e.preventDefault();
          e.stopPropagation();
          void ignoreSelectedFolder(item);
        }
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [ignoreSelectedFolder]);

  useEffect(() => {
    if (!current) {
      setPreview(null);
      return;
    }
    let cancelled = false;
    callBridge<FilePreview>('files.preview', { path: current.path }).then((p) => {
      if (!cancelled) setPreview(p);
    });
    return () => {
      cancelled = true;
    };
  }, [current?.path]);

  useEffect(() => {
    const reindexAction: ActionItem = {
      id: 'reindex',
      title: 'Reindex Home Folder Files',
      shortcut: ['Ctrl', 'R'],
      icon: <RefreshCw size={14} />,
      onSelect: async () => {
        const st = await callBridge<FileIndexStatus>('files.reindex');
        if (st) setIndexStatus(st);
        showToast('Reindexing Home folder files...');
      },
    };
    const manageIgnoredAction: ActionItem = {
      id: 'manage-ignored',
      title: 'Manage Ignored Folders...',
      icon: <EyeOff size={14} />,
      onSelect: () => callBridge('window.openSettings', { tab: 'file-search' }),
    };

    if (!current) {
      setActions([reindexAction, manageIgnoredAction]);
      return;
    }
    setActions([
      {
        id: 'open',
        title: 'Open',
        shortcut: ['↵'],
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('files.open', { path: current.path }),
      },
      {
        id: 'reveal',
        title: 'Show in Explorer',
        shortcut: ['Ctrl', 'Enter'],
        icon: <Folder size={14} />,
        onSelect: () => callBridge('files.reveal', { path: current.path }),
      },
      {
        id: 'terminal',
        title: 'Open in Terminal',
        shortcut: ['Ctrl', 'T'],
        icon: <Terminal size={14} />,
        onSelect: () => callBridge('files.terminal', { path: current.path }),
      },
      ...buildAiCliActions(current.isDirectory ? current.path : current.directory || parentFolder(current.path), aiClis, showToast, !current.isDirectory),
      {
        id: 'copy-path',
        title: 'Copy Path',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.path });
          showToast('Path Copied');
        },
      },
      {
        id: 'ignore-folder',
        title: current.isDirectory ? 'Ignore Folder from Indexing' : 'Ignore Parent Folder from Indexing',
        shortcut: ['Ctrl', 'I'],
        danger: true,
        icon: <EyeOff size={14} />,
        onSelect: () => ignoreSelectedFolder(current),
      },
      reindexAction,
      manageIgnoredAction,
    ]);
  }, [current, aiClis, ignoreSelectedFolder, setActions, showToast]);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      {indexStatus?.isIndexing ? (
        <div
          style={{
            padding: '7px 14px',
            borderBottom: '1px solid var(--border-subtle)',
            background: 'rgba(59, 130, 246, 0.08)',
            flexShrink: 0,
          }}
        >
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 11.5, marginBottom: 4 }}>
            <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
              Indexing Home folder… <strong>{indexStatus.indexedCount.toLocaleString()}</strong> files
              {indexStatus.currentFolder ? ` (${indexStatus.currentFolder})` : ''}
            </span>
            <span style={{ flexShrink: 0, color: 'var(--color-text-secondary)', fontVariantNumeric: 'tabular-nums' }}>
              {indexStatus.percent}%
            </span>
          </div>
          <div style={{ width: '100%', height: 3, borderRadius: 99, background: 'rgba(255,255,255,0.1)', overflow: 'hidden' }}>
            <div
              style={{
                width: `${Math.max(4, indexStatus.percent)}%`,
                height: '100%',
                background: 'var(--accent)',
                transition: 'width 160ms ease',
              }}
            />
          </div>
        </div>
      ) : indexStatus && (
        <div
          style={{
            padding: '4px 14px',
            borderBottom: '1px solid var(--border-subtle)',
            fontSize: 11,
            color: 'var(--color-text-secondary)',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            flexShrink: 0,
          }}
        >
          <span>{indexStatus.indexedCount.toLocaleString()} indexed items across {indexStatus.scopes.length} scope{indexStatus.scopes.length === 1 ? '' : 's'}</span>
          <button
            className="ray-btn"
            style={{ height: 20, padding: '0 7px', fontSize: 10.5 }}
            onClick={() => callBridge<FileIndexStatus>('files.reindex').then((st) => { if (st) setIndexStatus(st); })}
          >
            <RefreshCw size={10} /> Reindex
          </button>
        </div>
      )}

      <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
        <div className="ray-split-left">
          {loading && results.length === 0 ? (
            <div className="ray-empty">Searching files...</div>
          ) : results.length === 0 ? (
            <div className="ray-empty">
              {indexStatus?.isIndexing ? 'Indexing files in background...' : 'No matching files found'}
            </div>
          ) : (
            results.map((f, idx) => (
              <div
                key={f.path}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
                onDoubleClick={() => callBridge('files.open', { path: f.path })}
              >
                <div className="ray-row-icon">
                  {f.isDirectory ? <Folder size={15} style={{ color: 'var(--blue)' }} /> : <File size={15} />}
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{f.name}</span>
                  <span className="ray-row-subtitle" style={{ fontSize: 11 }}>{f.directory}</span>
                </div>
              </div>
            ))
          )}
        </div>
        <div className="ray-split-right">
          {current ? (
            <>
              <div className="ray-preview-body">
                {preview?.kind === 'image' && preview.imageUrl ? (
                  <div style={{ display: 'flex', justifyContent: 'center', alignItems: 'center', height: '100%' }}>
                    <img src={preview.imageUrl} alt={current.name} style={{ maxWidth: '100%', maxHeight: 230, borderRadius: 8 }} />
                  </div>
                ) : preview?.kind === 'text' && preview.textContent ? (
                  <pre style={{ margin: 0, whiteSpace: 'pre-wrap', wordBreak: 'break-word', fontFamily: 'var(--font-mono)', fontSize: 11.5, lineHeight: 1.5 }}>
                    {preview.textContent}
                  </pre>
                ) : (
                  <div className="ray-empty" style={{ minHeight: 160 }}>
                    {current.isDirectory ? <Folder size={38} opacity={0.45} /> : <File size={38} opacity={0.45} />}
                    <div style={{ fontSize: 13, color: 'var(--color-text-primary)', fontWeight: 500 }}>{current.name}</div>
                    <div style={{ fontSize: 11.5, wordBreak: 'break-all' }}>{current.path}</div>
                  </div>
                )}
              </div>
              <div className="ray-preview-meta">
                <div className="ray-meta-row"><span className="ray-meta-label">Name</span><span>{current.name}</span></div>
                <div className="ray-meta-row"><span className="ray-meta-label">Where</span><span style={{ maxWidth: 260, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{current.directory}</span></div>
                <div className="ray-meta-row"><span className="ray-meta-label">Size</span><span>{current.isDirectory ? 'Folder' : formatBytes(current.sizeBytes)}</span></div>
                <div className="ray-meta-row"><span className="ray-meta-label">Modified</span><span>{new Date(current.modifiedAt).toLocaleString()}</span></div>
              </div>
            </>
          ) : (
            <div className="ray-empty">Type to search local files & folders</div>
          )}
        </div>
      </div>
    </div>
  );
};
