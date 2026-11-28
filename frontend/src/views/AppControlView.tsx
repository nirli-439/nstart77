import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import {
  Activity, AppWindow, Clock, Copy, FolderOpen, Globe, Leaf, Pause, Play,
  RefreshCw, ShieldBan, ShieldCheck, Skull, Trash2, Zap,
} from 'lucide-react';
import {
  AppControlApp, AppControlEvent, AppControlRule, AppControlSnapshot, callBridge, StartupApp,
} from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

export type AppControlTab = 'activity' | 'events' | 'rules' | 'startup';

interface Props {
  query: string;
  tab: AppControlTab;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const AppControlView: React.FC<Props> = ({
  query,
  tab,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [snapshot, setSnapshot] = useState<AppControlSnapshot | null>(null);
  const [events, setEvents] = useState<AppControlEvent[]>([]);
  const [rules, setRules] = useState<AppControlRule[]>([]);
  const [startup, setStartup] = useState<StartupApp[]>([]);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const loadSnapshot = useCallback(async () => {
    const res = await callBridge<AppControlSnapshot>('appcontrol.snapshot');
    setSnapshot(res);
  }, []);

  const loadTab = useCallback(async () => {
    if (tab === 'activity') {
      await loadSnapshot();
    } else if (tab === 'events') {
      const res = await callBridge<AppControlEvent[]>('appcontrol.events');
      setEvents(Array.isArray(res) ? res : []);
    } else if (tab === 'rules') {
      const res = await callBridge<AppControlRule[]>('appcontrol.rules');
      setRules(Array.isArray(res) ? res : []);
    } else if (tab === 'startup') {
      const res = await callBridge<StartupApp[]>('appcontrol.startup');
      setStartup(Array.isArray(res) ? res : []);
    }
  }, [tab, loadSnapshot]);

  useEffect(() => {
    loadTab();
    if (tab !== 'activity') return;
    const id = window.setInterval(loadSnapshot, 2500);
    return () => window.clearInterval(id);
  }, [tab, loadTab, loadSnapshot]);

  const filteredApps = useMemo(() => {
    const list = snapshot?.apps ?? [];
    const q = query.trim().toLowerCase();
    if (!q) return list;
    return list.filter(
      (a) =>
        a.name.toLowerCase().includes(q) ||
        a.processName.toLowerCase().includes(q) ||
        (a.company ?? '').toLowerCase().includes(q) ||
        (a.executablePath ?? '').toLowerCase().includes(q)
    );
  }, [snapshot, query]);

  const filteredEvents = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return events;
    return events.filter((e) => e.name.toLowerCase().includes(q) || (e.company ?? '').toLowerCase().includes(q));
  }, [events, query]);

  const filteredRules = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return rules;
    return rules.filter((r) => r.name.toLowerCase().includes(q) || r.executablePath.toLowerCase().includes(q));
  }, [rules, query]);

  const filteredStartup = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return startup;
    return startup.filter((s) => s.name.toLowerCase().includes(q) || s.command.toLowerCase().includes(q));
  }, [startup, query]);

  const itemCount =
    tab === 'activity' ? filteredApps.length
      : tab === 'events' ? filteredEvents.length
      : tab === 'rules' ? filteredRules.length
      : filteredStartup.length;

  useEffect(() => {
    if (selectedIndex >= itemCount) setSelectedIndex(Math.max(0, itemCount - 1));
  }, [itemCount, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const currentApp: AppControlApp | undefined = tab === 'activity' ? filteredApps[selectedIndex] : undefined;
  const currentRule: AppControlRule | undefined = tab === 'rules' ? filteredRules[selectedIndex] : undefined;
  const currentStartup: StartupApp | undefined = tab === 'startup' ? filteredStartup[selectedIndex] : undefined;

  const toggleSuspend = useCallback(async (app: AppControlApp) => {
    const method = app.isSuspended ? 'appcontrol.resume' : 'appcontrol.suspend';
    const res = await callBridge<{ ok: boolean; message: string }>(method, { pids: app.pids });
    showToast(res.message);
    await loadSnapshot();
  }, [loadSnapshot, showToast]);

  const toggleEco = useCallback(async (app: AppControlApp) => {
    const res = await callBridge<{ ok: boolean; message: string }>('appcontrol.setEcoMode', {
      pids: app.pids,
      enable: !app.isEcoMode,
    });
    showToast(res.message);
    await loadSnapshot();
  }, [loadSnapshot, showToast]);

  const toggleFirewall = useCallback(async (app: AppControlApp) => {
    if (!app.executablePath) {
      showToast('Executable path unavailable');
      return;
    }
    const res = await callBridge<{ ok: boolean; message: string }>('appcontrol.setFirewallBlock', {
      name: app.name,
      executablePath: app.executablePath,
      block: !app.isFirewallBlocked,
    });
    showToast(res.message);
    await loadSnapshot();
  }, [loadSnapshot, showToast]);

  const setPriority = useCallback(async (app: AppControlApp, priority: string) => {
    const res = await callBridge<{ ok: boolean; message: string }>('appcontrol.setPriority', {
      pids: app.pids,
      priority,
    });
    showToast(res.message);
    await loadSnapshot();
  }, [loadSnapshot, showToast]);

  const killGroup = useCallback(async (app: AppControlApp) => {
    const killed = await callBridge<number>('appcontrol.kill', { pids: app.pids });
    showToast(killed > 0 ? `Terminated ${app.name}` : 'Access denied by Windows');
    setTimeout(loadSnapshot, 180);
  }, [loadSnapshot, showToast]);

  useEffect(() => {
    if (tab === 'activity') {
      if (!currentApp) {
        setActions([
          { id: 'refresh', title: 'Refresh Telemetry', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: loadSnapshot },
        ]);
        return;
      }
      const list: ActionItem[] = [];
      if (currentApp.mainHwnd > 0) {
        list.push({
          id: 'focus',
          title: 'Focus App Window',
          shortcut: ['↵'],
          icon: <AppWindow size={14} />,
          onSelect: () => callBridge('wm.focusWindow', { hwnd: currentApp.mainHwnd }),
        });
      }
      list.push(
        {
          id: 'suspend',
          title: currentApp.isSuspended ? 'Resume App' : 'Freeze / Suspend App',
          shortcut: currentApp.mainHwnd > 0 ? ['Ctrl', 'S'] : ['↵'],
          icon: currentApp.isSuspended ? <Play size={14} /> : <Pause size={14} />,
          onSelect: () => toggleSuspend(currentApp),
        },
        {
          id: 'eco',
          title: currentApp.isEcoMode ? 'Disable Efficiency Mode' : 'Enable Efficiency Mode (EcoQoS)',
          shortcut: ['Ctrl', 'E'],
          icon: <Leaf size={14} />,
          onSelect: () => toggleEco(currentApp),
        },
        {
          id: 'fw',
          title: currentApp.isFirewallBlocked ? 'Unblock Network in Firewall' : 'Block Network in Firewall',
          shortcut: ['Ctrl', 'B'],
          icon: currentApp.isFirewallBlocked ? <ShieldCheck size={14} /> : <ShieldBan size={14} />,
          onSelect: () => toggleFirewall(currentApp),
        },
        {
          id: 'prio-high',
          title: 'Set Priority: High',
          icon: <Zap size={14} />,
          onSelect: () => setPriority(currentApp, 'High'),
        },
        {
          id: 'prio-below',
          title: 'Set Priority: Below Normal',
          icon: <Zap size={14} />,
          onSelect: () => setPriority(currentApp, 'BelowNormal'),
        },
      );
      if (currentApp.executablePath) {
        list.push(
          {
            id: 'reveal',
            title: 'Reveal Executable in Explorer',
            icon: <FolderOpen size={14} />,
            onSelect: () => callBridge('files.reveal', { path: currentApp.executablePath }),
          },
          {
            id: 'copy-path',
            title: 'Copy Executable Path',
            shortcut: ['Ctrl', 'C'],
            icon: <Copy size={14} />,
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: currentApp.executablePath });
              showToast('Path Copied');
            },
          }
        );
      }
      list.push({
        id: 'kill',
        title: `Kill ${currentApp.name} (${currentApp.processCount} proc)`,
        shortcut: ['Ctrl', 'X'],
        danger: true,
        icon: <Skull size={14} />,
        onSelect: () => killGroup(currentApp),
      });
      setActions(list);
    } else if (tab === 'rules') {
      if (!currentRule) {
        setActions([{ id: 'refresh', title: 'Refresh Rules', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: loadTab }]);
        return;
      }
      setActions([
        ...(currentRule.source === 'raycast' && currentRule.action === 'block-net'
          ? [
              {
                id: 'unblock',
                title: 'Remove Firewall Block',
                shortcut: ['↵'],
                icon: <ShieldCheck size={14} />,
                onSelect: async () => {
                  const res = await callBridge<{ ok: boolean; message: string }>('appcontrol.setFirewallBlock', {
                    name: currentRule.name,
                    executablePath: currentRule.executablePath,
                    block: false,
                  });
                  showToast(res.message);
                  await loadTab();
                },
              },
            ]
          : []),
        {
          id: 'copy',
          title: 'Copy Target Path',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: currentRule.executablePath });
            showToast('Path Copied');
          },
        },
      ]);
    } else if (tab === 'startup') {
      if (!currentStartup) {
        setActions([]);
        return;
      }
      setActions([
        {
          id: 'copy-cmd',
          title: 'Copy Startup Command',
          shortcut: ['↵'],
          icon: <Copy size={14} />,
          onSelect: async () => {
            await callBridge('clipboard.copyText', { text: currentStartup.command });
            showToast('Command Copied');
          },
        },
        {
          id: 'remove',
          title: 'Remove from Startup',
          shortcut: ['Ctrl', 'X'],
          danger: true,
          icon: <Trash2 size={14} />,
          onSelect: async () => {
            const res = await callBridge<{ ok: boolean; message: string }>('appcontrol.removeStartup', {
              location: currentStartup.location,
              name: currentStartup.name,
            });
            showToast(res.message);
            await loadTab();
          },
        },
      ]);
    } else {
      setActions([{ id: 'refresh', title: 'Refresh Events', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: loadTab }]);
    }
  }, [
    tab,
    currentApp,
    currentRule,
    currentStartup,
    loadSnapshot,
    loadTab,
    toggleSuspend,
    toggleEco,
    toggleFirewall,
    setPriority,
    killGroup,
    setActions,
    showToast,
  ]);

  return (
    <div style={{ flex: 1, display: 'flex', flexDirection: 'column', minHeight: 0 }}>
      {/* Live System Telemetry Strip */}
      <div
        style={{
          height: 30,
          padding: '0 14px',
          borderBottom: '1px solid var(--color-border-separator)',
          background: 'rgba(0,0,0,0.16)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          fontSize: 11.5,
          color: 'var(--color-text-secondary)',
          flexShrink: 0,
        }}
      >
        <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
          <span>CPU: <strong style={{ color: 'var(--color-text-primary)' }}>{snapshot?.cpuPercent ?? '—'}%</strong></span>
          <span>
            RAM:{' '}
            <strong style={{ color: 'var(--color-text-primary)' }}>
              {snapshot ? `${snapshot.memoryUsedGb} / ${snapshot.memoryTotalGb} GB (${snapshot.memoryLoadPercent}%)` : '—'}
            </strong>
          </span>
          <span>Apps: <strong style={{ color: 'var(--color-text-primary)' }}>{snapshot?.apps.length ?? '—'}</strong></span>
          <span>Connections: <strong style={{ color: 'var(--color-text-primary)' }}>{snapshot?.totalConnections ?? '—'}</strong></span>
        </div>
        <button className="ray-btn" style={{ height: 20, padding: '0 7px', fontSize: 11 }} onClick={loadTab}>
          <RefreshCw size={10} /> Refresh
        </button>
      </div>

      {/* Activity Split View */}
      {tab === 'activity' && (
        <div className="ray-split" style={{ gridTemplateColumns: '52% 48%' }}>
          <div className="ray-split-left">
            {filteredApps.length === 0 ? (
              <div className="ray-empty">
                <Activity size={26} opacity={0.45} />
                <div>No matching running apps</div>
              </div>
            ) : (
              filteredApps.map((app, idx) => (
                <div
                  key={app.key}
                  ref={(el) => { rowRefs.current[idx] = el; }}
                  className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(idx)}
                  onDoubleClick={() => app.mainHwnd > 0 && callBridge('wm.focusWindow', { hwnd: app.mainHwnd })}
                >
                  <div className="ray-row-icon">
                    {app.iconUrl ? (
                      <img src={app.iconUrl} alt="" style={{ width: 18, height: 18, borderRadius: 4, objectFit: 'contain' }} />
                    ) : (
                      <Activity size={14} style={{ color: 'var(--green)' }} />
                    )}
                  </div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">{app.name}</span>
                    {app.processCount > 1 && <span className="ray-row-subtitle">×{app.processCount}</span>}
                  </div>
                  <div className="ray-row-accessories">
                    {app.isSuspended && <span className="ray-tag" style={{ color: 'var(--yellow)' }}>Frozen</span>}
                    {app.isEcoMode && <span className="ray-tag" style={{ color: 'var(--green)' }}>Eco</span>}
                    {app.isFirewallBlocked && <span className="ray-tag" style={{ color: 'var(--red)' }}>Blocked</span>}
                    <span className="ray-tag">{app.cpuPercent}%</span>
                    <span className="ray-tag">{Math.round(app.memoryMb)} MB</span>
                  </div>
                </div>
              ))
            )}
          </div>

          <div className="ray-split-right">
            {currentApp ? (
              <>
                <div className="ray-preview-body">
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 10 }}>
                    <div style={{ width: 30, height: 30, borderRadius: 8, background: 'var(--fg-10)', display: 'flex', alignItems: 'center', justifyContent: 'center', flexShrink: 0 }}>
                      {currentApp.iconUrl ? <img src={currentApp.iconUrl} alt="" style={{ width: 20, height: 20, borderRadius: 4 }} /> : <Activity size={16} />}
                    </div>
                    <div style={{ minWidth: 0 }}>
                      <div style={{ fontSize: 13.5, fontWeight: 600 }}>{currentApp.name}</div>
                      <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)' }}>
                        {currentApp.company || currentApp.processName}
                        {currentApp.version ? ` · v${currentApp.version}` : ''}
                      </div>
                    </div>
                  </div>

                  {/* Quick Control Action Pills */}
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginBottom: 12 }}>
                    <button className="ray-btn" style={{ height: 26, fontSize: 11.5, padding: '0 9px' }} onClick={() => toggleSuspend(currentApp)}>
                      {currentApp.isSuspended ? <Play size={11} /> : <Pause size={11} />}
                      {currentApp.isSuspended ? 'Resume' : 'Freeze'}
                    </button>
                    <button className="ray-btn" style={{ height: 26, fontSize: 11.5, padding: '0 9px' }} onClick={() => toggleEco(currentApp)}>
                      <Leaf size={11} /> {currentApp.isEcoMode ? 'Un-Eco' : 'Eco Mode'}
                    </button>
                    <button className="ray-btn" style={{ height: 26, fontSize: 11.5, padding: '0 9px' }} onClick={() => toggleFirewall(currentApp)}>
                      {currentApp.isFirewallBlocked ? <ShieldCheck size={11} /> : <ShieldBan size={11} />}
                      {currentApp.isFirewallBlocked ? 'Unblock Net' : 'Block Net'}
                    </button>
                    <button
                      className="ray-btn"
                      style={{ height: 26, fontSize: 11.5, padding: '0 9px', color: 'var(--red)', borderColor: 'rgba(255,99,99,0.3)' }}
                      onClick={() => killGroup(currentApp)}
                    >
                      <Skull size={11} /> Kill
                    </button>
                  </div>

                  {currentApp.executablePath && (
                    <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', wordBreak: 'break-all', marginBottom: 10 }}>
                      {currentApp.executablePath}
                    </div>
                  )}

                  <div style={{ fontSize: 11.5, fontWeight: 600, color: 'var(--color-text-secondary)', marginBottom: 4 }}>
                    Network Connections ({currentApp.connections.length})
                  </div>
                  {currentApp.connections.length === 0 ? (
                    <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)' }}>No active TCP sockets</div>
                  ) : (
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 3 }}>
                      {currentApp.connections.slice(0, 14).map((c, i) => (
                        <div key={i} style={{ display: 'flex', justifyContent: 'space-between', fontSize: 11.5, fontFamily: 'var(--font-mono)', color: 'var(--color-text-secondary)' }}>
                          <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}>
                            <Globe size={11} style={{ color: 'var(--blue)' }} />
                            {c.remoteAddress}:{c.remotePort}
                          </span>
                          <span style={{ color: 'var(--color-text-tertiary)' }}>{c.state}</span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>

                <div className="ray-preview-meta">
                  <div className="ray-meta-row">
                    <span className="ray-meta-label">Processes / Threads</span>
                    <span>{currentApp.processCount} / {currentApp.threads}</span>
                  </div>
                  <div className="ray-meta-row">
                    <span className="ray-meta-label">CPU / Memory</span>
                    <span>{currentApp.cpuPercent}% · {currentApp.memoryMb.toFixed(1)} MB</span>
                  </div>
                  <div className="ray-meta-row">
                    <span className="ray-meta-label">Priority</span>
                    <span>{currentApp.priority}</span>
                  </div>
                </div>
              </>
            ) : (
              <div className="ray-empty">Select an app to inspect or control</div>
            )}
          </div>
        </div>
      )}

      {/* Events Tab */}
      {tab === 'events' && (
        <div className="ray-scroll">
          {filteredEvents.length === 0 ? (
            <div className="ray-empty">
              <Clock size={26} opacity={0.45} />
              <div>Process start & exit events appear here automatically</div>
            </div>
          ) : (
            filteredEvents.map((ev, idx) => (
              <div
                key={`${ev.timestamp}-${ev.pid}-${idx}`}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
              >
                <div className="ray-row-icon">
                  <Activity size={14} style={{ color: ev.kind === 'started' ? 'var(--green)' : 'var(--orange)' }} />
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{ev.name}</span>
                  <span className="ray-row-subtitle">{ev.path || ev.company || `PID ${ev.pid}`}</span>
                </div>
                <div className="ray-row-accessories">
                  <span className="ray-tag" style={{ color: ev.kind === 'started' ? 'var(--green)' : 'var(--orange)' }}>
                    {ev.kind === 'started' ? 'Started' : 'Exited'}
                  </span>
                  <span className="ray-tag">{ev.source}</span>
                  <span className="ray-type-label">{ev.timestamp > 0 ? new Date(ev.timestamp).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false }) : ''}</span>
                </div>
              </div>
            ))
          )}
        </div>
      )}

      {/* Rules Tab */}
      {tab === 'rules' && (
        <div className="ray-scroll">
          {filteredRules.length === 0 ? (
            <div className="ray-empty">
              <ShieldBan size={26} opacity={0.45} />
              <div>No Firewall or AppControl rules configured yet</div>
            </div>
          ) : (
            filteredRules.map((r, idx) => (
              <div
                key={`${r.id}-${idx}`}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
              >
                <div className="ray-row-icon">
                  <ShieldBan size={14} style={{ color: 'var(--red)' }} />
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{r.name}</span>
                  <span className="ray-row-subtitle">{r.executablePath}</span>
                </div>
                <div className="ray-row-accessories">
                  <span className="ray-tag">{r.value}</span>
                  <span className="ray-tag">{r.source}</span>
                </div>
              </div>
            ))
          )}
        </div>
      )}

      {/* Startup Tab */}
      {tab === 'startup' && (
        <div className="ray-scroll">
          {filteredStartup.length === 0 ? (
            <div className="ray-empty">No user/system login startup entries found</div>
          ) : (
            filteredStartup.map((s, idx) => (
              <div
                key={`${s.location}-${s.name}`}
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
              >
                <div className="ray-row-icon">
                  <Zap size={14} style={{ color: 'var(--yellow)' }} />
                </div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{s.name}</span>
                  <span className="ray-row-subtitle">{s.command}</span>
                </div>
                <div className="ray-row-accessories">
                  <span className="ray-tag">{s.location}</span>
                </div>
              </div>
            ))
          )}
        </div>
      )}
    </div>
  );
};
