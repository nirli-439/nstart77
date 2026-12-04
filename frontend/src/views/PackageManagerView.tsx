import React, { useCallback, useEffect, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import {
  Copy, Download, ExternalLink, Package, RefreshCw, Shield, Trash2,
} from 'lucide-react';
import {
  callBridge, PackageItem, PackageManagerStatus,
} from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  sourceFilter: 'all' | 'winget' | 'choco';
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  onSetQuery: (q: string) => void;
  onOpenAppPacks?: () => void;
}

const POPULAR_PICKS = [
  { name: '7-Zip', query: '7zip', hint: 'Archive manager' },
  { name: 'VLC Media Player', query: 'vlc', hint: 'Video & audio player' },
  { name: 'Notepad++', query: 'notepad++', hint: 'Fast text & code editor' },
  { name: 'Git', query: 'git', hint: 'Distributed version control' },
  { name: 'Visual Studio Code', query: 'vscode', hint: 'Code editor' },
  { name: 'PowerToys', query: 'powertoys', hint: 'Windows power utilities' },
  { name: 'FFmpeg', query: 'ffmpeg', hint: 'Media converter CLI' },
  { name: 'Everything', query: 'everything', hint: 'Instant NTFS search' },
  { name: 'OBS Studio', query: 'obs studio', hint: 'Screen recording & streaming' },
  { name: 'Discord', query: 'discord', hint: 'Voice & chat' },
];

export const PackageManagerView: React.FC<Props> = ({
  query,
  sourceFilter,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
  onSetQuery,
  onOpenAppPacks,
}) => {
  const [packages, setPackages] = useState<PackageItem[]>([]);
  const [status, setStatus] = useState<PackageManagerStatus | null>(null);
  const [loading, setLoading] = useState(false);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);
  const packagesRef = useRef<PackageItem[]>([]);
  packagesRef.current = packages;

  useEffect(() => {
    callBridge<PackageManagerStatus>('packages.status').then((st) => {
      if (st) setStatus(st);
    }).catch(() => {});
  }, []);

  const runSearch = useCallback(async (q: string, src: string) => {
    const trimmed = q.trim();
    if (trimmed.length < 2) {
      setPackages([]);
      setLoading(false);
      return;
    }
    setLoading(true);
    try {
      const res = await callBridge<PackageItem[]>('packages.search', { query: trimmed, source: src, limit: 24 });
      setPackages(Array.isArray(res) ? res : []);
      setSelectedIndex(0);
    } catch {
      setPackages([]);
      showToast('Package search failed');
    } finally {
      setLoading(false);
    }
  }, [setSelectedIndex, showToast]);

  useEffect(() => {
    const t = setTimeout(() => runSearch(query, sourceFilter), 280);
    return () => clearTimeout(t);
  }, [query, sourceFilter, runSearch]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const installPkg = useCallback(async (pkg: PackageItem, asAdmin = false) => {
    const res = await callBridge<{ ok: boolean; message: string }>('packages.install', {
      manager: pkg.manager,
      id: pkg.id,
      name: pkg.name,
      asAdmin,
    });
    if (res?.message) showToast(res.message);
  }, [showToast]);

  // Ctrl+1..9 direct install
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key >= '1' && e.key <= '9') {
        const idx = parseInt(e.key, 10) - 1;
        const pkg = packagesRef.current[idx];
        if (pkg) {
          e.preventDefault();
          e.stopPropagation();
          installPkg(pkg, false);
        }
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [installPkg]);

  const trimmed = query.trim();
  const isEmptyMode = trimmed.length < 2;
  const current = packages[selectedIndex];
  const currentPick = isEmptyMode ? POPULAR_PICKS[Math.min(selectedIndex, POPULAR_PICKS.length - 1)] : null;

  useEffect(() => {
    if (isEmptyMode) {
      setActions([
        ...(currentPick
          ? [
              {
                id: 'pick-search',
                title: `Search "${currentPick.name}"`,
                shortcut: ['↵'],
                icon: <Package size={14} />,
                onSelect: () => onSetQuery(currentPick.query),
              },
            ]
          : []),
        ...(!status?.chocoAvailable
          ? [
              {
                id: 'install-choco',
                title: 'Install Chocolatey CLI',
                icon: <Download size={14} />,
                onSelect: async () => {
                  const res = await callBridge<{ ok: boolean; message: string }>('packages.installChoco');
                  if (res?.message) showToast(res.message);
                },
              },
            ]
          : []),
        ...(onOpenAppPacks
          ? [{ id: 'app-packs', title: 'Recommended App Packs', shortcut: ['Ctrl', 'P'], icon: <Package size={14} />, onSelect: onOpenAppPacks }]
          : []),
      ]);
      return;
    }

    if (!current) {
      setActions([
        {
          id: 'retry',
          title: 'Search Again',
          shortcut: ['Ctrl', 'R'],
          icon: <RefreshCw size={14} />,
          onSelect: () => runSearch(query, sourceFilter),
        },
      ]);
      return;
    }

    setActions([
      {
        id: 'install',
        title: `Install ${current.name}`,
        shortcut: ['↵'],
        icon: <Download size={14} />,
        onSelect: () => installPkg(current, false),
      },
      {
        id: 'install-admin',
        title: 'Install as Administrator',
        shortcut: ['Ctrl', 'Shift', '↵'],
        icon: <Shield size={14} />,
        onSelect: () => installPkg(current, true),
      },
      {
        id: 'copy-cmd',
        title: 'Copy Install Command',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.installCommand });
          showToast('Install command copied');
        },
      },
      {
        id: 'upgrade',
        title: 'Upgrade Package',
        shortcut: ['Ctrl', 'U'],
        icon: <RefreshCw size={14} />,
        onSelect: async () => {
          const res = await callBridge<{ ok: boolean; message: string }>('packages.upgrade', {
            manager: current.manager,
            id: current.id,
          });
          if (res?.message) showToast(res.message);
        },
      },
      {
        id: 'open-url',
        title: 'Open Package Page',
        shortcut: ['Ctrl', 'O'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: current.packageUrl }),
      },
      {
        id: 'uninstall',
        title: 'Uninstall Package',
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Trash2 size={14} />,
        onSelect: async () => {
          const res = await callBridge<{ ok: boolean; message: string }>('packages.uninstall', {
            manager: current.manager,
            id: current.id,
          });
          if (res?.message) showToast(res.message);
        },
      },
      ...(!status?.chocoAvailable
        ? [
            {
              id: 'install-choco',
              title: 'Install Chocolatey CLI',
              icon: <Download size={14} />,
              onSelect: async () => {
                const res = await callBridge<{ ok: boolean; message: string }>('packages.installChoco');
                if (res?.message) showToast(res.message);
              },
            },
          ]
        : []),
    ]);
  }, [current, currentPick, installPkg, isEmptyMode, onOpenAppPacks, onSetQuery, query, runSearch, setActions, showToast, sourceFilter, status?.chocoAvailable]);

  const badgeForSource = (src: string) => {
    const s = src.toLowerCase();
    if (s === 'chocolatey') return { label: 'Chocolatey', bg: 'rgba(139, 92, 246, 0.2)', color: '#C4B5FD' };
    if (s === 'msstore') return { label: 'MS Store', bg: 'rgba(16, 185, 129, 0.18)', color: '#6EE7B7' };
    return { label: 'Winget', bg: 'rgba(59, 130, 246, 0.2)', color: '#93C5FD' };
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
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
        <span>
          Winget: {status ? (status.wingetAvailable ? 'Ready' : 'Not found') : 'Checking...'} ·{' '}
          Chocolatey: {status ? (status.chocoAvailable ? 'Ready' : 'Web Search (auto-installs on use)') : 'Checking...'}
        </span>
        {status && !status.chocoAvailable && (
          <button
            className="ray-btn"
            style={{ height: 20, padding: '0 7px', fontSize: 10.5 }}
            onClick={() => callBridge<{ ok: boolean; message: string }>('packages.installChoco').then((r) => r?.message && showToast(r.message))}
          >
            <Download size={10} /> Install Chocolatey
          </button>
        )}
      </div>

      {isEmptyMode ? (
        <div className="ray-scroll" style={{ flex: 1, minHeight: 0 }}>
          {onOpenAppPacks && (
            <div style={{ padding: '8px 12px 0' }}>
              <button className="ray-btn primary" style={{ height: 26, padding: '0 10px', fontSize: 11.5, width: '100%', justifyContent: 'center' }} onClick={onOpenAppPacks}>
                <Package size={12} /> Recommended App Packs: install Essentials, Developer, AI Tools... in one click (Ctrl+P)
              </button>
            </div>
          )}
          <div className="ray-section-title">Popular Packages (Click or press Enter to search)</div>
          {POPULAR_PICKS.map((p, idx) => (
            <div
              key={p.query}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
              onClick={() => {
                setSelectedIndex(idx);
                onSetQuery(p.query);
              }}
            >
              <div className="ray-row-icon">
                <Package size={15} style={{ color: 'var(--purple)' }} />
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title">{p.name}</span>
                <span className="ray-row-subtitle">{p.hint}</span>
              </div>
              <div className="ray-row-accessories">
                <span className="ray-tag">Search</span>
              </div>
            </div>
          ))}
        </div>
      ) : (
        <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
          <div className="ray-split-left">
            {loading && packages.length === 0 ? (
              <div className="ray-empty">Searching Winget &amp; Chocolatey for "{trimmed}"...</div>
            ) : packages.length === 0 ? (
              <div className="ray-empty">
                <Package size={26} opacity={0.45} />
                <div>No packages found for "{trimmed}"</div>
              </div>
            ) : (
              packages.map((pkg, idx) => {
                const badge = badgeForSource(pkg.source);
                return (
                  <div
                    key={`${pkg.manager}:${pkg.id}:${idx}`}
                    ref={(el) => { rowRefs.current[idx] = el; }}
                    className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                    onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                    onClick={() => setSelectedIndex(idx)}
                    onDoubleClick={() => installPkg(pkg, false)}
                  >
                    <div className="ray-row-icon">
                      <Package size={15} style={{ color: badge.color }} />
                    </div>
                    <div className="ray-row-main">
                      <span className="ray-row-title">{pkg.name}</span>
                      <span className="ray-row-subtitle" style={{ fontSize: 11 }}>{pkg.id}</span>
                    </div>
                    <div className="ray-row-accessories">
                      <span className="ray-tag" style={{ background: badge.bg, color: badge.color }}>{badge.label}</span>
                      {idx < 9 && <span className="ray-quick-num">Ctrl+{idx + 1}</span>}
                    </div>
                  </div>
                );
              })
            )}
          </div>

          <div className="ray-split-right">
            {current ? (
              <>
                <div className="ray-preview-body" style={{ overflowY: 'auto' }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 10 }}>
                    <span className="ray-cmd-badge" style={{ background: badgeForSource(current.source).bg, color: badgeForSource(current.source).color, width: 28, height: 28 }}>
                      <Package size={15} />
                    </span>
                    <div style={{ minWidth: 0 }}>
                      <div style={{ fontSize: 14, fontWeight: 600 }}>{current.name}</div>
                      <div style={{ fontSize: 11.5, color: 'var(--color-text-secondary)' }}>{current.id}</div>
                    </div>
                  </div>
                  {current.summary && (
                    <div style={{ fontSize: 12.5, lineHeight: 1.55, color: 'var(--color-text-secondary)', marginBottom: 12 }}>
                      {current.summary}
                    </div>
                  )}
                  <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', marginBottom: 4 }}>Install Command</div>
                  <pre style={{ margin: 0, padding: '8px 10px', borderRadius: 6, background: 'rgba(255,255,255,0.05)', fontFamily: 'var(--font-mono)', fontSize: 11, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                    {current.installCommand}
                  </pre>
                </div>
                <div className="ray-preview-meta">
                  <div className="ray-meta-row"><span className="ray-meta-label">Source</span><span>{badgeForSource(current.source).label}</span></div>
                  <div className="ray-meta-row"><span className="ray-meta-label">Version</span><span>{current.version || 'Latest'}</span></div>
                  {current.author && (
                    <div className="ray-meta-row"><span className="ray-meta-label">Publisher</span><span>{current.author}</span></div>
                  )}
                  <div className="ray-meta-row"><span className="ray-meta-label">Action</span><span>Press Enter to install</span></div>
                </div>
              </>
            ) : (
              <div className="ray-empty">Select a package to inspect &amp; install</div>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
