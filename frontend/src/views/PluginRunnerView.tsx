import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Copy, ExternalLink, FolderOpen, RefreshCw, Terminal } from 'lucide-react';
import { callBridge, CustomExtension, CustomExtensionCommand, ScriptRunResult } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

export interface ActivePluginSession {
  extension: CustomExtension;
  command: CustomExtensionCommand;
  argument: string;
}

interface PluginListItem {
  title: string;
  subtitle?: string;
  tag?: string;
  copy?: string;
  url?: string;
  path?: string;
}

interface Props {
  session: ActivePluginSession | null;
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

function parseListItems(stdout: string): PluginListItem[] {
  try {
    const parsed = JSON.parse(stdout.trim());
    const arr: unknown[] = Array.isArray(parsed) ? parsed : Array.isArray(parsed?.items) ? parsed.items : [parsed];
    return arr
      .filter((x: unknown): x is Record<string, unknown> => Boolean(x && typeof x === 'object'))
      .map((x: Record<string, unknown>): PluginListItem => ({
        title: String(x.title ?? x.name ?? x.label ?? ''),
        subtitle: x.subtitle != null ? String(x.subtitle) : x.description != null ? String(x.description) : undefined,
        tag: x.tag != null ? String(x.tag) : undefined,
        copy: x.copy != null ? String(x.copy) : undefined,
        url: x.url != null ? String(x.url) : undefined,
        path: x.path != null ? String(x.path) : undefined,
      }))
      .filter((x: PluginListItem) => x.title.length > 0);
  } catch {
    return [];
  }
}

export const PluginRunnerView: React.FC<Props> = ({
  session,
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [loading, setLoading] = useState(false);
  const [result, setResult] = useState<ScriptRunResult | null>(null);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const run = useCallback(async () => {
    if (!session) return;
    setLoading(true);
    try {
      const res = await callBridge<ScriptRunResult>('extensions.runCustom', {
        folderPath: session.extension.folderPath,
        command: session.command,
        argument: session.argument,
      });
      setResult(res);
    } catch (err) {
      setResult({ exitCode: 1, stdout: '', stderr: String(err), durationMs: 0 });
    } finally {
      setLoading(false);
    }
  }, [session]);

  useEffect(() => {
    run();
  }, [run]);

  const isListMode = session?.command.mode === 'list';

  const listItems = useMemo(() => {
    if (!isListMode || !result?.stdout) return [];
    const items = parseListItems(result.stdout);
    const q = query.trim().toLowerCase();
    if (!q) return items;
    return items.filter(
      (it) =>
        it.title.toLowerCase().includes(q) ||
        (it.subtitle ?? '').toLowerCase().includes(q) ||
        (it.tag ?? '').toLowerCase().includes(q),
    );
  }, [isListMode, result?.stdout, query]);

  useEffect(() => {
    if (isListMode && selectedIndex >= listItems.length) {
      setSelectedIndex(Math.max(0, listItems.length - 1));
    }
  }, [isListMode, listItems.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (!isListMode || isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [isListMode, selectedIndex]);

  const currentItem = isListMode ? listItems[selectedIndex] : undefined;

  useEffect(() => {
    const common: ActionItem[] = [
      {
        id: 'rerun',
        title: 'Re-run Plugin Command',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => run(),
      },
      ...(session?.extension.folderPath
        ? [
            {
              id: 'open-folder',
              title: 'Open Extension Folder',
              icon: <FolderOpen size={14} />,
              onSelect: () => callBridge('files.open', { path: session.extension.folderPath }),
            },
          ]
        : []),
    ];

    if (isListMode && currentItem) {
      const acts: ActionItem[] = [];
      if (currentItem.url) {
        acts.push({
          id: 'open-url',
          title: 'Open URL',
          shortcut: ['↵'],
          icon: <ExternalLink size={14} />,
          onSelect: () => callBridge('quicklinks.open', { url: currentItem.url! }),
        });
      } else if (currentItem.path) {
        acts.push({
          id: 'open-path',
          title: 'Open Path',
          shortcut: ['↵'],
          icon: <FolderOpen size={14} />,
          onSelect: () => callBridge('files.open', { path: currentItem.path! }),
        });
      }
      acts.push({
        id: 'copy-item',
        title: 'Copy Value',
        shortcut: acts.length === 0 ? ['↵'] : ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          const val = currentItem.copy || currentItem.url || currentItem.path || currentItem.title;
          await callBridge('clipboard.copyText', { text: val });
          showToast(`Copied: ${val.slice(0, 48)}`);
        },
      });
      setActions([...acts, ...common]);
      return;
    }

    const outText = (result?.stdout || result?.stderr || '').trim();
    setActions([
      {
        id: 'copy-out',
        title: 'Copy Output',
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          if (!outText) return;
          await callBridge('clipboard.copyText', { text: outText });
          showToast('Copied plugin output');
        },
      },
      ...common,
    ]);
  }, [isListMode, currentItem, result, session, run, setActions, showToast]);

  if (!session) {
    return (
      <div className="ray-empty">
        <Terminal size={28} opacity={0.45} />
        <div>No active plugin command</div>
      </div>
    );
  }

  if (loading && !result) {
    return (
      <div className="ray-empty">
        <Terminal size={24} opacity={0.5} />
        <div>Running {session.command.title}...</div>
      </div>
    );
  }

  if (isListMode) {
    return (
      <div className="ray-scroll">
        <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{session.extension.name} · {session.command.title}</span>
          <span style={{ fontWeight: 400, opacity: 0.6 }}>{listItems.length} items</span>
        </div>
        {listItems.length === 0 ? (
          <div className="ray-empty">
            <div>{result?.stderr ? result.stderr : 'No items returned by plugin'}</div>
          </div>
        ) : (
          listItems.map((it, idx) => (
            <div
              key={`${it.title}-${idx}`}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={async () => {
                if (it.url) await callBridge('quicklinks.open', { url: it.url });
                else if (it.path) await callBridge('files.open', { path: it.path });
                else {
                  const val = it.copy || it.title;
                  await callBridge('clipboard.copyText', { text: val });
                  showToast(`Copied: ${val.slice(0, 48)}`);
                }
              }}
            >
              <div className="ray-row-icon"><Terminal size={14} style={{ color: 'var(--green)' }} /></div>
              <div className="ray-row-main">
                <span className="ray-row-title">{it.title}</span>
                {it.subtitle && <span className="ray-row-subtitle">{it.subtitle}</span>}
              </div>
              {it.tag && <span className="ray-tag">{it.tag}</span>}
            </div>
          ))
        )}
      </div>
    );
  }

  // Formatted Output View
  let prettyOutput = (result?.stdout || '').trim();
  if (prettyOutput.startsWith('{') || prettyOutput.startsWith('[')) {
    try {
      prettyOutput = JSON.stringify(JSON.parse(prettyOutput), null, 2);
    } catch { }
  }

  return (
    <div className="ray-scroll" style={{ padding: '12px 16px', display: 'flex', flexDirection: 'column', gap: 10 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
        <div>
          <strong style={{ fontSize: 13.5 }}>{session.command.title}</strong>
          <span style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)', marginLeft: 8 }}>
            {session.extension.name} · exit {result?.exitCode ?? 0} · {result?.durationMs ?? 0}ms
          </span>
        </div>
        <button className="ray-btn" style={{ height: 24, padding: '0 9px', fontSize: 11 }} onClick={run}>
          <RefreshCw size={11} /> Re-run
        </button>
      </div>
      {prettyOutput && (
        <pre
          style={{
            margin: 0,
            padding: 12,
            borderRadius: 8,
            background: 'rgba(255,255,255,0.035)',
            border: '1px solid var(--fg-10)',
            fontFamily: 'var(--font-mono)',
            fontSize: 12,
            lineHeight: 1.5,
            whiteSpace: 'pre-wrap',
            wordBreak: 'break-word',
          }}
        >
          {prettyOutput}
        </pre>
      )}
      {result?.stderr && (
        <pre
          style={{
            margin: 0,
            padding: 12,
            borderRadius: 8,
            background: 'rgba(255, 99, 99, 0.08)',
            border: '1px solid rgba(255, 99, 99, 0.25)',
            color: 'var(--red)',
            fontFamily: 'var(--font-mono)',
            fontSize: 12,
            lineHeight: 1.5,
            whiteSpace: 'pre-wrap',
          }}
        >
          {result.stderr}
        </pre>
      )}
    </div>
  );
};
