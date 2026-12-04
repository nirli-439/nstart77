// Root-search rows for "task ..." / "todo ..." and "event ..." / "cal ..." prefixes.
import React from 'react';
import { CalendarPlus, CheckSquare, ListTodo, Mail } from 'lucide-react';
import type { ActionItem } from '../components/ActionPanel';
import { callBridge } from './bridge';
import {
  capitalizeFirst, EVENT_PREFIX, formatDue, formatEventWhen, googleCalendarUrl, localIso, parseWhen, resolveEventTimes, TASK_PREFIX,
} from './productivity';

export interface ProductivityRow {
  id: string;
  title: string;
  subtitle?: string;
  section: string;
  tag?: string;
  score: number;
  icon: React.ReactNode;
  primaryLabel: string;
  onExecute: () => void;
  extraActions?: ActionItem[];
}

interface Ctx {
  showToast: (msg: string) => void;
  /** Clears the search box after an action. */
  resetQuery: () => void;
  /** Opens the nstart77 Tasks view. */
  openTasks: () => void;
}

type BridgeResult = { ok: boolean; message: string };

const badge = (bg: string, node: React.ReactNode) => (
  <span className="ray-cmd-badge" style={{ background: bg }}>{node}</span>
);

export function productivityIcon(kind: 'tasks' | 'ticktick' | 'gtasks' | 'gcal' | 'outlook' | 'widget'): React.ReactNode {
  switch (kind) {
    case 'tasks': return badge('linear-gradient(180deg,#F97316,#C2410C)', <ListTodo size={12} />);
    case 'ticktick': return badge('linear-gradient(180deg,#4772FA,#2848C7)', <CheckSquare size={12} />);
    case 'gtasks': return badge('linear-gradient(180deg,#4285F4,#1A57C4)', <CheckSquare size={12} />);
    case 'gcal': return badge('linear-gradient(180deg,#34A853,#1E7E34)', <CalendarPlus size={12} />);
    case 'outlook': return badge('linear-gradient(180deg,#0F78D4,#0A4F8C)', <Mail size={12} />);
    default: return badge('linear-gradient(180deg,#FACC15,#CA8A04)', <ListTodo size={12} />);
  }
}

/** Builds rows for task/event prefixes; returns [] when the query doesn't use one. */
export function buildProductivityRows(q: string, ctx: Ctx): ProductivityRow[] {
  const rows: ProductivityRow[] = [];
  const taskMatch = q.match(TASK_PREFIX);
  const eventMatch = q.match(EVENT_PREFIX);

  if (taskMatch) {
    const raw = taskMatch[1].trim();
    const p = parseWhen(raw);
    const title = capitalizeFirst(p.title || raw);
    const dueAt = p.start ? p.start.getTime() : null;
    const dueLabel = formatDue(dueAt, p.hasTime);
    const dueText = dueLabel ? ` · due ${dueLabel}` : ' · no due date';

    const addLocal = async (open: boolean) => {
      await callBridge('tasks.add', { title, dueAt: dueAt ?? 0, hasTime: p.hasTime });
      ctx.showToast(`Task added${dueLabel ? ` (due ${dueLabel})` : ''}`);
      ctx.resetQuery();
      if (open) ctx.openTasks();
    };

    rows.push(
      {
        id: 'productivity:task-local',
        title: `Add "${title}" to nstart77 Tasks`,
        subtitle: `Saved locally${dueText}`,
        section: 'Suggestions',
        tag: 'Tasks',
        score: 2700,
        icon: productivityIcon('tasks'),
        primaryLabel: 'Add Task',
        onExecute: () => addLocal(false),
        extraActions: [
          { id: 'task-add-open', title: 'Add Task & Open Task List', shortcut: ['Ctrl', 'Enter'], onSelect: () => addLocal(true) },
          { id: 'task-open-list', title: 'Open nstart77 Tasks', shortcut: ['Ctrl', 'O'], onSelect: () => ctx.openTasks() },
        ],
      },
      {
        id: 'productivity:task-ticktick',
        title: `Add "${raw}" to TickTick`,
        subtitle: 'Opens TickTick (ticktick:// quick-add link); text also copied — paste with Ctrl+V if no task appears',
        section: 'Suggestions',
        tag: 'TickTick',
        score: 2690,
        icon: productivityIcon('ticktick'),
        primaryLabel: 'Open TickTick',
        onExecute: async () => {
          // Raw text keeps words like "tomorrow 5pm" so TickTick's own smart-date parsing can use them.
          const res = await callBridge<BridgeResult>('productivity.addToTickTick', { text: raw });
          if (res?.message) ctx.showToast(res.message);
          ctx.resetQuery();
        },
        extraActions: [
          {
            id: 'ticktick-web',
            title: 'Use TickTick Web Instead (copy + open ticktick.com)',
            shortcut: ['Ctrl', 'Enter'],
            onSelect: async () => {
              const res = await callBridge<BridgeResult>('productivity.addToTickTick', { text: raw, web: true });
              if (res?.message) ctx.showToast(res.message);
              ctx.resetQuery();
            },
          },
        ],
      },
      {
        id: 'productivity:task-gtasks',
        title: `Add "${title}" to Google Tasks`,
        subtitle: `Opens tasks.google.com, title copied — click "Add a task" and press Ctrl+V${dueLabel ? ` (set due: ${dueLabel})` : ''}`,
        section: 'Suggestions',
        tag: 'Google Tasks',
        score: 2680,
        icon: productivityIcon('gtasks'),
        primaryLabel: 'Open Google Tasks',
        onExecute: async () => {
          const res = await callBridge<BridgeResult>('productivity.addToGoogleTasks', { title, dueLabel });
          if (res?.message) ctx.showToast(res.message);
          ctx.resetQuery();
        },
      },
    );
  }

  if (eventMatch) {
    const raw = eventMatch[1].trim();
    const p = parseWhen(raw);
    const title = capitalizeFirst(p.title || raw);
    const { start, end, allDay, defaulted } = resolveEventTimes(p);
    const when = formatEventWhen(start, end, allDay) + (defaulted ? ' (no time given: next hour)' : '');
    const gcalUrl = googleCalendarUrl(title, start, end, allDay, 'Added from nstart77');

    const addOutlook = async (forceIcs: boolean) => {
      const res = await callBridge<BridgeResult>('calendar.addOutlook', {
        title,
        start: localIso(start),
        end: localIso(end),
        allDay,
        details: '',
        forceIcs,
      });
      if (res?.message) ctx.showToast(res.message);
      ctx.resetQuery();
    };

    rows.push(
      {
        id: 'productivity:event-gcal',
        title: `Add "${title}" to Google Calendar`,
        subtitle: `${when} · opens a prefilled event in your browser — click Save`,
        section: 'Suggestions',
        tag: 'Google Calendar',
        score: 2700,
        icon: productivityIcon('gcal'),
        primaryLabel: 'Open in Google Calendar',
        onExecute: () => {
          callBridge('quicklinks.open', { url: gcalUrl });
          ctx.resetQuery();
        },
        extraActions: [
          {
            id: 'gcal-copy-link',
            title: 'Copy Google Calendar Link',
            shortcut: ['Ctrl', 'C'],
            onSelect: async () => {
              await callBridge('clipboard.copyText', { text: gcalUrl });
              ctx.showToast('Event link copied');
            },
          },
        ],
      },
      {
        id: 'productivity:event-outlook',
        title: `Add "${title}" to Outlook`,
        subtitle: `${when} · opens a prefilled Outlook appointment (or imports an .ics) — click Save`,
        section: 'Suggestions',
        tag: 'Outlook',
        score: 2690,
        icon: productivityIcon('outlook'),
        primaryLabel: 'Add to Outlook',
        onExecute: () => addOutlook(false),
        extraActions: [
          { id: 'outlook-ics', title: 'Open as .ics File (default calendar app)', shortcut: ['Ctrl', 'Enter'], onSelect: () => addOutlook(true) },
        ],
      },
      {
        id: 'productivity:event-task',
        title: `Add "${title}" to nstart77 Tasks`,
        subtitle: `Local reminder · due ${allDay ? formatDue(start.getTime(), false) : formatDue(start.getTime(), true)}`,
        section: 'Suggestions',
        tag: 'Tasks',
        score: 2600,
        icon: productivityIcon('tasks'),
        primaryLabel: 'Add Task',
        onExecute: async () => {
          await callBridge('tasks.add', { title, dueAt: start.getTime(), hasTime: !allDay });
          ctx.showToast('Task added');
          ctx.resetQuery();
        },
      },
    );
  }

  return rows;
}

/**
 * Inserts productivity rows at the top, but keeps an exact local title match (e.g. typing
 * "task manager" should still show the Task Manager app first).
 */
export function insertProductivityRows<T extends { title: string }>(list: T[], rows: T[], q: string): void {
  if (rows.length === 0) return;
  const ql = q.trim().toLowerCase();
  const strong = list.findIndex((r) => r.title.toLowerCase().startsWith(ql));
  const at = strong === 0 ? 1 : 0;
  list.splice(at, 0, ...rows);
}
