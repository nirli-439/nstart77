import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CalendarClock, CheckSquare, LayoutDashboard, ListTodo, Plus, Square, Trash2, XCircle } from 'lucide-react';
import { callBridge, onBridgeEvent } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import { capitalizeFirst, formatDue, isOverdue, LocalTask, parseWhen } from '../lib/productivity';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  setQuery: (q: string) => void;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

type Row = { kind: 'add' } | { kind: 'task'; task: LocalTask };

function startOfToday(): number {
  const d = new Date();
  return new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
}

export const TasksView: React.FC<Props> = ({ query, setQuery, selectedIndex, setSelectedIndex, setActions, showToast }) => {
  const [tasks, setTasks] = useState<LocalTask[]>([]);
  const [loading, setLoading] = useState(true);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const load = useCallback(async () => {
    try {
      const list = await callBridge<LocalTask[]>('tasks.list');
      setTasks(Array.isArray(list) ? list : []);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
    return onBridgeEvent<LocalTask[]>('tasks:changed', (list) => setTasks(Array.isArray(list) ? list : []));
  }, [load]);

  const q = query.trim();
  const parsed = useMemo(() => (q ? parseWhen(q) : null), [q]);

  const rows: Row[] = useMemo(() => {
    const ql = q.toLowerCase();
    const matching = ql ? tasks.filter((t) => t.title.toLowerCase().includes(ql)) : tasks;
    const out: Row[] = matching.map((t) => ({ kind: 'task' as const, task: t }));
    if (q) out.unshift({ kind: 'add' });
    return out;
  }, [tasks, q]);

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const addFromQuery = useCallback(async () => {
    if (!parsed) return;
    const title = capitalizeFirst(parsed.title || q);
    await callBridge('tasks.add', { title, dueAt: parsed.start ? parsed.start.getTime() : 0, hasTime: parsed.hasTime });
    showToast(`Task added${parsed.start ? ` (due ${formatDue(parsed.start.getTime(), parsed.hasTime)})` : ''}`);
    setQuery('');
  }, [parsed, q, setQuery, showToast]);

  const toggle = useCallback(async (t: LocalTask) => {
    await callBridge('tasks.update', { id: t.id, completed: !t.completed });
    showToast(t.completed ? 'Marked as not done' : 'Completed');
  }, [showToast]);

  const remove = useCallback(async (t: LocalTask) => {
    await callBridge('tasks.delete', { id: t.id });
    showToast('Task deleted');
  }, [showToast]);

  const setDue = useCallback(async (t: LocalTask, dueAt: number) => {
    await callBridge('tasks.update', { id: t.id, dueAt, hasTime: false });
    showToast(dueAt ? `Due ${formatDue(dueAt, false)}` : 'Due date cleared');
  }, [showToast]);

  const current = rows[selectedIndex];

  useEffect(() => {
    const common: ActionItem[] = [
      {
        id: 'tasks-widget',
        title: 'Show Tasks Desktop Widget',
        shortcut: ['Ctrl', 'W'],
        icon: <LayoutDashboard size={14} />,
        onSelect: () => callBridge('widgets.showTasks', { hideLauncher: true }),
      },
      {
        id: 'tasks-clear-completed',
        title: 'Clear Completed Tasks',
        shortcut: ['Ctrl', 'Shift', 'X'],
        icon: <XCircle size={14} />,
        onSelect: async () => {
          const n = await callBridge<number>('tasks.clearCompleted');
          showToast(`Removed ${n ?? 0} completed task${n === 1 ? '' : 's'}`);
        },
      },
    ];
    if (!current) {
      setActions(common);
      return;
    }
    if (current.kind === 'add') {
      setActions([
        { id: 'task-add', title: 'Add Task', shortcut: ['↵'], icon: <Plus size={14} />, onSelect: addFromQuery },
        ...common,
      ]);
      return;
    }
    const t = current.task;
    setActions([
      { id: 'task-toggle', title: t.completed ? 'Mark as Not Done' : 'Complete Task', shortcut: ['↵'], icon: <CheckSquare size={14} />, onSelect: () => toggle(t) },
      { id: 'task-due-today', title: 'Due Today', shortcut: ['Ctrl', 'T'], icon: <CalendarClock size={14} />, onSelect: () => setDue(t, startOfToday()) },
      { id: 'task-due-tomorrow', title: 'Due Tomorrow', shortcut: ['Ctrl', 'Shift', 'T'], icon: <CalendarClock size={14} />, onSelect: () => setDue(t, startOfToday() + 86400000) },
      { id: 'task-due-clear', title: 'Clear Due Date', icon: <CalendarClock size={14} />, onSelect: () => setDue(t, 0) },
      { id: 'task-delete', title: 'Delete Task', shortcut: ['Ctrl', 'D'], danger: true, icon: <Trash2 size={14} />, onSelect: () => remove(t) },
      ...common,
    ]);
  }, [current, addFromQuery, toggle, remove, setDue, setActions, showToast]);

  const openCount = tasks.filter((t) => !t.completed).length;

  return (
    <div className="ray-scroll">
      <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <span>nstart77 Tasks · {openCount} open</span>
        <button className="ray-btn" style={{ height: 22, padding: '0 8px', fontSize: 11 }} onClick={() => callBridge('widgets.showTasks', { hideLauncher: true })}>
          <LayoutDashboard size={11} /> Desktop Widget
        </button>
      </div>
      {loading && tasks.length === 0 ? (
        <div className="ray-empty">Loading tasks...</div>
      ) : rows.length === 0 ? (
        <div className="ray-empty">
          <ListTodo size={26} opacity={0.45} />
          <div>No tasks yet. Type a task (e.g. "pay rent friday") and press Enter.</div>
        </div>
      ) : (
        rows.map((row, idx) => {
          const selected = idx === selectedIndex;
          if (row.kind === 'add') {
            const due = parsed?.start ? formatDue(parsed.start.getTime(), parsed.hasTime) : '';
            return (
              <div
                key="add"
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${selected ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => setSelectedIndex(idx)}
                onDoubleClick={addFromQuery}
              >
                <div className="ray-row-icon"><Plus size={15} style={{ color: 'var(--accent)' }} /></div>
                <div className="ray-row-main">
                  <span className="ray-row-title">Add task: {capitalizeFirst(parsed?.title || q)}</span>
                  <span className="ray-row-subtitle">{due ? `Due ${due}` : 'No due date (try "tomorrow 5pm", "fri", "12/25")'}</span>
                </div>
                <span className="ray-tag">New</span>
              </div>
            );
          }
          const t = row.task;
          const overdue = isOverdue(t);
          return (
            <div
              key={t.id}
              ref={(el) => { rowRefs.current[idx] = el; }}
              className={`ray-row ${selected ? 'is-selected' : ''}`}
              style={{ opacity: t.completed ? 0.55 : 1 }}
              onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
              onClick={() => setSelectedIndex(idx)}
              onDoubleClick={() => toggle(t)}
            >
              <div
                className="ray-row-icon"
                style={{ cursor: 'pointer' }}
                onClick={(e) => { e.stopPropagation(); toggle(t); }}
                title={t.completed ? 'Mark as not done' : 'Complete'}
              >
                {t.completed ? <CheckSquare size={15} style={{ color: 'var(--green)' }} /> : <Square size={15} />}
              </div>
              <div className="ray-row-main">
                <span className="ray-row-title" style={{ textDecoration: t.completed ? 'line-through' : undefined }}>{t.title}</span>
                {t.dueAt ? (
                  <span className="ray-row-subtitle" style={{ color: overdue ? 'var(--red, #ff6363)' : undefined }}>
                    {overdue ? 'Overdue · ' : 'Due '}{formatDue(t.dueAt, t.hasTime)}
                  </span>
                ) : null}
              </div>
              <span className="ray-tag">{t.completed ? 'Done' : 'Task'}</span>
            </div>
          );
        })
      )}
    </div>
  );
};
