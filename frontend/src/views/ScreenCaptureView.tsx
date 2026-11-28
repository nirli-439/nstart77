import React, { useEffect, useMemo, useState } from 'react';
import { AppWindow, Camera, Crop, FolderOpen, Monitor } from 'lucide-react';
import { callBridge, CaptureResult } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const ScreenCaptureView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [captures, setCaptures] = useState<CaptureResult[]>([]);

  const load = async () => {
    setCaptures(await callBridge<CaptureResult[]>('capture.list'));
  };

  useEffect(() => {
    load();
  }, []);

  const modes = useMemo(
    () => [
      { id: 'area', title: 'Capture Area', subtitle: 'Drag to select any region with floating Copy/Save/Pin HUD', icon: <Crop size={14} />, method: 'capture.area' },
      { id: 'full', title: 'Capture Full Screen', subtitle: 'Snap primary monitor and open floating preview card', icon: <Monitor size={14} />, method: 'capture.fullScreen' },
      { id: 'win', title: 'Capture Active Window', subtitle: 'Snap previous foreground window and open preview card', icon: <AppWindow size={14} />, method: 'capture.activeWindow' },
    ],
    []
  );

  const filteredModes = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return modes;
    return modes.filter((m) => m.title.toLowerCase().includes(q));
  }, [modes, query]);

  const filteredCaps = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return captures;
    return captures.filter((c) => c.fileName.toLowerCase().includes(q));
  }, [captures, query]);

  const totalCount = filteredModes.length + filteredCaps.length;
  useEffect(() => {
    if (selectedIndex >= totalCount) setSelectedIndex(Math.max(0, totalCount - 1));
  }, [totalCount, selectedIndex, setSelectedIndex]);

  const selectedMode = selectedIndex < filteredModes.length ? filteredModes[selectedIndex] : null;
  const selectedCap = selectedIndex >= filteredModes.length ? filteredCaps[selectedIndex - filteredModes.length] : null;

  useEffect(() => {
    if (selectedMode) {
      setActions([
        {
          id: 'run',
          title: selectedMode.title,
          shortcut: ['↵'],
          icon: <Camera size={14} />,
          onSelect: async () => {
            await callBridge(selectedMode.method);
            await load();
          },
        },
      ]);
    } else if (selectedCap) {
      setActions([
        {
          id: 'open',
          title: 'Open Screenshot',
          shortcut: ['↵'],
          icon: <FolderOpen size={14} />,
          onSelect: () => callBridge('files.open', { path: selectedCap.path }),
        },
        {
          id: 'reveal',
          title: 'Show in Explorer',
          onSelect: () => callBridge('files.reveal', { path: selectedCap.path }),
        },
        {
          id: 'copy-path',
          title: 'Copy File Path',
          shortcut: ['Ctrl', 'C'],
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: selectedCap.path });
            showToast('Path Copied');
          },
        },
      ]);
    } else {
      setActions([]);
    }
  }, [selectedMode, selectedCap, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title">Quick Capture</div>
      {filteredModes.map((m, idx) => (
        <div
          key={m.id}
          className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
          onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
          onClick={() => setSelectedIndex(idx)}
          onDoubleClick={async () => {
            await callBridge(m.method);
            await load();
          }}
        >
          <div className="ray-row-icon">
            <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg, #38BDF8, #0369A1)' }}>
              {m.icon}
            </span>
          </div>
          <div className="ray-row-main">
            <span className="ray-row-title">{m.title}</span>
            <span className="ray-row-subtitle">{m.subtitle}</span>
          </div>
          <span className="ray-type-label">Capture</span>
        </div>
      ))}

      {filteredCaps.length > 0 && (
        <>
          <div className="ray-section-title">Recent Captures</div>
          {filteredCaps.map((c, idx) => {
            const flatIdx = filteredModes.length + idx;
            return (
              <div
                key={c.path}
                className={`ray-row ${flatIdx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, flatIdx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(flatIdx)}
                onDoubleClick={() => callBridge('files.open', { path: c.path })}
              >
                <div className="ray-row-icon">
                  <img src={c.previewUrl} alt="" style={{ width: 18, height: 18, borderRadius: 4, objectFit: 'cover' }} />
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{c.fileName}</span>
                  <span className="ray-row-subtitle">{new Date(c.createdAt).toLocaleString()}</span>
                </div>
                <span className="ray-type-label">PNG</span>
              </div>
            );
          })}
        </>
      )}
    </div>
  );
};
