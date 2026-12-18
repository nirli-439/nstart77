import React, { useEffect, useState } from 'react';
import { Copy, File, Folder, FolderOpen } from 'lucide-react';
import { callBridge, FileSearchResult } from './bridge';
import type { ExtraRootRow } from './rootExtras';

/** How many matching files the main search shows; the full list is one Enter away in Search Files. */
const ROOT_FILE_LIMIT = 5;

/**
 * Matching files from the local index for the main search. Asks the host once typing pauses (the index is in
 * memory, so this is cheap) and keeps the previous rows until the new ones arrive, so the list doesn't flicker.
 */
export function useFileRootMatches(query: string, enabled: boolean): { query: string; items: FileSearchResult[] } {
  const [state, setState] = useState<{ query: string; items: FileSearchResult[] }>({ query: '', items: [] });
  useEffect(() => {
    const q = query.trim();
    if (!enabled || q.length < 2) {
      setState((s) => (s.items.length ? { query: '', items: [] } : s));
      return;
    }
    let cancelled = false;
    const t = window.setTimeout(async () => {
      try {
        const res = await callBridge<FileSearchResult[]>('files.search', { query: q, limit: ROOT_FILE_LIMIT });
        if (!cancelled) setState({ query: q, items: Array.isArray(res) ? res.slice(0, ROOT_FILE_LIMIT) : [] });
      } catch {
        /* index unavailable */
      }
    }, 90);
    return () => {
      cancelled = true;
      window.clearTimeout(t);
    };
  }, [query, enabled]);
  return state;
}

export function buildFileRootRows(
  data: { query: string; items: FileSearchResult[] },
  showToast: (msg: string) => void,
): ExtraRootRow[] {
  return data.items.map((f) => ({
    id: `file:${f.path}`,
    title: f.name,
    subtitle: f.directory,
    section: 'Files',
    tag: f.isDirectory ? 'Folder' : 'File',
    score: 0,
    icon: f.isDirectory ? <Folder size={15} style={{ color: 'var(--blue)' }} /> : <File size={15} />,
    primaryLabel: f.isDirectory ? 'Open Folder' : 'Open File',
    onExecute: () => {
      void callBridge<boolean>('files.open', { path: f.path }).then((ok) => { if (!ok) showToast('Could not open it: it may have been moved or deleted'); });
    },
    extraActions: [
      {
        id: 'file-reveal',
        title: 'Show in Explorer',
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('files.reveal', { path: f.path }),
      },
      {
        id: 'file-copy-path',
        title: 'Copy Path',
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: f.path });
          showToast('Path copied');
        },
      },
    ],
  }));
}
