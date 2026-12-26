import React, { useEffect, useState } from 'react';
import { Copy, File, Folder, FolderOpen } from 'lucide-react';
import { callBridge, FileSearchResult } from './bridge';
import { fileScore } from './localSearch';
import type { ExtraRootRow } from './rootExtras';

/** How many matching files the main search shows; the full list is one Enter away in Search Files. */
const ROOT_FILE_LIMIT = 5;

const noFiles: FileSearchResult[] = [];

/** null means a search is pending. Never leave the previous query's files actionable. */
export function useFileRootMatches(query: string, enabled: boolean, lastIndexedAt = 0): FileSearchResult[] | null {
  const q = enabled ? query.trim() : '';
  const [state, setState] = useState<{ query: string; items: FileSearchResult[] } | null>(null);
  useEffect(() => {
    if (q.length < 2) {
      setState(null);
      return;
    }
    let cancelled = false;
    const t = window.setTimeout(async () => {
      try {
        const res = await callBridge<FileSearchResult[]>('files.search', { query: q, limit: ROOT_FILE_LIMIT });
        if (!cancelled) setState({ query: q, items: Array.isArray(res) ? res.slice(0, ROOT_FILE_LIMIT) : [] });
      } catch {
        if (!cancelled) setState({ query: q, items: noFiles });
      }
    }, 60);
    return () => {
      cancelled = true;
      window.clearTimeout(t);
    };
  }, [q, lastIndexedAt]);
  return q.length < 2 ? noFiles : state?.query === q ? state.items : null;
}

export function buildFileRootRows(
  items: FileSearchResult[],
  showToast: (msg: string) => void,
): ExtraRootRow[] {
  return items.map((f, i) => ({
    id: `file:${f.path}`,
    title: f.name,
    subtitle: f.directory,
    section: 'Results',
    tag: f.isDirectory ? 'Folder' : 'File',
    score: fileScore(f.matchKind, i),
    icon: f.isDirectory ? <Folder size={15} style={{ color: 'var(--blue)' }} /> : <File size={15} />,
    primaryLabel: f.isDirectory ? 'Open Folder' : 'Open File',
    onExecute: async () => {
      const ok = await callBridge<boolean>('files.open', { path: f.path }).catch(() => false);
      if (!ok) showToast('Could not open it. It may have been moved or deleted.');
    },
    extraActions: [
      {
        id: 'file-reveal',
        title: 'Show in Explorer',
        shortcut: ['Ctrl', 'Enter'],
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('files.reveal', { path: f.path }),
      },
      {
        id: 'file-copy-path',
        title: 'Copy Path',
        shortcut: ['Alt', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: f.path });
          showToast('Path copied');
        },
      },
    ],
  }));
}
