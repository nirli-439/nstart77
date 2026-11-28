import React, { useEffect, useMemo, useState } from 'react';
import { selectOnHover } from '../lib/hoverSelect';
import {
  Activity, BookOpen, Camera, Check, Clipboard, FolderOpen, FolderSearch, Globe, HardDrive,
  Keyboard, Languages, LayoutGrid, Link2, Package, Pipette, Plus, Scissors, Search, Smile, Terminal, Timer,
} from 'lucide-react';
import { STORE_EXTENSIONS, StoreExtensionDef } from '../data/extensions';
import { BuiltinRoute } from '../data/commands';
import { callBridge, CustomExtension } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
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
    case 'chrome': return <Globe size={15} />;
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
    default: return <Terminal size={15} />;
  }
}

export const ExtensionStoreView: React.FC<Props> = ({
  query,
  extensionStates,
  localExtensions,
  onRefreshExtensions,
  onOpenRoute,
  setActions,
  showToast,
}) => {
  const [filterTab, setFilterTab] = useState<'all' | 'installed' | 'popular'>('all');
  const [selectedIdx, setSelectedIdx] = useState(0);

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
      downloads: 'Local',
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
      if (!q) return true;
      return (
        c.name.toLowerCase().includes(q) ||
        c.description.toLowerCase().includes(q) ||
        c.category.toLowerCase().includes(q)
      );
    });
  }, [localExtensions, query, filterTab, extensionStates]);

  useEffect(() => {
    if (selectedIdx >= cards.length) setSelectedIdx(Math.max(0, cards.length - 1));
  }, [cards.length, selectedIdx]);

  const toggleInstall = async (ext: StoreExtensionDef) => {
    const next = !isInstalled(ext.id);
    await callBridge('extensions.setInstalled', { id: ext.id, installed: next });
    await onRefreshExtensions();
    showToast(next ? `Installed ${ext.name}` : `Disabled ${ext.name}`);
  };

  const current = cards[selectedIdx];

  useEffect(() => {
    const base: ActionItem[] = [
      {
        id: 'create-sample',
        title: 'Create Local Custom Extension',
        icon: <Plus size={14} />,
        onSelect: async () => {
          await callBridge('extensions.createSample');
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
        title: isInstalled(current.id) ? `Uninstall ${current.name}` : `Install ${current.name}`,
        shortcut: current.openRoute && isInstalled(current.id) ? ['Ctrl', 'I'] : ['↵'],
        onSelect: () => toggleInstall(current),
      },
      ...base,
    ]);
  }, [current, extensionStates, setActions, onOpenRoute, onRefreshExtensions, showToast]);

  return (
    <div className="ray-scroll" style={{ padding: '10px 14px 14px' }}>
      {/* Store Filter Bar */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12, gap: 8 }}>
        <div style={{ display: 'inline-flex', padding: 3, borderRadius: 999, background: 'rgba(255,255,255,0.05)', border: '1px solid var(--fg-10)', gap: 2 }}>
          {(
            [
              { id: 'all', label: 'All Extensions' },
              { id: 'installed', label: 'Installed' },
              { id: 'popular', label: 'Most Popular' },
            ] as const
          ).map((t) => (
            <button
              key={t.id}
              onClick={() => setFilterTab(t.id)}
              style={{
                padding: '4px 11px',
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
            onClick={async () => {
              await callBridge('extensions.createSample');
              await onRefreshExtensions();
              showToast('Sample extension created');
            }}
          >
            <Plus size={12} /> Create Extension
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

      {/* Two-Column Store Grid */}
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
        {cards.map((ext, idx) => {
          const inst = isInstalled(ext.id);
          const selected = idx === selectedIdx;
          return (
            <div
              key={ext.id}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIdx, setSelectedIdx)}
              onClick={() => setSelectedIdx(idx)}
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
                <span style={{ marginLeft: 'auto' }}>↓ {ext.downloads}</span>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
};
