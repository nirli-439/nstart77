// Desktop widget page (#/widget?wid=...): a sticky note bound to a Floating Notes note, or the local tasks list.
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CheckSquare, ListTodo, Palette, Plus, Square, Trash2, X } from 'lucide-react';
import { callBridge, NoteItem, onBridgeEvent } from '../lib/bridge';
import { capitalizeFirst, formatDue, isOverdue, LocalTask, parseWhen } from '../lib/productivity';
import '../styles/widgets.css';

interface WidgetRecord {
  id: string;
  kind: 'note' | 'tasks';
  noteId: number;
  color: string;
}

const NOTE_COLORS = ['yellow', 'pink', 'blue', 'green', 'purple'];

function getWid(): string {
  const hash = window.location.hash || '';
  const qIdx = hash.indexOf('?');
  return new URLSearchParams(qIdx >= 0 ? hash.slice(qIdx + 1) : '').get('wid') ?? '';
}

const Header: React.FC<{ wid: string; title: string; children?: React.ReactNode }> = ({ wid, title, children }) => (
  <div
    className="wg-header"
    onMouseDown={(e) => {
      if (e.button === 0 && !(e.target as HTMLElement).closest('button')) callBridge('widgets.startDrag', { wid });
    }}
  >
    <span className="wg-title">{title}</span>
    <div className="wg-header-actions">
      {children}
      <button className="wg-icon-btn" title="Close widget" onClick={() => callBridge('widgets.close', { wid })}>
        <X size={13} />
      </button>
    </div>
  </div>
);

const ResizeGrip: React.FC<{ wid: string }> = ({ wid }) => (
  <div
    className="wg-grip"
    title="Resize"
    onMouseDown={(e) => {
      if (e.button === 0) callBridge('widgets.startResize', { wid });
    }}
  />
);

const StickyNoteWidget: React.FC<{ rec: WidgetRecord }> = ({ rec }) => {
  const [note, setNote] = useState<NoteItem | null>(null);
  const [content, setContent] = useState('');
  const [missing, setMissing] = useState(false);
  const [color, setColor] = useState(rec.color || 'yellow');
  const focusedRef = useRef(false);
  const dirtyRef = useRef(false);

  const applyNotes = useCallback((list: NoteItem[]) => {
    const found = Array.isArray(list) ? list.find((n) => n.id === rec.noteId) : undefined;
    if (!found) {
      setMissing(true);
      return;
    }
    setMissing(false);
    setNote(found);
    // Don't clobber what the user is typing with our own echo.
    if (!focusedRef.current && !dirtyRef.current) setContent(found.content);
  }, [rec.noteId]);

  useEffect(() => {
    callBridge<NoteItem[]>('notes.list').then(applyNotes);
    return onBridgeEvent<NoteItem[]>('notes:changed', applyNotes);
  }, [applyNotes]);

  useEffect(() => {
    if (!note || !dirtyRef.current) return;
    const t = window.setTimeout(async () => {
      const firstLine = content.split('\n').find((l) => l.trim())?.replace(/^[#\-*\s[\]x]+/i, '').trim() ?? '';
      const title = firstLine ? firstLine.slice(0, 60) : 'Sticky Note';
      await callBridge('notes.upsert', { id: note.id, title, content, pinned: note.pinned });
      dirtyRef.current = false;
    }, 450);
    return () => window.clearTimeout(t);
  }, [content, note]);

  const cycleColor = () => {
    const next = NOTE_COLORS[(NOTE_COLORS.indexOf(color) + 1) % NOTE_COLORS.length];
    setColor(next);
    callBridge('widgets.setColor', { wid: rec.id, color: next });
  };

  return (
    <div className={`wg-root wg-note wg-color-${color}`}>
      <Header wid={rec.id} title={note?.title && note.title !== 'Sticky Note' ? note.title : 'Sticky Note'}>
        <button className="wg-icon-btn" title="New sticky note" onClick={() => callBridge('widgets.newNote')}>
          <Plus size={13} />
        </button>
        <button className="wg-icon-btn" title="Change color" onClick={cycleColor}>
          <Palette size={13} />
        </button>
      </Header>
      {missing ? (
        <div className="wg-empty">
          This note was deleted in Floating Notes.
          <button className="wg-btn" onClick={() => callBridge('widgets.close', { wid: rec.id })}>Remove widget</button>
        </div>
      ) : (
        <textarea
          className="wg-note-text"
          value={content}
          placeholder="Type a note..."
          spellCheck={false}
          onFocus={() => { focusedRef.current = true; }}
          onBlur={() => { focusedRef.current = false; }}
          onChange={(e) => {
            dirtyRef.current = true;
            setContent(e.target.value);
          }}
        />
      )}
      <ResizeGrip wid={rec.id} />
    </div>
  );
};

const TasksWidget: React.FC<{ rec: WidgetRecord }> = ({ rec }) => {
  const [tasks, setTasks] = useState<LocalTask[]>([]);
  const [draft, setDraft] = useState('');
  const [showDone, setShowDone] = useState(false);

  useEffect(() => {
    callBridge<LocalTask[]>('tasks.list').then((l) => setTasks(Array.isArray(l) ? l : []));
    return onBridgeEvent<LocalTask[]>('tasks:changed', (l) => setTasks(Array.isArray(l) ? l : []));
  }, []);

  // Re-render every minute so "overdue" stays accurate.
  const [, setTick] = useState(0);
  useEffect(() => {
    const t = window.setInterval(() => setTick((x) => x + 1), 60000);
    return () => window.clearInterval(t);
  }, []);

  const open = useMemo(() => tasks.filter((t) => !t.completed), [tasks]);
  const done = useMemo(() => tasks.filter((t) => t.completed), [tasks]);

  const add = async () => {
    const raw = draft.trim();
    if (!raw) return;
    const p = parseWhen(raw);
    await callBridge('tasks.add', { title: capitalizeFirst(p.title || raw), dueAt: p.start ? p.start.getTime() : 0, hasTime: p.hasTime });
    setDraft('');
  };

  const renderTask = (t: LocalTask) => (
    <div key={t.id} className={`wg-task ${t.completed ? 'is-done' : ''}`}>
      <button className="wg-check" onClick={() => callBridge('tasks.update', { id: t.id, completed: !t.completed })} title={t.completed ? 'Mark as not done' : 'Complete'}>
        {t.completed ? <CheckSquare size={14} /> : <Square size={14} />}
      </button>
      <div className="wg-task-main">
        <div className="wg-task-title">{t.title}</div>
        {t.dueAt ? <div className={`wg-task-due ${isOverdue(t) ? 'is-overdue' : ''}`}>{formatDue(t.dueAt, t.hasTime)}</div> : null}
      </div>
      <button className="wg-icon-btn wg-task-del" title="Delete" onClick={() => callBridge('tasks.delete', { id: t.id })}>
        <Trash2 size={12} />
      </button>
    </div>
  );

  return (
    <div className="wg-root wg-tasks">
      <Header wid={rec.id} title={`Tasks · ${open.length}`}>
        <button className="wg-icon-btn" title={showDone ? 'Hide completed' : 'Show completed'} onClick={() => setShowDone((v) => !v)}>
          <CheckSquare size={13} />
        </button>
      </Header>
      <div className="wg-task-list">
        {open.length === 0 && <div className="wg-empty"><ListTodo size={20} opacity={0.5} />All done</div>}
        {open.map(renderTask)}
        {showDone && done.length > 0 && (
          <>
            <div className="wg-subhead">Completed</div>
            {done.map(renderTask)}
          </>
        )}
      </div>
      <form className="wg-add" onSubmit={(e) => { e.preventDefault(); add(); }}>
        <Plus size={13} />
        <input value={draft} onChange={(e) => setDraft(e.target.value)} placeholder='Add task ("call Dana fri 5pm")' spellCheck={false} />
      </form>
      <ResizeGrip wid={rec.id} />
    </div>
  );
};

export const WidgetApp: React.FC = () => {
  const wid = useMemo(getWid, []);
  const [rec, setRec] = useState<WidgetRecord | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    document.body.classList.add('wg-body');
    callBridge<WidgetRecord | null>('widgets.get', { wid })
      .then((r) => (r ? setRec(r) : setFailed(true)))
      .catch(() => setFailed(true));
  }, [wid]);

  if (failed) {
    return (
      <div className="wg-root wg-tasks">
        <Header wid={wid} title="Widget" />
        <div className="wg-empty">Widget not found.</div>
      </div>
    );
  }
  if (!rec) return <div className="wg-root wg-tasks" />;
  return rec.kind === 'tasks' ? <TasksWidget rec={rec} /> : <StickyNoteWidget rec={rec} />;
};
