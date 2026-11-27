import React, { useEffect, useRef, useState } from 'react';
import { Copy, File, Folder, FolderOpen, Terminal } from 'lucide-react';
import { callBridge, FilePreview, FileSearchResult } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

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
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  useEffect(() => {
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  useEffect(() => {
    const timer = setTimeout(async () => {
      setLoading(true);
      try {
        const res = await callBridge<FileSearchResult[]>('files.search', { query, limit: 60 });
        setResults(res);
        setSelectedIndex(0);
      } finally {
        setLoading(false);
      }
    }, 120);
    return () => clearTimeout(timer);
  }, [query, setSelectedIndex]);

  const current = results[selectedIndex];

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
    if (!current) {
      setActions([]);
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
    ]);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-split">
      <div className="ray-split-left">
        {loading && results.length === 0 ? (
          <div className="ray-empty">Searching files...</div>
        ) : results.length === 0 ? (
          <div className="ray-empty">No matching files found</div>
        ) : (
          results.map((f, idx) => (
            <div
              key={f.path}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={() => callBridge('files.open', { path: f.path })}
            >
              <div className="ray-row-icon">
                {f.isDirectory ? <Folder size={15} style={{ color: 'var(--blue)' }} /> : <File size={15} />}
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title">{f.name}</span>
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
  );
};
