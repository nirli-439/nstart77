import React, { useCallback, useEffect, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import {
  Copy, ExternalLink, EyeOff, File, FileSpreadsheet, FileText, Film, Folder, FolderOpen,
  HardDrive, Image, Presentation, RefreshCw,
} from 'lucide-react';
import {
  callBridge, FilePreview, GoogleDriveIndexStatus, GoogleDriveItem, onBridgeEvent,
} from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  filterKind: string;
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

function renderKindIcon(item: GoogleDriveItem) {
  switch (item.kind) {
    case 'folder': return <Folder size={15} style={{ color: '#FBBF24' }} />;
    case 'doc': return <FileText size={15} style={{ color: '#4285F4' }} />;
    case 'sheet': return <FileSpreadsheet size={15} style={{ color: '#34A853' }} />;
    case 'slide': return <Presentation size={15} style={{ color: '#FBBC04' }} />;
    case 'pdf': return <FileText size={15} style={{ color: '#EF4444' }} />;
    case 'image': return <Image size={15} style={{ color: '#A855F7' }} />;
    case 'video': return <Film size={15} style={{ color: '#EC4899' }} />;
    default: return <File size={15} style={{ color: 'var(--color-text-secondary)' }} />;
  }
}

export const GoogleDriveView: React.FC<Props> = ({
  query,
  filterKind,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [results, setResults] = useState<GoogleDriveItem[]>([]);
  const [preview, setPreview] = useState<FilePreview | null>(null);
  const [webLink, setWebLink] = useState<string | null>(null);
  const [status, setStatus] = useState<GoogleDriveIndexStatus | null>(null);
  const [driveFilter, setDriveFilter] = useState<string>('all');
  const [loading, setLoading] = useState(false);

  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);
  const wasIndexingRef = useRef(false);
  const queryRef = useRef(query);
  queryRef.current = query;
  const kindRef = useRef(filterKind);
  kindRef.current = filterKind;
  const driveRef = useRef(driveFilter);
  driveRef.current = driveFilter;
  const resultsRef = useRef<GoogleDriveItem[]>([]);
  resultsRef.current = results;

  const runSearch = useCallback(async (q: string, k: string, d: string) => {
    setLoading(true);
    try {
      const res = await callBridge<GoogleDriveItem[]>('gdrive.search', { query: q, kind: k, drive: d, limit: 80 });
      setResults(Array.isArray(res) ? res : []);
      setSelectedIndex(0);
    } finally {
      setLoading(false);
    }
  }, [setSelectedIndex]);

  useEffect(() => {
    callBridge<GoogleDriveIndexStatus>('gdrive.status').then((st) => {
      if (st) {
        setStatus(st);
        wasIndexingRef.current = st.isIndexing;
      }
    }).catch(() => {});

    return onBridgeEvent<GoogleDriveIndexStatus>('gdrive:indexProgress', (st) => {
      if (!st) return;
      setStatus(st);
      if (wasIndexingRef.current && !st.isIndexing) {
        runSearch(queryRef.current, kindRef.current, driveRef.current);
      }
      wasIndexingRef.current = st.isIndexing;
    });
  }, [runSearch]);

  useEffect(() => {
    const t = setTimeout(() => {
      runSearch(query, filterKind, driveFilter);
    }, 90);
    return () => clearTimeout(t);
  }, [query, filterKind, driveFilter, runSearch]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = results[selectedIndex];
  const currentRef = useRef<GoogleDriveItem | undefined>(current);
  currentRef.current = current;

  const ignoreSelectedFolder = useCallback(async (item: GoogleDriveItem) => {
    const target = item.isDirectory ? item.path : item.directory;
    if (!target) return;
    const res = await callBridge<{ ok: boolean; message: string }>('gdrive.ignoreFolder', { path: target });
    showToast(res?.message || 'Folder ignored from Google Drive indexing');
    await runSearch(queryRef.current, kindRef.current, driveRef.current);
  }, [runSearch, showToast]);

  useEffect(() => {
    if (!current) {
      setPreview(null);
      setWebLink(null);
      return;
    }
    let cancelled = false;
    callBridge<FilePreview>('gdrive.preview', { path: current.path }).then((p) => {
      if (!cancelled) setPreview(p);
    }).catch(() => {});
    callBridge<string | null>('gdrive.resolveLink', { path: current.path }).then((url) => {
      if (!cancelled) setWebLink(url ?? null);
    }).catch(() => {});
    return () => { cancelled = true; };
  }, [current?.path]);

  // Ctrl+1..9 quick open & Ctrl+I ignore folder
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key >= '1' && e.key <= '9') {
        const idx = parseInt(e.key, 10) - 1;
        const item = resultsRef.current[idx];
        if (item) {
          e.preventDefault();
          e.stopPropagation();
          callBridge('files.open', { path: item.path });
        }
      } else if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key.toLowerCase() === 'i') {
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
    const reindexAction: ActionItem = {
      id: 'reindex-gdrive',
      title: 'Reindex Google Drive',
      shortcut: ['Ctrl', 'R'],
      icon: <RefreshCw size={14} />,
      onSelect: async () => {
        const st = await callBridge<GoogleDriveIndexStatus>('gdrive.reindex');
        if (st) setStatus(st);
        showToast('Reindexing Google Drive...');
      },
    };
    const manageIgnoredAction: ActionItem = {
      id: 'manage-ignored-gdrive',
      title: 'Manage Ignored Folders...',
      icon: <EyeOff size={14} />,
      onSelect: () => callBridge('window.openSettings', { tab: 'google-drive' }),
    };

    if (!current) {
      setActions([reindexAction, manageIgnoredAction]);
      return;
    }

    const acts: ActionItem[] = [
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
    ];

    if (webLink) {
      acts.push(
        {
          id: 'open-web',
          title: 'Open in Google Drive Web',
          shortcut: ['Ctrl', 'O'],
          icon: <ExternalLink size={14} />,
          onSelect: () => callBridge('quicklinks.open', { url: webLink }),
        },
        {
          id: 'copy-link',
          title: 'Copy Google Drive Link',
          shortcut: ['Ctrl', 'L'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: webLink });
            showToast('Drive link copied');
          },
        }
      );
    }

    acts.push(
      {
        id: 'copy-path',
        title: 'Copy Local Path',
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
      manageIgnoredAction
    );

    setActions(acts);
  }, [current, ignoreSelectedFolder, setActions, showToast, webLink]);

  const allDetectedDrives = status?.detectedDrives ?? [];
  const drives = allDetectedDrives.filter((d) => !d.ignored);

  useEffect(() => {
    if (driveFilter !== 'all' && drives.every((d) => d.accountLabel !== driveFilter)) {
      setDriveFilter('all');
    }
  }, [driveFilter, drives]);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      {status?.isIndexing ? (
        <div
          style={{
            padding: '7px 14px',
            borderBottom: '1px solid var(--border-subtle)',
            background: 'rgba(52, 168, 83, 0.08)',
            flexShrink: 0,
          }}
        >
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 11.5, marginBottom: 4 }}>
            <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
              Indexing Google Drive… <strong>{status.indexedCount.toLocaleString()}</strong> items
              {status.currentFolder ? ` (${status.currentFolder})` : ''}
            </span>
            <span style={{ flexShrink: 0, color: 'var(--color-text-secondary)', fontVariantNumeric: 'tabular-nums' }}>
              {status.percent}%
            </span>
          </div>
          <div style={{ width: '100%', height: 3, borderRadius: 99, background: 'rgba(255,255,255,0.1)', overflow: 'hidden' }}>
            <div
              style={{
                width: `${Math.max(4, status.percent)}%`,
                height: '100%',
                background: '#34A853',
                transition: 'width 160ms ease',
              }}
            />
          </div>
        </div>
      ) : (
        <div
          style={{
            padding: '4px 14px',
            borderBottom: '1px solid var(--border-subtle)',
            fontSize: 11,
            color: 'var(--color-text-secondary)',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            gap: 8,
            flexShrink: 0,
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: 6, overflow: 'hidden' }}>
            <span>
              {drives.length === 0
                ? 'No synced Google Drive detected'
                : `${(status?.indexedCount ?? 0).toLocaleString()} items across ${drives.length} drive${drives.length === 1 ? '' : 's'}`}
            </span>
            {drives.length > 1 && (
              <div style={{ display: 'flex', gap: 4, marginLeft: 4 }}>
                <button
                  className={`ray-btn ${driveFilter === 'all' ? 'primary' : ''}`}
                  style={{ height: 19, padding: '0 6px', fontSize: 10 }}
                  onClick={() => setDriveFilter('all')}
                >
                  All
                </button>
                {drives.map((d) => (
                  <button
                    key={d.rootPath}
                    className={`ray-btn ${driveFilter === d.accountLabel ? 'primary' : ''}`}
                    style={{ height: 19, padding: '0 6px', fontSize: 10 }}
                    onClick={() => setDriveFilter(d.accountLabel)}
                  >
                    {d.accountLabel.split('@')[0]}
                  </button>
                ))}
              </div>
            )}
          </div>
          <button
            className="ray-btn"
            style={{ height: 20, padding: '0 7px', fontSize: 10.5, flexShrink: 0 }}
            onClick={() => callBridge<GoogleDriveIndexStatus>('gdrive.reindex').then((st) => { if (st) setStatus(st); })}
          >
            <RefreshCw size={10} /> Reindex
          </button>
        </div>
      )}

      {drives.length === 0 && !status?.isIndexing ? (
        <div className="ray-empty" style={{ flex: 1 }}>
          <HardDrive size={30} opacity={0.45} />
          <div style={{ fontWeight: 600 }}>
            {allDetectedDrives.length > 0 ? 'All Detected Google Drives Are Ignored' : 'No Synced Google Drive Found'}
          </div>
          <div style={{ fontSize: 12, color: 'var(--color-text-secondary)', maxWidth: 420, textAlign: 'center' }}>
            {allDetectedDrives.length > 0
              ? 'Re-enable a synced drive in Settings → Google Drive to resume indexing.'
              : 'Sign in to Google Drive for Desktop so your Drive mounts locally, or add a custom Google Drive sync folder in Settings → Google Drive.'}
          </div>
          <button className="ray-btn" onClick={() => callBridge('window.openSettings', { tab: 'google-drive' })}>
            Open Google Drive Settings
          </button>
        </div>
      ) : (
        <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
          <div className="ray-split-left">
            {loading && results.length === 0 ? (
              <div className="ray-empty">Searching Google Drive...</div>
            ) : results.length === 0 ? (
              <div className="ray-empty">
                {status?.isIndexing ? 'Indexing Google Drive files in background...' : 'No matching Google Drive files'}
              </div>
            ) : (
              results.map((item, idx) => (
                <div
                  key={item.path}
                  ref={(el) => { rowRefs.current[idx] = el; }}
                  className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(idx)}
                  onDoubleClick={() => callBridge('files.open', { path: item.path })}
                >
                  <div className="ray-row-icon">{renderKindIcon(item)}</div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">{item.name}</span>
                    <span className="ray-row-subtitle" style={{ fontSize: 11 }}>{item.directory}</span>
                  </div>
                  <div className="ray-row-accessories">
                    <span className="ray-tag">{item.driveLabel.split('@')[0]}</span>
                    {idx < 9 && <span className="ray-quick-num">Ctrl+{idx + 1}</span>}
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
                    <div className="ray-empty" style={{ minHeight: 150 }}>
                      {renderKindIcon(current)}
                      <div style={{ fontSize: 13, color: 'var(--color-text-primary)', fontWeight: 500 }}>{current.name}</div>
                      <div style={{ fontSize: 11.5, wordBreak: 'break-all', textAlign: 'center' }}>{current.path}</div>
                    </div>
                  )}
                </div>
                <div className="ray-preview-meta">
                  <div className="ray-meta-row"><span className="ray-meta-label">Account</span><span>{current.driveLabel}</span></div>
                  <div className="ray-meta-row"><span className="ray-meta-label">Location</span><span>{current.section}</span></div>
                  <div className="ray-meta-row"><span className="ray-meta-label">Size</span><span>{current.isDirectory ? 'Folder' : formatBytes(current.sizeBytes)}</span></div>
                  <div className="ray-meta-row"><span className="ray-meta-label">Modified</span><span>{current.modifiedAt ? new Date(current.modifiedAt).toLocaleString() : '—'}</span></div>
                </div>
              </>
            ) : (
              <div className="ray-empty">Type to search synced Google Drive files</div>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
