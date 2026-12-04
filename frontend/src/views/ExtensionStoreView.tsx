import React, { useEffect, useMemo, useState } from 'react';
import { selectOnHover } from '../lib/hoverSelect';
import {
  Activity, BookOpen, Box, Camera, Check, Clipboard, Clock, Code2, Cpu, Download, FolderGit2, FolderOpen, FolderSearch, GitBranch, Globe, HardDrive,
  KeyRound, Keyboard, Languages, LayoutGrid, Link2, Network, Package, Pipette, Plus, Scissors, Search, Server, Smile, Terminal, Timer, Trash2, Variable, Wand2, Wrench,
} from 'lucide-react';
import { STORE_EXTENSIONS, StoreExtensionDef } from '../data/extensions';
import { BuiltinRoute } from '../data/commands';
import { callBridge, CustomExtension } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  extensionStates: Record<string, boolean>;
  localExtensions: CustomExtension[];
  onRefreshExtensions: () => Promise<void>;
  onOpenRoute: (route: BuiltinRoute) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

function renderStoreIcon(name: string) {
  switch (name) {
    case 'activity': return <Activity size={15} />;
    case 'pipette': return <Pipette size={15} />;
    case 'key': return <KeyRound size={15} />;
    case 'chrome':
    case 'globe': return <Globe size={15} />;
    case 'languages': return <Languages size={15} />;
    case 'search': return <Search size={15} color="#4285F4" />;
    case 'camera': return <Camera size={15} />;
    case 'timer': return <Timer size={15} />;
    case 'clipboard': return <Clipboard size={15} />;
    case 'book-open': return <BookOpen size={15} />;
    case 'layout-grid': return <LayoutGrid size={15} />;
    case 'scissors': return <Scissors size={15} />;
    case 'link': return <Link2 size={15} />;
    case 'folder-search': return <FolderSearch size={15} />;
    case 'hard-drive': return <HardDrive size={15} />;
    case 'package': return <Package size={15} />;
    case 'smile': return <Smile size={15} />;
    case 'keyboard': return <Keyboard size={15} />;
    case 'network': return <Network size={15} />;
    case 'code': return <Code2 size={15} />;
    case 'github': return <GitBranch size={15} />;
    case 'clock': return <Clock size={15} />;
    case 'server': return <Server size={15} />;
    case 'projects': return <FolderGit2 size={15} />;
    case 'cpu': return <Cpu size={15} />;
    case 'box': return <Box size={15} />;
    case 'variable': return <Variable size={15} />;
    case 'wand': return <Wand2 size={15} />;
    default: return <Terminal size={15} />;
  }
}

export const ExtensionStoreView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  extensionStates,
  localExtensions,
  onRefreshExtensions,
  onOpenRoute,
  setActions,
  showToast,
}) => {
  const [filterTab, setFilterTab] = useState<'all' | 'installed' | 'popular' | 'local'>('all');
  const [installBarOpen, setInstallBarOpen] = useState(false);
  const [builderOpen, setBuilderOpen] = useState(false);
  const [installUrl, setInstallUrl] = useState('');
  const [installing, setInstalling] = useState(false);
  const [bName, setBName] = useState('');
  const [bCmdTitle, setBCmdTitle] = useState('');
  const [bKind, setBKind] = useState<'shell' | 'url' | 'http' | 'script'>('shell');
  const [bMode, setBMode] = useState<'output' | 'list' | 'copy' | 'toast'>('output');
  const [bCommand, setBCommand] = useState('');
  const [bPlaceholder, setBPlaceholder] = useState('');

  const isInstalled = (id: string) => extensionStates[id] !== false;

  const cards = useMemo(() => {
    const builtInCards: (StoreExtensionDef & { isLocal?: false })[] = STORE_EXTENSIONS;
    const localCards: (StoreExtensionDef & { isLocal: true; localExt: CustomExtension })[] = localExtensions.map((le) => ({
      id: le.id,
      name: le.name,
      description: le.description || 'Local custom extension loaded from extension.json',
      author: le.author || 'You',
      category: le.category || 'Custom',
      commandCount: le.commands.length,
      downloads: le.version ? `v${le.version}` : 'Local',
      iconBg: 'linear-gradient(180deg, #10B981, #047857)',
      iconName: le.icon || 'terminal',
      isLocal: true,
      localExt: le,
    }));

    const combined = [...localCards, ...builtInCards];
    const q = query.trim().toLowerCase();
    return combined.filter((c) => {
      if (filterTab === 'installed' && !isInstalled(c.id)) return false;
      if (filterTab === 'popular' && !c.popular && !c.isLocal) return false;
      if (filterTab === 'local' && !c.isLocal) return false;
      if (!q) return true;
      return (
        c.name.toLowerCase().includes(q) ||
        c.description.toLowerCase().includes(q) ||
        c.category.toLowerCase().includes(q)
      );
    });
  }, [localExtensions, query, filterTab, extensionStates]);

  useEffect(() => {
    if (selectedIndex >= cards.length) setSelectedIndex(Math.max(0, cards.length - 1));
  }, [cards.length, selectedIndex, setSelectedIndex]);

  const toggleInstall = async (ext: StoreExtensionDef) => {
    const next = !isInstalled(ext.id);
    await callBridge('extensions.setInstalled', { id: ext.id, installed: next });
    await onRefreshExtensions();
    showToast(next ? `Installed ${ext.name}` : `Disabled ${ext.name}`);
  };

  const installTemplate = async (template: 'dev-utilities' | 'web-shortcuts' | 'system-tools', label: string) => {
    await callBridge('extensions.createSample', { template, openFolder: false });
    await onRefreshExtensions();
    showToast(`Installed "${label}" plugin pack`);
  };

  const handleInstallFromUrl = async () => {
    const trimmed = installUrl.trim();
    if (!trimmed || installing) return;
    setInstalling(true);
    try {
      const res = await callBridge<{ ok: boolean; message: string }>('extensions.installFromUrl', { url: trimmed });
      showToast(res?.message || (res?.ok ? 'Plugin installed' : 'Install failed'));
      if (res?.ok) {
        setInstallUrl('');
        setInstallBarOpen(false);
        await onRefreshExtensions();
      }
    } finally {
      setInstalling(false);
    }
  };

  const current = cards[selectedIndex];

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'install-url',
        title: 'Install Plugin from GitHub / URL...',
        icon: <Download size={14} />,
        onSelect: () => setInstallBarOpen((o) => !o),
      },
      {
        id: 'create-sample',
        title: 'Create Local Custom Extension',
        icon: <Plus size={14} />,
        onSelect: async () => {
          await callBridge('extensions.createSample', { template: 'dev-utilities', openFolder: true });
          await onRefreshExtensions();
          showToast('Created sample extension & opened folder');
        },
      },
      {
        id: 'open-folder',
        title: 'Open Extensions Folder',
        icon: <FolderOpen size={14} />,
        onSelect: () => callBridge('extensions.openFolder'),
      },
    ];
    if (!current) {
      setActions(base);
      return;
    }
    setActions([
      ...(current.openRoute && isInstalled(current.id)
        ? [
            {
              id: 'open',
              title: `Open ${current.name}`,
              shortcut: ['↵'] as string[],
              onSelect: () => onOpenRoute(current.openRoute!),
            },
          ]
        : []),
      {
        id: 'toggle',
        title: isInstalled(current.id) ? `Disable ${current.name}` : `Enable ${current.name}`,
        shortcut: current.openRoute && isInstalled(current.id) ? ['Ctrl', 'I'] : ['↵'],
        onSelect: () => toggleInstall(current),
      },
      ...(current.isLocal
        ? [
            {
              id: 'delete-local',
              title: `Delete Local Plugin "${current.name}"`,
              danger: true,
              icon: <Trash2 size={14} />,
              onSelect: async () => {
                await callBridge('extensions.deleteLocal', { id: current.id });
                await onRefreshExtensions();
                showToast(`Deleted ${current.name}`);
              },
            },
          ]
        : []),
      ...base,
    ]);
  }, [current, extensionStates, setActions, onOpenRoute, onRefreshExtensions, showToast]);

  return (
    <div className="ray-scroll" style={{ padding: '10px 14px 14px' }}>
      {/* Store Filter Bar */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 10, gap: 8, flexWrap: 'wrap' }}>
        <div style={{ display: 'inline-flex', padding: 3, borderRadius: 999, background: 'rgba(255,255,255,0.05)', border: '1px solid var(--fg-10)', gap: 2 }}>
          {(
            [
              { id: 'all', label: 'All' },
              { id: 'popular', label: 'Popular' },
              { id: 'installed', label: 'Installed' },
              { id: 'local', label: `Local (${localExtensions.length})` },
            ] as const
          ).map((t) => (
            <button
              key={t.id}
              onClick={() => setFilterTab(t.id)}
              style={{
                padding: '4px 10px',
                borderRadius: 999,
                border: 'none',
                cursor: 'pointer',
                fontSize: 11.5,
                fontWeight: 500,
                background: filterTab === t.id ? 'rgba(255,255,255,0.12)' : 'transparent',
                color: filterTab === t.id ? 'var(--color-text-primary)' : 'var(--color-text-secondary)',
              }}
            >
              {t.label}
            </button>
          ))}
        </div>

        <div style={{ display: 'flex', gap: 6 }}>
          <button
            className="ray-btn"
            style={{ height: 26, padding: '0 10px', fontSize: 11.5 }}
            onClick={() => {
              setBuilderOpen((o) => !o);
              setInstallBarOpen(false);
            }}
          >
            <Wrench size={12} /> Build Plugin
          </button>
          <button
            className="ray-btn primary"
            style={{ height: 26, padding: '0 10px', fontSize: 11.5 }}
            onClick={() => {
              setInstallBarOpen((o) => !o);
              setBuilderOpen(false);
            }}
          >
            <Download size={12} /> GitHub / URL
          </button>
          <button
            className="ray-btn"
            style={{ height: 26, padding: '0 10px', fontSize: 11.5 }}
            onClick={() => callBridge('extensions.openFolder')}
          >
            <FolderOpen size={12} /> Folder
          </button>
        </div>
      </div>

      {/* Visual Plugin Builder */}
      {builderOpen && (
        <div
          style={{
            marginBottom: 12,
            padding: 12,
            borderRadius: 10,
            background: 'rgba(255,255,255,0.045)',
            border: '1px solid var(--fg-10)',
            display: 'flex',
            flexDirection: 'column',
            gap: 8,
          }}
        >
          <div style={{ fontSize: 12, fontWeight: 600 }}>Visual Plugin Builder — No JSON Required</div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
            <input
              value={bName}
              onChange={(e) => setBName(e.target.value)}
              placeholder="Plugin Name (e.g. Docker Quick)"
              style={{ height: 28, padding: '0 9px', borderRadius: 7, border: '1px solid var(--fg-15)', background: 'rgba(0,0,0,0.28)', color: 'var(--color-text-primary)', fontSize: 12 }}
            />
            <input
              value={bCmdTitle}
              onChange={(e) => setBCmdTitle(e.target.value)}
              placeholder="Command Title (e.g. List Running Containers)"
              style={{ height: 28, padding: '0 9px', borderRadius: 7, border: '1px solid var(--fg-15)', background: 'rgba(0,0,0,0.28)', color: 'var(--color-text-primary)', fontSize: 12 }}
            />
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1.4fr', gap: 6 }}>
            <select
              value={bKind}
              onChange={(e) => setBKind(e.target.value as 'shell' | 'url' | 'http' | 'script')}
              className="ray-header-filter"
              style={{ height: 28, width: '100%' }}
            >
              <option value="shell">Kind: PowerShell (Inline)</option>
              <option value="url">Kind: Open URL</option>
              <option value="http">Kind: HTTP GET</option>
              <option value="script">Kind: Script File</option>
            </select>
            <select
              value={bMode}
              onChange={(e) => setBMode(e.target.value as 'output' | 'list' | 'copy' | 'toast')}
              className="ray-header-filter"
              style={{ height: 28, width: '100%' }}
            >
              <option value="output">Mode: Output Viewer</option>
              <option value="list">Mode: JSON List</option>
              <option value="copy">Mode: Copy Result</option>
              <option value="toast">Mode: Quick Toast</option>
            </select>
            <input
              value={bPlaceholder}
              onChange={(e) => setBPlaceholder(e.target.value)}
              placeholder="Optional input prompt (for {query})"
              style={{ height: 28, padding: '0 9px', borderRadius: 7, border: '1px solid var(--fg-15)', background: 'rgba(0,0,0,0.28)', color: 'var(--color-text-primary)', fontSize: 12 }}
            />
          </div>
          <input
            value={bCommand}
            onChange={(e) => setBCommand(e.target.value)}
            placeholder={
              bKind === 'url'
                ? 'https://example.com/search?q={query}'
                : bKind === 'http'
                  ? 'https://api.ipify.org'
                  : 'Command (supports {query} and {clipboard})'
            }
            style={{ height: 30, padding: '0 9px', borderRadius: 7, border: '1px solid var(--fg-15)', background: 'rgba(0,0,0,0.28)', color: 'var(--color-text-primary)', fontFamily: 'var(--font-mono)', fontSize: 11.5 }}
          />
          <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 6 }}>
            <button className="ray-btn" style={{ height: 26, padding: '0 10px', fontSize: 11.5 }} onClick={() => setBuilderOpen(false)}>
              Cancel
            </button>
            <button
              className="ray-btn primary"
              style={{ height: 26, padding: '0 12px', fontSize: 11.5 }}
              disabled={!bName.trim() || !bCmdTitle.trim() || !bCommand.trim()}
              onClick={async () => {
                const res = await callBridge<{ ok: boolean; message: string }>('extensions.saveCustom', {
                  name: bName.trim(),
                  description: `Custom ${bKind} plugin built in nstart77`,
                  category: 'Custom',
                  icon: 'terminal',
                  commands: [
                    {
                      id: 'cmd-1',
                      title: bCmdTitle.trim(),
                      subtitle: `${bKind} · ${bMode}`,
                      kind: bKind,
                      mode: bMode,
                      command: bCommand.trim(),
                      placeholder: bPlaceholder.trim() || undefined,
                    },
                  ],
                });
                showToast(res?.message || (res?.ok ? 'Plugin saved!' : 'Could not save plugin'));
                if (res?.ok) {
                  setBName('');
                  setBCmdTitle('');
                  setBCommand('');
                  setBPlaceholder('');
                  setBuilderOpen(false);
                  await onRefreshExtensions();
                }
              }}
            >
              Save &amp; Install Plugin
            </button>
          </div>
        </div>
      )}

      {/* GitHub / URL Plugin Installer + One-Click Starter Packs */}
      {installBarOpen && (
        <div
          style={{
            marginBottom: 12,
            padding: 10,
            borderRadius: 10,
            background: 'rgba(255,255,255,0.04)',
            border: '1px solid var(--fg-10)',
            display: 'flex',
            flexDirection: 'column',
            gap: 8,
          }}
        >
          <div style={{ display: 'flex', gap: 6 }}>
            <input
              value={installUrl}
              onChange={(e) => setInstallUrl(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  handleInstallFromUrl();
                }
              }}
              placeholder="Paste owner/repo, GitHub URL, extension.json URL, or .zip URL..."
              style={{
                flex: 1,
                height: 28,
                padding: '0 10px',
                borderRadius: 7,
                border: '1px solid var(--fg-15)',
                background: 'rgba(0,0,0,0.28)',
                color: 'var(--color-text-primary)',
                fontSize: 12,
                outline: 'none',
              }}
              autoFocus
            />
            <button
              className="ray-btn primary"
              style={{ height: 28, padding: '0 12px', fontSize: 11.5 }}
              disabled={installing || !installUrl.trim()}
              onClick={handleInstallFromUrl}
            >
              {installing ? 'Installing...' : 'Install'}
            </button>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap', fontSize: 11, color: 'var(--color-text-tertiary)' }}>
            <span>Starter Packs:</span>
            <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => installTemplate('dev-utilities', 'Dev Utilities')}>
              <Plus size={10} /> Dev Utilities (List + Output)
            </button>
            <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => installTemplate('web-shortcuts', 'Web Search Pack')}>
              <Plus size={10} /> Web Search Pack
            </button>
            <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => installTemplate('system-tools', 'Windows Power Tools')}>
              <Plus size={10} /> Windows Power Tools (Shell)
            </button>
            <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => onOpenRoute('app-packs')}>
              <Package size={10} /> Install Apps: Recommended App Packs
            </button>
          </div>
        </div>
      )}

      {/* Two-Column Store Grid */}
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
        {cards.map((ext, idx) => {
          const inst = isInstalled(ext.id);
          const selected = idx === selectedIndex;
          return (
            <div
              key={ext.id}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              style={{
                padding: '12px 13px',
                borderRadius: 10,
                background: selected ? 'rgba(255,255,255,0.075)' : 'rgba(255,255,255,0.035)',
                border: selected ? '1px solid rgba(255,255,255,0.22)' : '1px solid rgba(255,255,255,0.08)',
                display: 'flex',
                flexDirection: 'column',
                justifyContent: 'space-between',
                gap: 10,
                cursor: 'pointer',
              }}
            >
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, marginBottom: 7 }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 9, minWidth: 0 }}>
                    <span
                      className="ray-cmd-badge"
                      style={{ width: 24, height: 24, borderRadius: 6, background: ext.iconBg }}
                    >
                      {renderStoreIcon(ext.iconName)}
                    </span>
                    <strong style={{ fontSize: 13.5, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                      {ext.name}
                    </strong>
                  </div>

                  <div style={{ display: 'flex', gap: 5, flexShrink: 0 }}>
                    {inst && ext.openRoute && (
                      <button
                        className="ray-btn"
                        style={{ height: 24, padding: '0 8px', fontSize: 11 }}
                        onClick={(e) => {
                          e.stopPropagation();
                          onOpenRoute(ext.openRoute!);
                        }}
                      >
                        Open
                      </button>
                    )}
                    <button
                      className="ray-btn"
                      style={{
                        height: 24,
                        padding: '0 9px',
                        fontSize: 11,
                        background: inst ? 'rgba(89, 212, 153, 0.14)' : 'rgba(255, 255, 255, 0.08)',
                        color: inst ? 'var(--green)' : 'var(--color-text-primary)',
                        borderColor: inst ? 'rgba(89, 212, 153, 0.3)' : 'var(--fg-10)',
                      }}
                      onClick={(e) => {
                        e.stopPropagation();
                        toggleInstall(ext);
                      }}
                    >
                      {inst ? <><Check size={11} /> Installed</> : 'Install'}
                    </button>
                  </div>
                </div>

                <div
                  style={{
                    fontSize: 12,
                    color: 'var(--color-text-secondary)',
                    lineHeight: 1.45,
                    display: '-webkit-box',
                    WebkitLineClamp: 2,
                    WebkitBoxOrient: 'vertical',
                    overflow: 'hidden',
                  }}
                >
                  {ext.description}
                </div>
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: 10, fontSize: 11, color: 'var(--color-text-tertiary)' }}>
                <span>{ext.author}</span>
                <span>·</span>
                <span>{ext.commandCount} {ext.commandCount === 1 ? 'Command' : 'Commands'}</span>
                <span style={{ marginLeft: 'auto' }}>{ext.isLocal ? ext.downloads : `↓ ${ext.downloads}`}</span>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};
