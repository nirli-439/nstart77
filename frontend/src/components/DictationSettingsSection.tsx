import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Check, Download, FolderOpen, Mic, RefreshCw, Square, Trash2, X } from 'lucide-react';
import { callBridge, onBridgeEvent, type HotkeyStatus } from '../lib/bridge';

interface Props {
  settings: Record<string, string>;
  updateSetting: (key: string, value: string) => void | Promise<void>;
  flash: (msg: string) => void;
  hotkeyStatus: HotkeyStatus | null;
  HotkeyInput: React.ComponentType<{ value: string; onChange: (v: string) => void }>;
}

export interface DictationModel {
  id: string;
  label: string;
  note: string;
  sizeBytes: number;
  installed: boolean;
  selected: boolean;
  downloading: boolean;
  received: number;
  total: number;
}

interface Microphone {
  index: number;
  name: string;
}

// The host serializes with camelCase, but be defensive (PascalCase / missing keys must never crash the page).
const pick = (o: any, key: string): any => {
  if (!o || typeof o !== 'object') return undefined;
  if (key in o) return o[key];
  const pascal = key.charAt(0).toUpperCase() + key.slice(1);
  return o[pascal];
};
const num = (v: any, def = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : Number(v) || def);
const str = (v: any, def = '') => (typeof v === 'string' ? v : v == null ? def : String(v));

function normalizeModels(raw: any): DictationModel[] {
  if (!Array.isArray(raw)) return [];
  return raw
    .filter((m) => m && typeof m === 'object')
    .map((m) => ({
      id: str(pick(m, 'id')),
      label: str(pick(m, 'label'), str(pick(m, 'id'))),
      note: str(pick(m, 'note')),
      sizeBytes: num(pick(m, 'sizeBytes')),
      installed: pick(m, 'installed') === true,
      selected: pick(m, 'selected') === true,
      downloading: pick(m, 'downloading') === true,
      received: num(pick(m, 'received')),
      total: num(pick(m, 'total')),
    }))
    .filter((m) => m.id);
}

function normalizeMics(raw: any): Microphone[] {
  if (!Array.isArray(raw)) return [];
  return raw
    .map((m) => ({ index: num(pick(m, 'index'), -1), name: str(pick(m, 'name')) }))
    .filter((m) => m.name);
}

const formatSize = (bytes: number) =>
  bytes >= 1e9 ? `${(bytes / 1e9).toFixed(1)} GB` : `${Math.max(1, Math.round(bytes / 1e6))} MB`;

const Row: React.FC<{ title: string; desc?: string; children: React.ReactNode }> = ({ title, desc, children }) => (
  <div className="ray-settings-row">
    <div className="ray-settings-row-info">
      <div className="ray-settings-row-title">{title}</div>
      {desc && <div className="ray-settings-row-desc">{desc}</div>}
    </div>
    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>{children}</div>
  </div>
);

const Toggle: React.FC<{ checked: boolean; onChange: (next: boolean) => void; disabled?: boolean }> = ({ checked, onChange, disabled }) => (
  <button
    type="button"
    role="switch"
    aria-checked={checked}
    disabled={disabled}
    className={`ray-toggle ${checked ? 'is-on' : ''}`}
    onClick={() => onChange(!checked)}
  />
);

/** Settings → Dictation: local Whisper speech-to-text (hotkey, mode, language, model downloads, mic, test box). */
export const DictationSettingsSection: React.FC<Props> = ({ settings, updateSetting, flash, hotkeyStatus, HotkeyInput }) => {
  const enabled = settings.dictationEnabled !== 'false';
  const hotkey = settings.dictationHotkey ?? 'Alt+H';
  const mode = settings.dictationMode === 'push' ? 'push' : 'toggle';
  const language = ['en', 'he'].includes(settings.dictationLanguage ?? '') ? settings.dictationLanguage! : 'auto';
  const selectedModelId = settings.dictationModel || 'base';

  const [models, setModels] = useState<DictationModel[]>([]);
  const [mics, setMics] = useState<Microphone[]>([]);
  const [state, setState] = useState<'idle' | 'recording' | 'transcribing'>('idle');
  const [testText, setTestText] = useState('');
  const testRef = useRef<HTMLTextAreaElement>(null);
  const flashRef = useRef(flash);
  flashRef.current = flash;

  const loadModels = useCallback(async () => {
    const raw = await callBridge<any>('dictation.models').catch(() => null);
    setModels(normalizeModels(raw));
  }, []);
  const loadMics = useCallback(async () => {
    const raw = await callBridge<any>('dictation.microphones').catch(() => null);
    setMics(normalizeMics(raw));
  }, []);

  useEffect(() => {
    loadModels();
    loadMics();
    const u1 = onBridgeEvent<any>('dictation:modelProgress', (p) => {
      const id = str(pick(p, 'id'));
      if (!id) return;
      if (pick(p, 'done') === true) {
        loadModels();
        const err = str(pick(p, 'error'));
        if (err) flashRef.current(err);
        else if (pick(p, 'ok') === true) flashRef.current('Speech model downloaded');
        return;
      }
      setModels((prev) =>
        prev.map((m) => (m.id === id ? { ...m, downloading: true, received: num(pick(p, 'received')), total: num(pick(p, 'total'), m.total) } : m)),
      );
    });
    const u2 = onBridgeEvent<any>('dictation:state', (p) => {
      const s = str(pick(p, 'state'), 'idle');
      setState(s === 'recording' || s === 'transcribing' ? s : 'idle');
    });
    return () => {
      u1();
      u2();
    };
  }, [loadModels, loadMics]);

  const selectedModel = models.find((m) => m.id === selectedModelId) ?? models.find((m) => m.selected);
  const selectedInstalled = !!selectedModel?.installed;

  const download = async (id: string) => {
    setModels((prev) => prev.map((m) => (m.id === id ? { ...m, downloading: true, received: 0 } : m)));
    const res = await callBridge<any>('dictation.downloadModel', { id }).catch(() => null);
    if (res && pick(res, 'ok') === false) {
      flash(str(pick(res, 'message'), 'Download failed'));
      loadModels();
    }
  };

  const remove = async (m: DictationModel) => {
    if (!window.confirm(`Delete the ${m.label} speech model (${formatSize(m.sizeBytes)})?`)) return;
    const res = await callBridge<any>('dictation.deleteModel', { id: m.id }).catch(() => null);
    flash(str(pick(res, 'message'), 'Deleted'));
    loadModels();
  };

  const toggleTest = async () => {
    if (state === 'idle') {
      testRef.current?.focus();
      const len = testRef.current?.value.length ?? 0;
      testRef.current?.setSelectionRange(len, len);
    }
    await callBridge('dictation.toggle').catch(() => null);
  };

  return (
    <>
      <div className="ray-settings-group">
        <Row
          title="Dictation"
          desc="Talk instead of type, in any app. Speech is transcribed locally with Whisper (whisper.cpp); audio never leaves this PC."
        >
          <Toggle checked={enabled} onChange={(v) => updateSetting('dictationEnabled', String(v))} />
        </Row>
        <Row
          title="Hotkey"
          desc={
            hotkeyStatus?.dictationConflict
              ? `⚠ ${hotkeyStatus.dictationConflict}`
              : hotkey
                ? mode === 'push'
                  ? 'Hold to talk, release to insert. Esc cancels.'
                  : 'Press to start, press again to insert. Esc cancels.'
                : 'No hotkey: use "Start Dictation" from search or the tray.'
          }
        >
          <HotkeyInput value={hotkey} onChange={(v) => updateSetting('dictationHotkey', v)} />
          {hotkey && (
            <button className="ray-btn" style={{ height: 28, padding: '0 9px', fontSize: 11.5 }} onClick={() => updateSetting('dictationHotkey', '')}>
              Clear
            </button>
          )}
        </Row>
        <Row title="Mode" desc="Toggle: press once to start, again to stop. Push-to-talk: hold the hotkey while speaking (a quick tap latches hands-free).">
          <select className="ray-input" style={{ width: 150 }} value={mode} onChange={(e) => updateSetting('dictationMode', e.target.value)}>
            <option value="toggle">Toggle</option>
            <option value="push">Push-to-talk</option>
          </select>
        </Row>
        <Row title="Language" desc="Auto-detect handles English and Hebrew. Pick one to make short phrases more reliable.">
          <select className="ray-input" style={{ width: 150 }} value={language} onChange={(e) => updateSetting('dictationLanguage', e.target.value)}>
            <option value="auto">Auto-detect</option>
            <option value="en">English</option>
            <option value="he">Hebrew (עברית)</option>
          </select>
        </Row>
        <Row title="Microphone" desc="Input device used for dictation.">
          <select
            className="ray-input"
            style={{ width: 220 }}
            value={settings.dictationMic ?? ''}
            onChange={(e) => updateSetting('dictationMic', e.target.value)}
          >
            <option value="">Windows default</option>
            {mics.map((m) => (
              <option key={`${m.index}-${m.name}`} value={m.name}>
                {m.name}
              </option>
            ))}
            {settings.dictationMic && !mics.some((m) => m.name === settings.dictationMic) && (
              <option value={settings.dictationMic}>{settings.dictationMic} (not connected)</option>
            )}
          </select>
          <button className="ray-btn" title="Refresh devices" onClick={() => { loadMics(); flash('Microphones refreshed'); }}>
            <RefreshCw size={13} />
          </button>
        </Row>
        <Row title="Sounds" desc="Soft chime when recording starts and stops.">
          <Toggle checked={settings.dictationSounds !== 'false'} onChange={(v) => updateSetting('dictationSounds', String(v))} />
        </Row>
        <Row title="Live Typing" desc="Type finished sentences into the text box while you're still talking (instead of pasting everything at the end).">
          <Toggle checked={settings.dictationLiveTyping === 'true'} onChange={(v) => updateSetting('dictationLiveTyping', String(v))} />
        </Row>
      </div>

      <div className="ray-settings-section-title">Speech Model</div>
      <div className="ray-settings-group">
        {models.length === 0 && <Row title="Loading models…"><span /></Row>}
        {models.map((m) => {
          const isSelected = m.id === (selectedModel?.id ?? selectedModelId);
          const pct = m.total > 0 ? Math.min(100, Math.round((m.received / m.total) * 100)) : 0;
          return (
            <div key={m.id} className="ray-settings-row" style={{ alignItems: 'center' }}>
              <div className="ray-settings-row-info" style={{ minWidth: 0 }}>
                <div className="ray-settings-row-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <input
                    type="radio"
                    name="dictation-model"
                    checked={isSelected}
                    onChange={() => { Promise.resolve(updateSetting('dictationModel', m.id)).then(loadModels); }}
                    style={{ accentColor: 'var(--accent, #FF6363)' }}
                  />
                  {m.label}
                  <span style={{ opacity: 0.55, fontWeight: 400, fontSize: 12 }}>{formatSize(m.sizeBytes)}</span>
                  {m.installed && <span style={{ color: '#34D399', fontSize: 11.5, fontWeight: 500 }}>Installed</span>}
                </div>
                <div className="ray-settings-row-desc">{m.note}</div>
                {m.downloading && (
                  <div style={{ marginTop: 6, display: 'flex', alignItems: 'center', gap: 8 }}>
                    <div style={{ flex: 1, height: 5, borderRadius: 3, background: 'rgba(255,255,255,0.1)', overflow: 'hidden', maxWidth: 260 }}>
                      <div style={{ width: `${pct}%`, height: '100%', background: 'var(--accent, #FF6363)', transition: 'width 0.25s' }} />
                    </div>
                    <span style={{ fontSize: 11.5, opacity: 0.7 }}>
                      {pct}% · {formatSize(m.received)} / {formatSize(m.total)}
                    </span>
                  </div>
                )}
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexShrink: 0 }}>
                {m.downloading ? (
                  <button className="ray-btn" onClick={() => callBridge('dictation.cancelDownload', { id: m.id })}>
                    <X size={13} /> Cancel
                  </button>
                ) : m.installed ? (
                  <button className="ray-btn" title="Delete model" onClick={() => remove(m)}>
                    <Trash2 size={13} />
                  </button>
                ) : (
                  <button className={`ray-btn ${isSelected ? 'primary' : ''}`} onClick={() => download(m.id)}>
                    <Download size={13} /> Download
                  </button>
                )}
              </div>
            </div>
          );
        })}
        <Row title="Models Folder" desc="ggml Whisper models from huggingface.co/ggerganov/whisper.cpp, stored in %LOCALAPPDATA%\nstart77\models.">
          <button className="ray-btn" onClick={() => callBridge('dictation.openModelsFolder')}>
            <FolderOpen size={13} /> Open
          </button>
        </Row>
      </div>

      <div className="ray-settings-section-title">Test</div>
      <div className="ray-settings-group">
        <div className="ray-settings-row" style={{ flexDirection: 'column', alignItems: 'stretch', gap: 10 }}>
          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12 }}>
            <div className="ray-settings-row-info">
              <div className="ray-settings-row-title">Try It</div>
              <div className="ray-settings-row-desc">
                {!enabled
                  ? 'Dictation is turned off.'
                  : !selectedInstalled
                    ? `Download the ${selectedModel?.label ?? 'Base'} model above first.`
                    : state === 'recording'
                      ? 'Listening… speak, then press Stop (or the hotkey / ✓). Esc cancels.'
                      : state === 'transcribing'
                        ? 'Transcribing…'
                        : `Click Start (or press ${hotkey || 'the hotkey'} in the box) and speak.`}
              </div>
            </div>
            <div style={{ display: 'flex', gap: 8, flexShrink: 0 }}>
              <button
                className={`ray-btn ${state === 'idle' ? 'primary' : ''}`}
                disabled={!enabled || state === 'transcribing'}
                // Keep focus in the textarea so the transcript is pasted there.
                onMouseDown={(e) => e.preventDefault()}
                onClick={toggleTest}
              >
                {state === 'recording' ? <><Square size={12} /> Stop</> : state === 'transcribing' ? <><Check size={13} /> Working…</> : <><Mic size={13} /> Start</>}
              </button>
              {testText && (
                <button className="ray-btn" onMouseDown={(e) => e.preventDefault()} onClick={() => setTestText('')}>
                  Clear
                </button>
              )}
            </div>
          </div>
          <textarea
            ref={testRef}
            className="ray-input"
            value={testText}
            onChange={(e) => setTestText(e.target.value)}
            dir="auto"
            placeholder="Your dictated text appears here…"
            rows={4}
            style={{ width: '100%', resize: 'vertical', minHeight: 84, padding: '8px 10px', lineHeight: 1.45, fontSize: 13, boxSizing: 'border-box' }}
          />
        </div>
      </div>
    </>
  );
};
