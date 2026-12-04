import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Clipboard, Copy, Edit3, Plus, Save, Sparkles, Trash2, Type, X } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';
import {
  AI_LANGUAGES, AI_PRESETS, AI_PROVIDERS, AI_SETTING_CUSTOM, AI_SETTING_LANGUAGE, AI_SETTING_PROVIDER,
  AiCommandDef, AiProvider, askAiAboutClipboard, buildAiPrompt, getAiLanguage, getAiProvider,
  parseCustomAiCommands, providerName, runAiCommand, serializeCustomAiCommands,
} from '../lib/aiCommands';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
  settings: Record<string, string>;
}

interface Draft {
  id?: string;
  name: string;
  template: string;
  provider: AiProvider | '';
}

const ASK_ROW: AiCommandDef = {
  id: '__ask',
  name: 'Ask AI About Clipboard',
  description: 'Your typed question + the clipboard text',
  template: '{query}\n\n{clipboard}',
};
const NEW_ROW_ID = '__new';

const inputStyle: React.CSSProperties = {
  width: '100%',
  padding: '6px 9px',
  borderRadius: 7,
  border: '1px solid var(--fg-15)',
  background: 'rgba(0,0,0,0.28)',
  color: 'var(--color-text-primary)',
  fontSize: 12,
  outline: 'none',
  boxSizing: 'border-box',
};

export const AiCommandsView: React.FC<Props> = ({ query, selectedIndex, setSelectedIndex, setActions, showToast, settings }) => {
  const [local, setLocal] = useState<Record<string, string>>({});
  const merged = useMemo(() => ({ ...settings, ...local }), [settings, local]);
  const provider = getAiProvider(merged);
  const language = getAiLanguage(merged);
  const custom = useMemo(() => parseCustomAiCommands(merged[AI_SETTING_CUSTOM]), [merged]);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [clipPreview, setClipPreview] = useState('');
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  useEffect(() => {
    callBridge<string>('clipboard.readText').then((t) => setClipPreview(t || '')).catch(() => {});
  }, []);

  const saveSetting = useCallback(async (key: string, value: string) => {
    setLocal((prev) => ({ ...prev, [key]: value }));
    await callBridge('settings.set', { key, value });
  }, []);

  const rows = useMemo<AiCommandDef[]>(
    () => [ASK_ROW, ...AI_PRESETS, ...custom, { id: NEW_ROW_ID, name: 'Create Custom AI Command', description: 'Name + prompt template with {clipboard} / {query}', template: '' }],
    [custom],
  );

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = rows[selectedIndex];
  const typed = query.trim();

  const run = useCallback(async (cmd: AiCommandDef, p?: AiProvider) => {
    if (cmd.id === NEW_ROW_ID) {
      setDraft({ name: '', template: 'Rewrite the following as a tweet:\n\n{clipboard}', provider: '' });
      return;
    }
    const msg = cmd.id === ASK_ROW.id
      ? await askAiAboutClipboard(query, p)
      : await runAiCommand(cmd, { query, provider: p });
    showToast(msg);
  }, [query, showToast]);

  const saveDraft = useCallback(async () => {
    if (!draft) return;
    const name = draft.name.trim();
    const template = draft.template.trim();
    if (!name || !template) {
      showToast('Name and prompt template are required');
      return;
    }
    const entry: AiCommandDef = {
      id: draft.id ?? `custom-${Date.now().toString(36)}`,
      name,
      description: template.includes('{query}') ? 'Custom: uses typed text' : 'Custom AI command',
      template,
      provider: draft.provider || undefined,
      custom: true,
    };
    const next = draft.id ? custom.map((c) => (c.id === draft.id ? entry : c)) : [...custom, entry];
    await saveSetting(AI_SETTING_CUSTOM, serializeCustomAiCommands(next));
    setDraft(null);
    showToast(draft.id ? `Updated "${name}"` : `Created "${name}"`);
  }, [custom, draft, saveSetting, showToast]);

  const deleteCustom = useCallback(async (cmd: AiCommandDef) => {
    await saveSetting(AI_SETTING_CUSTOM, serializeCustomAiCommands(custom.filter((c) => c.id !== cmd.id)));
    showToast(`Deleted "${cmd.name}"`);
  }, [custom, saveSetting, showToast]);

  useEffect(() => {
    if (draft) {
      setActions([
        { id: 'save', title: 'Save AI Command (Ctrl+S)', shortcut: ['↵'], icon: <Save size={14} />, onSelect: saveDraft },
        { id: 'cancel', title: 'Cancel', shortcut: ['Ctrl', 'Q'], icon: <X size={14} />, onSelect: () => setDraft(null) },
      ]);
      return;
    }
    if (!current) {
      setActions([]);
      return;
    }
    if (current.id === NEW_ROW_ID) {
      setActions([{ id: 'new', title: 'Create Custom AI Command', shortcut: ['↵'], icon: <Plus size={14} />, onSelect: () => run(current) }]);
      return;
    }
    const acts: ActionItem[] = [
      { id: 'run', title: `${current.name} with ${providerName(current.provider ?? provider)}`, shortcut: ['↵'], icon: <Sparkles size={14} />, onSelect: () => run(current) },
    ];
    AI_PROVIDERS.forEach((p, i) => {
      if (p.id !== (current.provider ?? provider)) {
        acts.push({ id: `run-${p.id}`, title: `${current.name} with ${p.name}`, shortcut: ['Ctrl', String(i + 1)], icon: <Sparkles size={14} />, onSelect: () => run(current, p.id) });
      }
    });
    acts.push({
      id: 'copy-prompt',
      title: 'Copy Prompt Instead of Sending',
      shortcut: ['Ctrl', 'Shift', 'C'],
      icon: <Copy size={14} />,
      onSelect: async () => {
        const clip = (await callBridge<string>('clipboard.readText').catch(() => '')) || '';
        const template = current.id === ASK_ROW.id ? `${typed}\n\n{clipboard}` : current.template;
        await callBridge('clipboard.copyText', { text: buildAiPrompt(template, { clipboard: clip, query, language }) });
        showToast('Prompt copied');
      },
    });
    acts.push({ id: 'new', title: 'Create Custom AI Command', shortcut: ['Ctrl', 'N'], icon: <Plus size={14} />, onSelect: () => setDraft({ name: '', template: '{clipboard}', provider: '' }) });
    if (current.custom) {
      acts.push(
        { id: 'edit', title: 'Edit Custom Command', shortcut: ['Ctrl', 'E'], icon: <Edit3 size={14} />, onSelect: () => setDraft({ id: current.id, name: current.name, template: current.template, provider: current.provider ?? '' }) },
        { id: 'delete', title: 'Delete Custom Command', shortcut: ['Ctrl', 'X'], danger: true, icon: <Trash2 size={14} />, onSelect: () => deleteCustom(current) },
      );
    } else if (current.id !== ASK_ROW.id) {
      acts.push({ id: 'duplicate', title: 'Duplicate as Custom Command', shortcut: ['Ctrl', 'D'], icon: <Plus size={14} />, onSelect: () => setDraft({ name: `${current.name} (custom)`, template: current.template, provider: '' }) });
    }
    setActions(acts);
  }, [current, deleteCustom, draft, language, provider, query, run, saveDraft, setActions, showToast, typed]);

  // Ctrl+S saves the editor even while typing in its fields
  useEffect(() => {
    if (!draft) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 's') {
        e.preventDefault();
        e.stopPropagation();
        saveDraft();
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [draft, saveDraft]);

  const inputSource = typed ? 'typed' : 'clipboard';

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      <div style={{ display: 'flex', gap: 6, padding: '6px 12px', borderBottom: '1px solid var(--border-subtle)', alignItems: 'center', flexWrap: 'wrap', flexShrink: 0, fontSize: 11, color: 'var(--color-text-secondary)' }}>
        <span>Provider:</span>
        {AI_PROVIDERS.map((p) => (
          <button
            key={p.id}
            className={`ray-btn ${p.id === provider ? 'primary' : ''}`}
            style={{ height: 22, padding: '0 8px', fontSize: 11 }}
            onClick={() => saveSetting(AI_SETTING_PROVIDER, p.id)}
          >
            {p.name}
          </button>
        ))}
        <span style={{ marginLeft: 8 }}>Translate to:</span>
        <select
          className="ray-input"
          style={{ height: 22, fontSize: 11, padding: '0 6px', width: 150 }}
          value={language}
          onChange={(e) => saveSetting(AI_SETTING_LANGUAGE, e.target.value)}
        >
          {!AI_LANGUAGES.includes(language) && <option value={language}>{language}</option>}
          {AI_LANGUAGES.map((l) => <option key={l} value={l}>{l}</option>)}
        </select>
        <span style={{ marginLeft: 'auto', display: 'inline-flex', alignItems: 'center', gap: 4 }}>
          {inputSource === 'typed' ? <Type size={11} /> : <Clipboard size={11} />}
          {inputSource === 'typed' ? 'Using typed text' : 'Using clipboard (type to override)'}
        </span>
      </div>

      <div className="ray-split" style={{ flex: 1, minHeight: 0 }}>
        <div className="ray-split-left">
          {rows.map((cmd, idx) => {
            const section =
              idx === 0 ? 'Ask' : idx === 1 ? 'AI Commands' : cmd.custom && !rows[idx - 1].custom ? 'Custom Commands' : null;
            return (
              <React.Fragment key={cmd.id}>
                {section && <div className="ray-section-title">{section}</div>}
                <div
                  ref={(el) => { rowRefs.current[idx] = el; }}
                  className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => setSelectedIndex(idx)}
                  onDoubleClick={() => run(cmd)}
                >
                  <div className="ray-row-icon">
                    {cmd.id === NEW_ROW_ID ? <Plus size={15} /> : <Sparkles size={15} style={{ color: cmd.custom ? 'var(--orange, #F59E0B)' : 'var(--purple)' }} />}
                  </div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">{cmd.name}</span>
                    <span className="ray-row-subtitle">{cmd.description}</span>
                  </div>
                  <div className="ray-row-accessories">
                    {cmd.provider && <span className="ray-tag">{providerName(cmd.provider)}</span>}
                    {cmd.custom && <span className="ray-tag">Custom</span>}
                  </div>
                </div>
              </React.Fragment>
            );
          })}
        </div>

        <div className="ray-split-right">
          {draft ? (
            <div className="ray-preview-body" style={{ overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: 8 }}>
              <div style={{ fontSize: 13, fontWeight: 600 }}>{draft.id ? 'Edit AI Command' : 'New AI Command'}</div>
              <input
                style={inputStyle}
                placeholder="Name (e.g. Tweetify)"
                value={draft.name}
                autoFocus
                onChange={(e) => setDraft({ ...draft, name: e.target.value })}
              />
              <textarea
                style={{ ...inputStyle, minHeight: 120, fontFamily: 'var(--font-mono)', resize: 'vertical' }}
                placeholder="Prompt template"
                value={draft.template}
                onChange={(e) => setDraft({ ...draft, template: e.target.value })}
              />
              <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', lineHeight: 1.5 }}>
                Placeholders: <code>{'{clipboard}'}</code> clipboard text, <code>{'{query}'}</code> text typed in the search bar,{' '}
                <code>{'{text}'}</code> typed text or clipboard, <code>{'{language}'}</code> target language.
              </div>
              <select
                className="ray-input"
                style={{ height: 26, fontSize: 12 }}
                value={draft.provider}
                onChange={(e) => setDraft({ ...draft, provider: e.target.value as AiProvider | '' })}
              >
                <option value="">Use default provider ({providerName(provider)})</option>
                {AI_PROVIDERS.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </select>
              <div style={{ display: 'flex', gap: 6 }}>
                <button className="ray-btn primary" style={{ height: 26, padding: '0 12px', fontSize: 11.5 }} onClick={saveDraft}>
                  <Save size={11} /> Save (Ctrl+S)
                </button>
                <button className="ray-btn" style={{ height: 26, padding: '0 12px', fontSize: 11.5 }} onClick={() => setDraft(null)}>
                  Cancel
                </button>
              </div>
            </div>
          ) : current && current.id !== NEW_ROW_ID ? (
            <>
              <div className="ray-preview-body" style={{ overflowY: 'auto' }}>
                <div style={{ fontSize: 11, color: 'var(--color-text-tertiary)', marginBottom: 4 }}>Prompt preview</div>
                <pre style={{ margin: 0, padding: '8px 10px', borderRadius: 6, background: 'rgba(255,255,255,0.05)', fontFamily: 'var(--font-mono)', fontSize: 11, whiteSpace: 'pre-wrap', wordBreak: 'break-word', maxHeight: 260, overflow: 'auto' }}>
                  {(() => {
                    const template = current.id === ASK_ROW.id ? `${typed || '<your question>'}\n\n{clipboard}` : current.template;
                    const preview = buildAiPrompt(template, { clipboard: clipPreview || '<clipboard is empty>', query, language });
                    return preview.length > 1200 ? `${preview.slice(0, 1200)}...` : preview;
                  })()}
                </pre>
              </div>
              <div className="ray-preview-meta">
                <div className="ray-meta-row"><span className="ray-meta-label">Provider</span><span>{providerName(current.provider ?? provider)}</span></div>
                <div className="ray-meta-row"><span className="ray-meta-label">Input</span><span>{typed ? 'Typed text' : 'Clipboard'}</span></div>
                <div className="ray-meta-row"><span className="ray-meta-label">Keys</span><span>Enter send · Ctrl+1/2/3 other provider</span></div>
              </div>
            </>
          ) : (
            <div className="ray-empty">
              <Plus size={24} opacity={0.5} />
              <div>Press Enter to create your own AI command</div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
};
