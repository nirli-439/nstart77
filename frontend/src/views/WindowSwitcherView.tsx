import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import {
  Activity, AppWindow, LayoutGrid, Minimize2, Pin, RefreshCw, Skull, X,
} from 'lucide-react';
import { callBridge, onBridgeEvent, OpenWindow } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  trigger?: { seq: number; mode: 'default' | 'next' | 'prev' };
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  onInspectApp: (appQuery: string) => void;
}

export const WindowSwitcherView: React.FC<Props> = ({
  query,
  trigger,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
  onInspectApp,
}) => {
  const [windows, setWindows] = useState<OpenWindow[]>([]);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);
  const loadingRef = useRef(false);
  const pendingStepsRef = useRef(0);
  const pendingCommitRef = useRef(false);
  const pendingSelectIndexRef = useRef<number | null>(null);
  const queryRef = useRef(query);
  queryRef.current = query;

  const load = useCallback(async (selectMode?: 'default' | 'next' | 'prev') => {
    loadingRef.current = true;
    pendingStepsRef.current = 0;
    pendingCommitRef.current = false;
    pendingSelectIndexRef.current = null;
    try {
      const list = await callBridge<OpenWindow[]>('wm.listWindows');
      const arr = Array.isArray(list) ? list : [];
      setWindows(arr);

      let initialIdx = 0;
      if (selectMode === 'next' && arr.length > 1) initialIdx = 1;
      else if (selectMode === 'prev' && arr.length > 0) initialIdx = arr.length - 1;

      const q = queryRef.current.trim().toLowerCase();
      const matching = q
        ? arr.filter((w) => w.title.toLowerCase().includes(q) || w.processName.toLowerCase().includes(q))
        : arr;

      if (pendingSelectIndexRef.current !== null) {
        const directIdx = pendingSelectIndexRef.current;
        pendingSelectIndexRef.current = null;
        if (directIdx >= 0 && directIdx < matching.length) {
          setSelectedIndex(directIdx);
          loadingRef.current = false;
          await callBridge('wm.focusWindow', { hwnd: matching[directIdx].hwnd });
          return;
        }
      }

      if (matching.length > 0) {
        const finalIdx = (initialIdx + pendingStepsRef.current % matching.length + matching.length) % matching.length;
        setSelectedIndex(finalIdx);
        if (pendingCommitRef.current) {
          pendingCommitRef.current = false;
          pendingStepsRef.current = 0;
          loadingRef.current = false;
          await callBridge('wm.focusWindow', { hwnd: matching[finalIdx].hwnd });
          return;
        }
      } else {
        setSelectedIndex(0);
        if (pendingCommitRef.current) {
          pendingCommitRef.current = false;
          pendingStepsRef.current = 0;
          loadingRef.current = false;
          await callBridge('window.hide');
          return;
        }
      }
    } catch {
      setWindows([]);
      showToast('Failed to enumerate open windows');
      if (pendingCommitRef.current) {
        pendingCommitRef.current = false;
        await callBridge('window.hide').catch(() => {});
      }
    } finally {
      pendingStepsRef.current = 0;
      pendingCommitRef.current = false;
      pendingSelectIndexRef.current = null;
      loadingRef.current = false;
    }
  }, [setSelectedIndex, showToast]);

  const triggerSeq = trigger?.seq ?? 0;
  const triggerMode = trigger?.mode ?? 'default';

  useEffect(() => {
    load(triggerMode);
  }, [load, triggerSeq, triggerMode]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return windows;
    return windows.filter((w) => w.title.toLowerCase().includes(q) || w.processName.toLowerCase().includes(q));
  }, [windows, query]);

  const filteredRef = useRef(filtered);
  filteredRef.current = filtered;
  const selectedRef = useRef(selectedIndex);
  selectedRef.current = selectedIndex;

  useEffect(() => {
    if (selectedIndex >= filtered.length) setSelectedIndex(Math.max(0, filtered.length - 1));
  }, [filtered.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  // Listen to Alt+Tab stepper & Alt release commit from native hook
  useEffect(() => {
    const uStep = onBridgeEvent<{ delta: number }>('switcher:step', (p) => {
      const delta = p?.delta ?? 1;
      if (loadingRef.current) {
        pendingStepsRef.current += delta;
        return;
      }
      const len = filteredRef.current.length;
      if (len === 0) return;
      const nextIdx = (selectedRef.current + (delta % len) + len) % len;
      selectedRef.current = nextIdx;
      setSelectedIndex(nextIdx);
    });
    const uSelectIndex = onBridgeEvent<{ index: number }>('switcher:selectIndex', (p) => {
      const idx = p?.index ?? -1;
      if (idx < 0) return;
      if (loadingRef.current) {
        pendingSelectIndexRef.current = idx;
        return;
      }
      const win = filteredRef.current[idx];
      if (win) callBridge('wm.focusWindow', { hwnd: win.hwnd });
    });
    const uCommit = onBridgeEvent('switcher:commit', () => {
      if (loadingRef.current) {
        pendingCommitRef.current = true;
        return;
      }
      const win = filteredRef.current[selectedRef.current] ?? filteredRef.current[0];
      if (win) callBridge('wm.focusWindow', { hwnd: win.hwnd });
      else callBridge('window.hide');
    });
    return () => {
      uStep();
      uSelectIndex();
      uCommit();
    };
  }, [setSelectedIndex]);

  // Support Alt+1..9 (and Ctrl+1..9 fallback) direct window switch
  useEffect(() => {
    const getDigitIndex = (e: KeyboardEvent): number | null => {
      const m = /^(?:Digit|Numpad)([1-9])$/.exec(e.code);
      if (m) return parseInt(m[1], 10) - 1;
      if (e.key >= '1' && e.key <= '9') return parseInt(e.key, 10) - 1;
      return null;
    };
    const onKey = (e: KeyboardEvent) => {
      const isAltQuick = e.altKey && !e.ctrlKey && !e.metaKey;
      const isCtrlQuick = e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey;
      if (!isAltQuick && !isCtrlQuick) return;
      const idx = getDigitIndex(e);
      if (idx === null) return;
      const win = filteredRef.current[idx];
      if (win) {
        e.preventDefault();
        e.stopPropagation();
        callBridge('wm.focusWindow', { hwnd: win.hwnd });
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, []);

  const current = filtered[selectedIndex];

  useEffect(() => {
    if (!current) {
      setActions([
        {
          id: 'refresh',
          title: 'Refresh Open Windows',
          shortcut: ['Ctrl', 'R'],
          icon: <RefreshCw size={14} />,
          onSelect: load,
        },
      ]);
      return;
    }
    setActions([
      {
        id: 'focus',
        title: 'Switch to Window',
        shortcut: ['↵'],
        icon: <AppWindow size={14} />,
        onSelect: () => callBridge('wm.focusWindow', { hwnd: current.hwnd }),
      },
      {
        id: 'inspect-appcontrol',
        title: 'Inspect in AppControl',
        shortcut: ['Ctrl', 'I'],
        icon: <Activity size={14} />,
        onSelect: () => onInspectApp(current.processName),
      },
      {
        id: 'topmost',
        title: current.isTopmost ? 'Unpin Always on Top' : 'Pin Always on Top',
        shortcut: ['Ctrl', 'T'],
        icon: <Pin size={14} />,
        onSelect: async () => {
          const next = await callBridge<boolean>('wm.toggleTopmost', { hwnd: current.hwnd });
          showToast(next ? 'Pinned Always on Top' : 'Unpinned');
          await load();
        },
      },
      {
        id: 'minimize',
        title: 'Minimize Window',
        shortcut: ['Ctrl', 'M'],
        icon: <Minimize2 size={14} />,
        onSelect: async () => {
          await callBridge('wm.minimizeWindow', { hwnd: current.hwnd });
          showToast(`Minimized ${current.processName}`);
          await load();
        },
      },
      {
        id: 'close',
        title: 'Close Window',
        shortcut: ['Ctrl', 'W'],
        icon: <X size={14} />,
        onSelect: async () => {
          await callBridge('wm.closeWindow', { hwnd: current.hwnd });
          showToast(`Closed ${current.title}`);
          setTimeout(load, 180);
        },
      },
      {
        id: 'snap-left',
        title: 'Snap Left Half',
        icon: <LayoutGrid size={14} />,
        onSelect: () => callBridge('wm.execute', { layout: 'left-half', hwnd: current.hwnd }),
      },
      {
        id: 'snap-right',
        title: 'Snap Right Half',
        icon: <LayoutGrid size={14} />,
        onSelect: () => callBridge('wm.execute', { layout: 'right-half', hwnd: current.hwnd }),
      },
      {
        id: 'maximize',
        title: 'Maximize Window',
        icon: <LayoutGrid size={14} />,
        onSelect: () => callBridge('wm.execute', { layout: 'maximize', hwnd: current.hwnd }),
      },
      {
        id: 'kill',
        title: 'Kill Process',
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Skull size={14} />,
        onSelect: async () => {
          await callBridge('system.killProcess', { pid: current.pid });
          showToast(`Killed ${current.processName}`);
          setTimeout(load, 150);
        },
      },
    ]);
  }, [current, load, onInspectApp, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {filtered.length === 0 ? (
        <div className="ray-empty">
          <AppWindow size={28} opacity={0.45} />
          <div>No open windows found</div>
        </div>
      ) : (
        filtered.map((w, idx) => (
          <div
            key={w.hwnd}
            ref={(el) => { rowRefs.current[idx] = el; }}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => callBridge('wm.focusWindow', { hwnd: w.hwnd })}
          >
            <div className="ray-row-icon">
              {w.iconUrl ? (
                <img src={w.iconUrl} alt="" style={{ width: 18, height: 18, borderRadius: 4, objectFit: 'contain' }} />
              ) : (
                <AppWindow size={15} />
              )}
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title">{w.title}</span>
              <span className="ray-row-subtitle">{w.processName}</span>
            </div>
            <div className="ray-row-accessories">
              {w.isTopmost && <span className="ray-tag accent">Pinned</span>}
              {w.isMinimized && <span className="ray-tag">Minimized</span>}
              {w.memoryMb > 0 && <span className="ray-tag">{Math.round(w.memoryMb)} MB</span>}
              {idx < 9 && <span className="ray-quick-num">Alt+{idx + 1}</span>}
            </div>
          </div>
        ))
      )}
    </div>
  );
};
