import React, { useEffect, useMemo, useState } from 'react';
import { Copy, FolderOpen, Play, RefreshCw, Terminal } from 'lucide-react';
import { callBridge, ScriptCommand, ScriptRunResult } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const ScriptCommandsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [scripts, setScripts] = useState<ScriptCommand[]>([]);
  const [running, setRunning] = useState(false);
  const [activeScript, setActiveScript] = useState<ScriptCommand | null>(null);
  const [argValues, setArgValues] = useState<string[]>([]);
  const [output, setOutput] = useState<ScriptRunResult | null>(null);

  const load = async () => {
    setScripts(await callBridge<ScriptCommand[]>('scripts.list'));
  };

  useEffect(() => {
    load();
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return scripts;
    return scripts.filter((s) => s.title.toLowerCase().includes(q) || s.packageName.toLowerCase().includes(q));
  }, [scripts, query]);

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  const current = filtered[selectedIndex];

  const runScript = async (s: ScriptCommand, args: string[]) => {
    setActiveScript(s);
    setRunning(true);
    try {
      const res = await callBridge<ScriptRunResult>('scripts.run', { path: s.path, args });
      setOutput(res);
    } finally {
      setRunning(false);
    }
  };

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'open-folder',
        title: 'Open Scripts Folder',
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('scripts.openFolder'),
      },
      {
        id: 'reload',
        title: 'Reload Script Commands',
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      {
        id: 'run',
        title: `Run ${current.title}`,
        shortcut: ['↵'],
        icon: <Play size={14} />,
        onSelect: () => {
          if (current.arguments.length > 0 && activeScript?.id !== current.id) {
            setActiveScript(current);
            setArgValues(current.arguments.map(() => ''));
            setOutput(null);
          } else {
            runScript(current, argValues);
          }
        },
      },
      ...(output
        ? [
            {
              id: 'copy-out',
              title: 'Copy Output',
              shortcut: ['Ctrl', 'C'],
              icon: <Copy size={14} />,
              onSelect: async () => {
                await callBridge('clipboard.copyText', { text: output.stdout || output.stderr });
                showToast('Output Copied');
              },
            },
          ]
        : []),
      ...base,
    ]);
  }, [current, activeScript, argValues, output, setActions, showToast]);

  if (activeScript) {
    return (
      <div className="ray-form">
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <div>
            <strong style={{ fontSize: 15 }}>{activeScript.title}</strong>
            <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)' }}>{activeScript.path}</div>
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            <button className="ray-btn" onClick={() => { setActiveScript(null); setOutput(null); }}>Back to Scripts</button>
            <button className="ray-btn primary" onClick={() => runScript(activeScript, argValues)} disabled={running}>
              {running ? 'Running...' : 'Run'}
            </button>
          </div>
        </div>

        {activeScript.arguments.length > 0 && (
          <div style={{ display: 'flex', gap: 8 }}>
            {activeScript.arguments.map((a, idx) => (
              <input
                key={a.index}
                className="ray-input"
                style={{ flex: 1 }}
                placeholder={a.placeholder}
                value={argValues[idx] ?? ''}
                onChange={(e) => {
                  const next = [...argValues];
                  next[idx] = e.target.value;
                  setArgValues(next);
                }}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') runScript(activeScript, argValues);
                }}
              />
            ))}
          </div>
        )}

        {output && (
          <div style={{ flex: 1, minHeight: 0, display: 'flex', flexDirection: 'column', gap: 6 }}>
            <div style={{ fontSize: 11.5, color: output.exitCode === 0 ? 'var(--green)' : 'var(--red)' }}>
              Exit code {output.exitCode} · {output.durationMs} ms
            </div>
            <pre
              style={{
                flex: 1,
                margin: 0,
                padding: 12,
                borderRadius: 8,
                background: 'rgba(0,0,0,0.3)',
                border: '1px solid var(--fg-10)',
                fontFamily: 'var(--font-mono)',
                fontSize: 12,
                overflow: 'auto',
                whiteSpace: 'pre-wrap',
                userSelect: 'text',
              }}
            >
              {output.stdout || output.stderr || '(No output)'}
            </pre>
          </div>
        )}
      </div>
    );
  }

  return (
    <div className="ray-scroll">
      <div style={{ padding: '4px 10px 6px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span style={{ fontSize: 11, color: 'var(--color-text-tertiary)' }}>{filtered.length} Script Commands (.ps1, .bat, .py, .js)</span>
        <button className="ray-btn" style={{ height: 24, padding: '0 8px', fontSize: 11.5 }} onClick={() => callBridge('scripts.openFolder')}>
          <FolderOpen size={12} /> Scripts Folder
        </button>
      </div>
      {filtered.map((s, idx) => (
        <div
          key={s.id}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
          onDoubleClick={() => {
            if (s.arguments.length > 0) {
              setActiveScript(s);
              setArgValues(s.arguments.map(() => ''));
            } else {
              runScript(s, []);
            }
          }}
        >
          <div className="ray-row-icon"><Terminal size={15} /></div>
          <div className="ray-row-main">
            <span className="ray-row-title">{s.title}</span>
            {s.description && <span className="ray-row-subtitle">{s.description}</span>}
          </div>
          <div className="ray-row-accessories">
            <span className="ray-tag">{s.packageName}</span>
            <span className="ray-tag accent">{s.extension}</span>
          </div>
        </div>
      ))}
    </div>
  );
};
