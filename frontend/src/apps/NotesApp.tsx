import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Bold, CheckSquare, Code, Copy, Eye, Italic, Pencil, Pin, Plus, Search, Trash2 } from 'lucide-react';
import { BootstrapData, callBridge, CustomTheme, NoteItem, onBridgeEvent } from '../lib/bridge';
import { applyThemeToDocument, resolveEffectiveThemeId } from '../lib/themes';

export const NotesApp: React.FC = () => {
  const [notes, setNotes] = useState<NoteItem[]>([]);
  const [activeId, setActiveId] = useState<number>(0);
  const [title, setTitle] = useState('');
  const [content, setContent] = useState('');
  const [topmost, setTopmost] = useState(true);
  const [opacity, setOpacity] = useState(0.96);
  const [savedLabel, setSavedLabel] = useState('Saved');
  const [previewMode, setPreviewMode] = useState(false);
  const [filterQuery, setFilterQuery] = useState('');
  const [settings, setSettings] = useState<Record<string, string>>({});
  const [customThemes, setCustomThemes] = useState<CustomTheme[]>([]);
  const [sysAppearance, setSysAppearance] = useState<'dark' | 'light'>('dark');

  const editorRef = useRef<HTMLTextAreaElement>(null);

  const selectNote = useCallback((n: NoteItem) => {
    setActiveId(n.id);
    setTitle(n.title);
    setContent(n.content);
  }, []);

  useEffect(() => {
    callBridge<BootstrapData>('bootstrap.get').then((b) => {
      setSettings(b.settings);
      setCustomThemes(b.customThemes);
      const sys = b.systemAppearance ?? 'dark';
      setSysAppearance(sys);
      applyThemeToDocument(
        resolveEffectiveThemeId(b.settings, sys),
        b.customThemes,
        b.settings.interfaceSize ?? 'medium'
      );
      setTopmost((b.settings.notesAlwaysOnTop ?? 'true') === 'true');
      setOpacity(parseFloat(b.settings.notesOpacity ?? '0.96') || 0.96);
    });
    callBridge<NoteItem[]>('notes.list').then((list) => {
      setNotes(list);
      if (list[0]) {
        setActiveId(list[0].id);
        setTitle(list[0].title);
        setContent(list[0].content);
      }
    });

    const u1 = onBridgeEvent<NoteItem[]>('notes:changed', (list) => {
      if (Array.isArray(list)) setNotes(list);
    });
    const u2 = onBridgeEvent<{ id: number }>('notes:select', (p) => {
      if (!p?.id) return;
      callBridge<NoteItem[]>('notes.list').then((list) => {
        setNotes(list);
        const target = list.find((n) => n.id === p.id);
        if (target) {
          setActiveId(target.id);
          setTitle(target.title);
          setContent(target.content);
        }
      });
    });
    const u3 = onBridgeEvent<{ all: Record<string, string>; systemAppearance?: 'dark' | 'light' }>('settings:changed', (p) => {
      if (p?.all) {
        setSettings(p.all);
        if (p.systemAppearance) setSysAppearance(p.systemAppearance);
      }
    });
    const u4 = onBridgeEvent<CustomTheme[]>('themes:changed', setCustomThemes);

    return () => {
      u1();
      u2();
      u3();
      u4();
    };
  }, []);

  useEffect(() => {
    applyThemeToDocument(
      resolveEffectiveThemeId(settings, sysAppearance),
      customThemes,
      settings.interfaceSize ?? 'medium'
    );
  }, [settings, sysAppearance, customThemes]);

  // Debounced auto-save
  useEffect(() => {
    if (!activeId) return;
    setSavedLabel('Saving...');
    const t = setTimeout(async () => {
      const existing = notes.find((n) => n.id === activeId);
      await callBridge('notes.upsert', {
        id: activeId,
        title: title || 'Untitled Note',
        content,
        pinned: existing?.pinned ?? false,
      });
      setSavedLabel('Saved');
    }, 280);
    return () => clearTimeout(t);
  }, [activeId, title, content]);

  const createNote = useCallback(async () => {
    const created = await callBridge<NoteItem>('notes.upsert', {
      id: 0,
      title: `Note ${notes.length + 1}`,
      content: '',
      pinned: false,
    });
    setNotes((prev) => [created, ...prev]);
    selectNote(created);
    setPreviewMode(false);
    setTimeout(() => editorRef.current?.focus(), 20);
  }, [notes.length, selectNote]);

  const deleteCurrent = async () => {
    if (!activeId) return;
    await callBridge('notes.delete', { id: activeId });
    const remaining = notes.filter((n) => n.id !== activeId);
    setNotes(remaining);
    if (remaining[0]) selectNote(remaining[0]);
    else {
      setActiveId(0);
      setTitle('');
      setContent('');
    }
  };

  const wrapSelection = useCallback((prefix: string, suffix = '') => {
    const ta = editorRef.current;
    if (ta && !previewMode) {
      const start = ta.selectionStart ?? content.length;
      const end = ta.selectionEnd ?? content.length;
      const selected = content.slice(start, end) || (prefix === '**' ? 'bold' : prefix === '*' ? 'italic' : prefix === '`' ? 'code' : '');
      const needsNewline = prefix.startsWith('- ') && start > 0 && content[start - 1] !== '\n' ? '\n' : '';
      const updated = content.slice(0, start) + needsNewline + prefix + selected + suffix + content.slice(end);
      setContent(updated);
      return;
    }
    setContent((c) => `${c}${c && !c.endsWith('\n') && prefix.startsWith('- ') ? '\n' : ''}${prefix}${suffix}`);
  }, [content, previewMode]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        callBridge('window.hideNotes');
      } else if (e.ctrlKey && e.key.toLowerCase() === 'n') {
        e.preventDefault();
        createNote();
      } else if (e.ctrlKey && e.key.toLowerCase() === 'e') {
        e.preventDefault();
        setPreviewMode((m) => !m);
      } else if (e.ctrlKey && e.key.toLowerCase() === 'b' && !previewMode) {
        e.preventDefault();
        wrapSelection('**', '**');
      } else if (e.ctrlKey && e.key.toLowerCase() === 'i' && !previewMode) {
        e.preventDefault();
        wrapSelection('*', '*');
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [createNote, previewMode, wrapSelection]);

  const filteredNotes = useMemo(() => {
    const q = filterQuery.trim().toLowerCase();
    if (!q) return notes;
    return notes.filter((n) => n.title.toLowerCase().includes(q) || n.content.toLowerCase().includes(q));
  }, [notes, filterQuery]);

  const toggleLineCheckbox = (lineIdx: number) => {
    const lines = content.split('\n');
    const line = lines[lineIdx] ?? '';
    if (/^\s*-\s+\[\s\]\s*/.test(line)) {
      lines[lineIdx] = line.replace(/-\s+\[\s\]/, '- [x]');
    } else if (/^\s*-\s+\[[xX]\]\s*/.test(line)) {
      lines[lineIdx] = line.replace(/-\s+\[[xX]\]/, '- [ ]');
    }
    setContent(lines.join('\n'));
  };

  const renderMarkdownLine = (line: string, idx: number) => {
    const unchecked = line.match(/^(\s*)-\s+\[\s\]\s+(.*)$/);
    const checked = line.match(/^(\s*)-\s+\[[xX]\]\s+(.*)$/);
    if (unchecked || checked) {
      const isDone = Boolean(checked);
      const body = (checked ? checked[2] : unchecked![2]);
      return (
        <label
          key={idx}
          style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer', padding: '2px 0', textDecoration: isDone ? 'line-through' : 'none', opacity: isDone ? 0.55 : 1 }}
        >
          <input type="checkbox" checked={isDone} onChange={() => toggleLineCheckbox(idx)} style={{ accentColor: 'var(--accent)', cursor: 'pointer' }} />
          <span>{renderInlineMarkdown(body)}</span>
        </label>
      );
    }

    const h = line.match(/^(#{1,3})\s+(.*)$/);
    if (h) {
      const size = h[1].length === 1 ? 17 : h[1].length === 2 ? 15 : 13.5;
      return <div key={idx} style={{ fontSize: size, fontWeight: 700, margin: '6px 0 2px' }}>{renderInlineMarkdown(h[2])}</div>;
    }

    if (!line.trim()) return <div key={idx} style={{ height: 8 }} />;
    return <div key={idx} style={{ lineHeight: 1.6 }}>{renderInlineMarkdown(line)}</div>;
  };

  const wordCount = content.trim() ? content.trim().split(/\s+/).length : 0;

  return (
    <div className="ray-shell" style={{ borderRadius: 0, border: 'none' }}>
      {/* Top Toolbar */}
      <div
        style={{
          height: 44,
          padding: '0 10px',
          borderBottom: '1px solid var(--color-border-separator)',
          display: 'flex',
          alignItems: 'center',
          gap: 6,
          flexShrink: 0,
        }}
      >
        <select
          className="ray-header-filter"
          style={{ flex: 1, minWidth: 0 }}
          value={activeId}
          onChange={(e) => {
            const found = notes.find((n) => n.id === Number(e.target.value));
            if (found) selectNote(found);
          }}
        >
          {filteredNotes.map((n) => (
            <option key={n.id} value={n.id}>{n.title}</option>
          ))}
        </select>

        {notes.length > 1 && (
          <div style={{ position: 'relative', display: 'flex', alignItems: 'center' }}>
            <Search size={11} style={{ position: 'absolute', left: 7, color: 'var(--color-text-tertiary)', pointerEvents: 'none' }} />
            <input
              value={filterQuery}
              onChange={(e) => setFilterQuery(e.target.value)}
              placeholder="Filter..."
              style={{
                width: 82,
                height: 26,
                padding: '0 6px 0 21px',
                borderRadius: 6,
                border: '1px solid var(--fg-10)',
                background: 'var(--color-surface-input)',
                color: 'var(--color-text-primary)',
                fontSize: 11.5,
                outline: 'none',
              }}
            />
          </div>
        )}

        <button className="ray-back-btn" title="New Note (Ctrl+N)" onClick={createNote}><Plus size={14} /></button>
        <button
          className="ray-back-btn"
          title={previewMode ? 'Edit Mode (Ctrl+E)' : 'Markdown Preview (Ctrl+E)'}
          style={previewMode ? { color: 'var(--accent)', borderColor: 'var(--accent-20)' } : undefined}
          onClick={() => setPreviewMode((m) => !m)}
        >
          {previewMode ? <Pencil size={13} /> : <Eye size={13} />}
        </button>
        <button
          className="ray-back-btn"
          title={topmost ? 'Pinned on Top' : 'Pin on Top'}
          style={topmost ? { color: 'var(--accent)', borderColor: 'var(--accent-20)' } : undefined}
          onClick={async () => {
            const next = !topmost;
            setTopmost(next);
            await callBridge('window.setNotesTopmost', { topmost: next });
          }}
        >
          <Pin size={13} />
        </button>
        <button className="ray-back-btn" title="Copy Note" onClick={() => callBridge('clipboard.copyText', { text: content })}>
          <Copy size={13} />
        </button>
        <button className="ray-back-btn" title="Delete Note" onClick={deleteCurrent}>
          <Trash2 size={13} />
        </button>
      </div>

      {/* Title Input */}
      <input
        value={title}
        onChange={(e) => setTitle(e.target.value)}
        placeholder="Note title..."
        style={{
          border: 'none',
          outline: 'none',
          background: 'transparent',
          color: 'var(--color-text-primary)',
          fontSize: 16,
          fontWeight: 600,
          padding: '12px 14px 4px',
        }}
      />

      {/* Editor or Interactive Markdown Preview */}
      {previewMode ? (
        <div
          style={{
            flex: 1,
            overflowY: 'auto',
            padding: '8px 14px',
            fontSize: 13.5,
            userSelect: 'text',
          }}
        >
          {content.split('\n').map(renderMarkdownLine)}
        </div>
      ) : (
        <textarea
          ref={editorRef}
          value={content}
          onChange={(e) => setContent(e.target.value)}
          placeholder="Jot down quick thoughts, checklists (- [ ]), markdown... (Ctrl+E to preview)"
          style={{
            flex: 1,
            border: 'none',
            outline: 'none',
            resize: 'none',
            background: 'transparent',
            color: 'var(--color-text-primary)',
            fontFamily: 'inherit',
            fontSize: 13.5,
            lineHeight: 1.6,
            padding: '8px 14px',
            userSelect: 'text',
          }}
        />
      )}

      {/* Bottom Bar */}
      <div className="ray-footer" style={{ height: 40, padding: '0 10px' }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
          <button className="ray-back-btn" style={{ width: 24, height: 24 }} title="Bold (Ctrl+B)" onClick={() => wrapSelection('**', '**')}><Bold size={12} /></button>
          <button className="ray-back-btn" style={{ width: 24, height: 24 }} title="Italic (Ctrl+I)" onClick={() => wrapSelection('*', '*')}><Italic size={12} /></button>
          <button className="ray-back-btn" style={{ width: 24, height: 24 }} title="Checklist" onClick={() => wrapSelection('- [ ] ')}><CheckSquare size={12} /></button>
          <button className="ray-back-btn" style={{ width: 24, height: 24 }} title="Code" onClick={() => wrapSelection('`', '`')}><Code size={12} /></button>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 10, fontSize: 11, color: 'var(--color-text-tertiary)' }}>
          <input
            type="range"
            min="0.45"
            max="1"
            step="0.05"
            value={opacity}
            title="Window Opacity"
            style={{ width: 64 }}
            onChange={(e) => {
              const v = parseFloat(e.target.value);
              setOpacity(v);
              callBridge('window.setNotesOpacity', { opacity: v });
            }}
          />
          <span>{wordCount} words · {savedLabel}</span>
        </div>
      </div>
    </div>
  );
};

function renderInlineMarkdown(text: string): React.ReactNode {
  const parts = text.split(/(\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*|https?:\/\/\S+)/g);
  return parts.map((p, i) => {
    if (p.startsWith('**') && p.endsWith('**')) return <strong key={i}>{p.slice(2, -2)}</strong>;
    if (p.startsWith('`') && p.endsWith('`')) {
      return <code key={i} style={{ background: 'var(--fg-10)', padding: '1px 5px', borderRadius: 4, fontFamily: 'var(--font-mono)', fontSize: 12 }}>{p.slice(1, -1)}</code>;
    }
    if (p.startsWith('*') && p.endsWith('*')) return <em key={i}>{p.slice(1, -1)}</em>;
    if (/^https?:\/\//.test(p)) {
      return (
        <a
          key={i}
          href={p}
          style={{ color: 'var(--blue)' }}
          onClick={(e) => {
            e.preventDefault();
            callBridge('quicklinks.open', { url: p });
          }}
        >
          {p}
        </a>
      );
    }
    return <React.Fragment key={i}>{p}</React.Fragment>;
  });
}
