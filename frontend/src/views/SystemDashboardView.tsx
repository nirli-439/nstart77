import React, { useCallback, useEffect, useState } from 'react';
import { BatteryCharging, Cpu, HardDrive, Monitor, Pause, Play, RefreshCw, SkipBack, SkipForward } from 'lucide-react';
import { callBridge, SystemDashboardInfo } from '../lib/bridge';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

export const SystemDashboardView: React.FC<Props> = ({ setActions, showToast }) => {
  const [info, setInfo] = useState<SystemDashboardInfo | null>(null);

  const load = useCallback(async () => {
    const res = await callBridge<SystemDashboardInfo>('system.dashboard');
    if (res) setInfo(res);
  }, []);

  useEffect(() => {
    load();
    const id = window.setInterval(load, 4000);
    return () => window.clearInterval(id);
  }, [load]);

  const sendMedia = useCallback(
    async (action: 'play-pause' | 'next' | 'prev', label: string) => {
      await callBridge('media.control', { action });
      showToast(label);
    },
    [showToast],
  );

  useEffect(() => {
    setActions([
      {
        id: 'play-pause',
        title: 'Media: Play / Pause',
        shortcut: ['↵'],
        icon: <Play size={14} />,
        onSelect: () => sendMedia('play-pause', 'Toggled Media Play/Pause'),
      },
      {
        id: 'next-track',
        title: 'Media: Next Track',
        shortcut: ['Ctrl', 'Right'],
        icon: <SkipForward size={14} />,
        onSelect: () => sendMedia('next', 'Skipped to Next Track'),
      },
      {
        id: 'prev-track',
        title: 'Media: Previous Track',
        shortcut: ['Ctrl', 'Left'],
        icon: <SkipBack size={14} />,
        onSelect: () => sendMedia('prev', 'Previous Track'),
      },
      {
        id: 'refresh',
        title: 'Refresh Telemetry',
        shortcut: ['Ctrl', 'R'],
        icon: <RefreshCw size={14} />,
        onSelect: () => load(),
      },
    ]);
  }, [sendMedia, load, setActions]);

  if (!info) {
    return (
      <div className="ray-empty">
        <Cpu size={26} opacity={0.45} />
        <div>Loading system health telemetry...</div>
      </div>
    );
  }

  return (
    <div className="ray-scroll" style={{ padding: '12px 16px', display: 'flex', flexDirection: 'column', gap: 12 }}>
      {/* Top KPI Cards */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: 10 }}>
        <div style={{ padding: 12, borderRadius: 10, background: 'rgba(255,255,255,0.04)', border: '1px solid var(--fg-10)' }}>
          <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', display: 'flex', alignItems: 'center', gap: 5 }}>
            <Cpu size={12} /> Memory (RAM)
          </div>
          <div style={{ fontSize: 20, fontWeight: 700, marginTop: 4 }}>{info.ramUsedPercent}%</div>
          <div style={{ fontSize: 11, color: 'var(--color-text-secondary)' }}>
            {info.usedRamGb} / {info.totalRamGb} GB
          </div>
          <div style={{ marginTop: 6, height: 4, borderRadius: 99, background: 'rgba(255,255,255,0.08)', overflow: 'hidden' }}>
            <div style={{ width: `${info.ramUsedPercent}%`, height: '100%', background: info.ramUsedPercent > 85 ? 'var(--red)' : 'var(--accent)' }} />
          </div>
        </div>

        <div style={{ padding: 12, borderRadius: 10, background: 'rgba(255,255,255,0.04)', border: '1px solid var(--fg-10)' }}>
          <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', display: 'flex', alignItems: 'center', gap: 5 }}>
            <Monitor size={12} /> Machine &amp; Uptime
          </div>
          <div style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>{info.uptime}</div>
          <div style={{ fontSize: 11, color: 'var(--color-text-secondary)', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
            {info.machineName} · {info.cpuCores} cores
          </div>
        </div>

        <div style={{ padding: 12, borderRadius: 10, background: 'rgba(255,255,255,0.04)', border: '1px solid var(--fg-10)' }}>
          <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', display: 'flex', alignItems: 'center', gap: 5 }}>
            <BatteryCharging size={12} /> Power
          </div>
          <div style={{ fontSize: 20, fontWeight: 700, marginTop: 4 }}>
            {info.batteryPercent != null ? `${info.batteryPercent}%` : 'AC Power'}
          </div>
          <div style={{ fontSize: 11, color: 'var(--color-text-secondary)' }}>
            {info.batteryPercent != null ? (info.batteryCharging ? 'Plugged in / Charging' : 'On Battery') : 'Desktop Workstation'}
          </div>
        </div>
      </div>

      {/* Quick Media Controls */}
      <div style={{ padding: '10px 12px', borderRadius: 10, background: 'rgba(255,255,255,0.035)', border: '1px solid var(--fg-10)', display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
        <span style={{ fontSize: 12, fontWeight: 600 }}>Media Controls</span>
        <div style={{ display: 'flex', gap: 6 }}>
          <button className="ray-btn" style={{ height: 28, padding: '0 10px' }} onClick={() => sendMedia('prev', 'Previous Track')}>
            <SkipBack size={13} /> Prev
          </button>
          <button className="ray-btn primary" style={{ height: 28, padding: '0 12px' }} onClick={() => sendMedia('play-pause', 'Toggled Play / Pause')}>
            <Play size={12} /> / <Pause size={12} /> Play / Pause
          </button>
          <button className="ray-btn" style={{ height: 28, padding: '0 10px' }} onClick={() => sendMedia('next', 'Next Track')}>
            Next <SkipForward size={13} />
          </button>
        </div>
      </div>

      {/* Disk Drives */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div style={{ fontSize: 11.5, fontWeight: 600, color: 'var(--color-text-secondary)', display: 'flex', alignItems: 'center', gap: 6 }}>
          <HardDrive size={13} /> Local Storage
        </div>
        {info.drives.map((d) => (
          <div key={d.name} style={{ padding: '9px 12px', borderRadius: 9, background: 'rgba(255,255,255,0.035)', border: '1px solid var(--fg-10)' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12, marginBottom: 5 }}>
              <strong>{d.name} ({d.label})</strong>
              <span style={{ color: 'var(--color-text-secondary)' }}>{d.freeGb} GB free of {d.totalGb} GB ({d.usedPercent}%)</span>
            </div>
            <div style={{ height: 5, borderRadius: 99, background: 'rgba(255,255,255,0.08)', overflow: 'hidden' }}>
              <div style={{ width: `${d.usedPercent}%`, height: '100%', background: d.usedPercent > 90 ? 'var(--red)' : d.usedPercent > 75 ? 'var(--yellow)' : 'var(--green)' }} />
            </div>
          </div>
        ))}
      </div>
    </div>
  );
};
