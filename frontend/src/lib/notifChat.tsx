import React, { useEffect, useState } from 'react';
import { Bell, Copy, MessageCircle, Settings as SettingsIcon, X } from 'lucide-react';
import { callBridge } from './bridge';
import { fuzzyMatch } from './fuzzy';
import type { ExtraRootRow } from './rootExtras';

/**
 * Nova's notification chat: Windows notifications shown as chat bubbles next to Nova (host side:
 * NotificationChatService.cs, notifChat.* bridge calls). Root search can open the chat and find recent notifications.
 */

export interface ChatNotificationItem {
  id: number;
  appId: string;
  app: string;
  title: string;
  body: string;
  at: string;
  read: boolean;
}

export interface NotifChatStatus {
  enabled: boolean;
  hideBanners: boolean;
  access: string;
  running: boolean;
  count: number;
  unread: number;
  lastError: string;
  muted: { appId: string; name: string }[];
}

const str = (v: unknown, d = '') => (typeof v === 'string' ? v : d);

export function parseNotifChatStatus(raw: unknown): NotifChatStatus | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  return {
    enabled: r.enabled !== false,
    hideBanners: r.hideBanners !== false,
    access: str(r.access, 'unknown'),
    running: r.running === true,
    count: typeof r.count === 'number' ? r.count : 0,
    unread: typeof r.unread === 'number' ? r.unread : 0,
    lastError: str(r.lastError),
    muted: Array.isArray(r.muted)
      ? r.muted
          .filter((m): m is Record<string, unknown> => !!m && typeof m === 'object')
          .map((m) => ({ appId: str(m.appId), name: str(m.name) || str(m.appId) }))
      : [],
  };
}

/** Recent notifications, refreshed when the launcher gets focus (cheap: in-memory on the host). */
export function useNotifChatItems(enabled: boolean): ChatNotificationItem[] {
  const [items, setItems] = useState<ChatNotificationItem[]>([]);
  useEffect(() => {
    if (!enabled) { setItems([]); return; }
    let alive = true;
    const load = () =>
      callBridge<unknown>('notifChat.list', { limit: 60 })
        .then((raw) => { if (alive && Array.isArray(raw)) setItems(raw as ChatNotificationItem[]); })
        .catch(() => {});
    load();
    window.addEventListener('focus', load);
    return () => { alive = false; window.removeEventListener('focus', load); };
  }, [enabled]);
  return items;
}

export const notifChatEnabled = (s: Record<string, string>) => s.notifChat !== 'false';

const BG = 'linear-gradient(180deg,#A78BFA,#6D28D9)';
const badge = (icon: React.ReactNode) => <span className="ray-cmd-badge" style={{ background: BG }}>{icon}</span>;
const KW = ['notifications', 'notification', 'chat', 'nova', 'messages', 'notification center', 'התראות'];

const timeLabel = (iso: string) => {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '';
  const sameDay = d.toDateString() === new Date().toDateString();
  return sameDay ? d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : d.toLocaleDateString([], { day: 'numeric', month: 'short' });
};

export function buildNotifChatRootRows(
  q: string,
  items: ChatNotificationItem[],
  ctx: { settings: Record<string, string>; showToast: (msg: string) => void },
): ExtraRootRow[] {
  const raw = q.trim();
  if (raw.length < 2 || !notifChatEnabled(ctx.settings)) return [];
  const rows: ExtraRootRow[] = [];
  const settingsAction = {
    id: 'nc-settings',
    title: 'Notification Chat Settings',
    shortcut: ['Ctrl', ','],
    icon: <SettingsIcon size={14} />,
    onSelect: () => { callBridge('window.openSettings', { tab: 'general' }); },
  };

  const m = fuzzyMatch(raw, 'Notification Chat', KW);
  if (m) {
    const unread = items.filter((i) => !i.read).length;
    rows.push({
      id: 'notif-chat:open',
      title: 'Notification Chat',
      subtitle: `Your Windows notifications as a chat with Nova${items.length ? ` · ${items.length} recent` : ''}${unread ? ` · ${unread} new` : ''}`,
      section: 'Notifications',
      tag: 'Nova',
      score: m.score,
      icon: badge(<MessageCircle size={12} color="#fff" />),
      primaryLabel: 'Open Chat',
      onExecute: () => { callBridge('notifChat.open'); },
      extraActions: [
        {
          id: 'nc-clear',
          title: 'Clear All Notifications',
          icon: <X size={14} />,
          onSelect: () => { callBridge('notifChat.clear').then(() => ctx.showToast('Notifications cleared')).catch(() => {}); },
        },
        settingsAction,
      ],
    });
  }

  // Individual notifications: search by app, sender or text.
  for (const n of items) {
    const hay = `${n.title} ${n.body}`;
    const hit = fuzzyMatch(raw, n.title, [n.app, n.body.slice(0, 200)]) ?? (hay.toLowerCase().includes(raw.toLowerCase()) ? { score: 40 } : null);
    if (!hit) continue;
    rows.push({
      id: `notif-chat:item:${n.id}`,
      title: n.title,
      subtitle: `${n.app} · ${timeLabel(n.at)}${n.body ? ` · ${n.body.replace(/\s+/g, ' ').slice(0, 90)}` : ''}`,
      section: 'Notifications',
      tag: n.app,
      score: Math.min(hit.score, 60),
      icon: badge(<Bell size={12} color="#fff" />),
      primaryLabel: `Open ${n.app}`,
      onExecute: () => { callBridge('notifChat.openItem', { id: n.id }); },
      extraActions: [
        {
          id: 'nc-copy',
          title: 'Copy Text',
          shortcut: ['Ctrl', 'C'],
          icon: <Copy size={14} />,
          onSelect: () => {
            navigator.clipboard.writeText(n.body ? `${n.title}\n${n.body}` : n.title).then(() => ctx.showToast('Copied')).catch(() => {});
          },
        },
        {
          id: 'nc-dismiss',
          title: 'Dismiss Notification',
          icon: <X size={14} />,
          onSelect: () => { callBridge('notifChat.dismiss', { id: n.id }).then(() => ctx.showToast('Dismissed')).catch(() => {}); },
        },
        { id: 'nc-chat', title: 'Open Notification Chat', icon: <MessageCircle size={14} />, onSelect: () => { callBridge('notifChat.open'); } },
      ],
    });
    if (rows.length >= 8) break;
  }
  return rows;
}
