import React, { useCallback, useEffect, useLayoutEffect, useReducer, useRef, useState } from 'react';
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
  const [search, setSearch] = useState<{ items: FileSearchResult[]; failed?: boolean } | null>(null);
  const [revision, refresh] = useReducer((n: number) => n + 1, 0);
  const [preview, setPreview] = useState<FilePreview | null>(null);
  const [indexStatus, setIndexStatus] = useState<FileIndexStatus | null>(null);
  const aiClis = useInstalledAiClis();
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  useEffect(() => {
    callBridge<FileIndexStatus>('files.indexStatus').then((st) => {
      if (st) setIndexStatus((latest) => latest ?? st);
    }).catch(() => {});

    return onBridgeEvent<FileIndexStatus>('files:indexProgress', (st) => {
      if (!st) return;
      setIndexStatus(st);
      if (!st.isIndexing) refresh();
    });
  }, []);

  // Invalidate the previous selection before another Enter can act on it.
  useLayoutEffect(() => {
    setSearch(null);
    setSelectedIndex(0);
    let cancelled = false;
    const timer = window.setTimeout(async () => {
      try {
        const items = await callBridge<FileSearchResult[]>('files.search', { query, limit: 60 });
        if (!cancelled) setSearch({ items: Array.isArray(items) ? items : [] });
      } catch {
        if (!cancelled) setSearch({ items: [], failed: true });
      }
    }, 90);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [query, revision, setSelectedIndex]);

  const results = search?.items ?? [];
  const index = Math.max(0, Math.min(selectedIndex, results.length - 1));
  const current = results[index];
  useLayoutEffect(() => {
    if (selectedIndex !== index) setSelectedIndex(index);
    if (!isHoverSelection()) rowRefs.current[index]?.scrollIntoView({ block: 'nearest' });
  }, [index, selectedIndex, setSelectedIndex]);

  const reindex = useCallback(async () => {
    try {
      await callBridge('files.reindex');
      showToast('Reindexing files and folders…');
    } catch {
      showToast('Could not start indexing');
    }
  }, [showToast]);

  const runFileAction = useCallback(async (method: 'files.open' | 'files.reveal' | 'files.terminal', path: string) => {
    const ok = await callBridge<boolean>(method, { path }).catch(() => false);
    if (!ok) showToast(method === 'files.terminal' ? 'Could not open Terminal' : 'Could not open this item. It may have moved or been deleted.');
  }, [showToast]);

  useLayoutEffect(() => {
    setPreview(null);
    if (!current || current.isDirectory) return;
    let cancelled = false;
    callBridge<FilePreview>('files.preview', { path: current.path }).then((p) => {
      if (!cancelled) setPreview(p);
    }).catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [current]);

  useLayoutEffect(() => {
    const reindexAction: ActionItem = {
      id: 'reindex',
      title: 'Reindex Files and Folders',
      shortcut: ['Ctrl', 'R'],
      icon: <RefreshCw size={14} />,
      onSelect: reindex,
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
        onSelect: () => runFileAction('files.open', current.path),
      },
      {
        id: 'reveal',
        title: 'Show in Explorer',
        shortcut: ['Ctrl', 'Enter'],
        icon: <Folder size={14} />,
        onSelect: () => runFileAction('files.reveal', current.path),
      },
      {
        id: 'terminal',
        title: 'Open in Terminal',
        shortcut: ['Ctrl', 'T'],
        icon: <Terminal size={14} />,
        onSelect: () => runFileAction('files.terminal', current.path),
      },
      ...buildAiCliActions(current.isDirectory ? current.path : current.directory || parentFolder(current.path), aiClis, showToast, !current.isDirectory),
      {
        id: 'copy-path',
        title: 'Copy Path',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          const ok = await callBridge<boolean>('clipboard.copyText', { text: current.path }).catch(() => false);
          showToast(ok ? 'Path copied' : 'Could not copy the path');
        },
      },
      {
        id: 'ignore-folder',
        title: current.isDirectory ? 'Ignore Folder from Indexing' : 'Ignore Parent Folder from Indexing',
        shortcut: ['Ctrl', 'I'],
        danger: true,
        icon: <EyeOff size={14} />,
        onSelect: async () => {
          const path = current.isDirectory ? current.path : current.directory;
          if (!path) return;
          const res = await callBridge<{ ok: boolean; message: string }>('files.ignoreFolder', { path }).catch(() => null);
          showToast(res?.message || (res?.ok ? 'Folder ignored' : 'Could not ignore this folder'));
          if (res?.ok) refresh();
        },
      },
      reindexAction,
      manageIgnoredAction,
    ]);
  }, [current, aiClis, runFileAction, reindex, setActions, showToast]);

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
              Indexing… <strong>{indexStatus.indexedCount.toLocaleString()}</strong> items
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
          <span title={indexStatus.scopes.join('\n')}>{indexStatus.indexedCount.toLocaleString()} items indexed in {indexStatus.scopes.length} location{indexStatus.scopes.length === 1 ? '' : 's'}</span>
          <button
            className="ray-btn"
            style={{ height: 20, padding: '0 7px', fontSize: 10.5 }}
            onClick={reindex}
          >
            <RefreshCw size={10} /> Reindex
          </button>
        </div>
      )}

      <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
        <div className="ray-split-left">
          {!search ? (
            <div className="ray-empty">Searching files...</div>
          ) : results.length === 0 ? (
            <div className="ray-empty">
              {search.failed ? (
                <>
                  File search failed.
                  <button className="ray-btn" onClick={() => refresh()}>Try again</button>
                </>
              ) : indexStatus?.isIndexing ? 'Indexing files in the background…' : 'No matching files or folders'}
              {!indexStatus?.isIndexing && <span>Press Ctrl+R to rebuild the index.</span>}
            </div>
          ) : (
            results.map((f, idx) => (
              <div
                key={f.path}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === index ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, index, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
                onDoubleClick={() => runFileAction('files.open', f.path)}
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
            <div className="ray-empty">
              {search && !indexStatus?.isIndexing ? (
                <button className="ray-btn" onClick={() => callBridge('window.openSettings', { tab: 'file-search' })}>
                  <FolderOpen size={14} /> Manage indexed folders
                </button>
              ) : 'Search local files and folders'}
            </div>
          )}
        </div>
      </div>
    </div>
  );
};
