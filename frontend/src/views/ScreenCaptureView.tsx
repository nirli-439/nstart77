import React, { useEffect, useMemo, useState } from 'react';
import { AppWindow, Camera, Copy, Crop, FileText, FolderOpen, Monitor, Sparkles, Trash2 } from 'lucide-react';
import { askAiAboutImage } from '../lib/aiCommands';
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
      { id: 'area', title: 'Capture Area (Win+Shift+S / PrtSc)', subtitle: 'Drag to snip with live dimensions, auto-copy, Pin & OCR HUD', icon: <Crop size={14} />, method: 'capture.area' },
      { id: 'ocr', title: 'Capture Area & Extract Text (OCR)', subtitle: 'Drag over any text on screen to copy it straight to clipboard', icon: <FileText size={14} />, method: 'capture.ocrArea' },
      { id: 'full', title: 'Capture Full Screen', subtitle: 'Snap primary monitor, auto-copy & open floating HUD', icon: <Monitor size={14} />, method: 'capture.fullScreen' },
      { id: 'win', title: 'Capture Active Window', subtitle: 'Snap previous foreground window & open floating HUD', icon: <AppWindow size={14} />, method: 'capture.activeWindow' },
    ],
    []
  );

  const filteredModes = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return modes;
    return modes.filter((m) => m.title.toLowerCase().includes(q) || m.subtitle.toLowerCase().includes(q));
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
          id: 'annotate',
          title: 'Mark Up & Annotate (Pen, Arrow, Text, Redact)',
          shortcut: ['↵'],
          icon: <Crop size={14} />,
          onSelect: () => callBridge('capture.annotate', { path: selectedCap.path }),
        },
        {
          id: 'copy-img',
          title: 'Copy Image to Clipboard',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('capture.copyImage', { path: selectedCap.path });
            showToast('Screenshot copied to clipboard');
          },
        },
        {
          id: 'ask-ai-img',
          title: 'Ask AI About This Screenshot',
          shortcut: ['Ctrl', 'Shift', 'A'],
          icon: <Sparkles size={14} />,
          onSelect: async () => {
            showToast(await askAiAboutImage(() => callBridge('capture.copyImage', { path: selectedCap.path })));
          },
        },
        {
          id: 'ocr-img',
          title: 'Extract & Copy Text (OCR)',
          shortcut: ['Ctrl', 'T'],
          icon: <FileText size={14} />,
          onSelect: async () => {
            showToast('Running OCR...');
            const text = await callBridge<string>('capture.ocrImage', { path: selectedCap.path });
            showToast(text ? `Copied ${text.length} chars of OCR text` : 'No text detected in screenshot');
          },
        },
        {
          id: 'open',
          title: 'Open Screenshot',
          shortcut: ['Ctrl', 'O'],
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
        {
          id: 'delete',
          title: 'Delete Screenshot',
          shortcut: ['Ctrl', 'X'],
          danger: true,
          icon: <Trash2 size={14} />,
          onSelect: async () => {
            await callBridge('capture.delete', { path: selectedCap.path });
            showToast('Screenshot deleted');
            await load();
          },
        },
      ]);
    } else {
      setActions([]);
    }
  }, [selectedMode, selectedCap, setActions, showToast]);

  return (
    <div className="ray-scroll">
      <div className="ray-section-title">Snipping Tool Replacement · Quick Capture</div>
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
            <span
              className="ray-cmd-badge"
              style={{ background: m.id === 'ocr' ? 'linear-gradient(180deg, #10B981, #047857)' : 'linear-gradient(180deg, #38BDF8, #0369A1)' }}
            >
              {m.icon}
            </span>
          </div>
          <div className="ray-row-main">
            <span className="ray-row-title">{m.title}</span>
            <span className="ray-row-subtitle">{m.subtitle}</span>
          </div>
          <span className="ray-type-label">{m.id === 'ocr' ? 'OCR' : 'Capture'}</span>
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
                onDoubleClick={async () => {
                  await callBridge('capture.copyImage', { path: c.path });
                  showToast('Screenshot copied to clipboard');
                }}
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
