import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Copy, Download, Eye, EyeOff, ExternalLink, FolderOpen, KeyRound, Lock, LogIn, RefreshCw, ShieldCheck, Timer, Unlock, User } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';
import { BitwardenSetupPanel } from '../components/BitwardenSetupPanel';
import { notifyVaultChanged } from '../lib/rootExtras';
import { installTool, onToolInstalled, toolStatusText, useRequiredTools, type ToolId } from '../lib/requiredTools';

const PROVIDER_TOOL: Record<ProviderId, ToolId> = { bitwarden: 'bitwarden-cli', keepass: 'keepassxc' };

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

type ProviderId = 'bitwarden' | 'keepass';

interface ProviderStatus {
  id: ProviderId;
  name: string;
  cliInstalled: boolean;
  state: 'not-installed' | 'not-configured' | 'unauthenticated' | 'locked' | 'unlocked';
  detail: string;
  itemCount: number;
}

interface VaultItem {
  id: string;
  source: ProviderId;
  name: string;
  username: string;
  url: string;
  folder: string;
  hasTotp: boolean;
}

type Row = { kind: 'provider'; provider: ProviderStatus } | { kind: 'item'; item: VaultItem };

const PROVIDER_COLORS: Record<ProviderId, string> = {
  bitwarden: 'linear-gradient(180deg,#175DDC,#0E3F9E)',
  keepass: 'linear-gradient(180deg,#6CAC4D,#3E7A2A)',
};

function stateLabel(p: ProviderStatus): string {
  switch (p.state) {
    case 'not-installed': return p.id === 'bitwarden' ? 'Bitwarden CLI not installed' : 'KeePassXC not installed';
    case 'not-configured': return 'Choose your .kdbx database';
    case 'unauthenticated': return 'Log in once with `bw login`';
    case 'locked': return p.detail ? `Locked · ${p.detail}` : 'Locked';
    case 'unlocked': return `Unlocked · ${p.itemCount} items · auto-locks after 15 min idle`;
  }
}

export const PasswordsView: React.FC<Props> = ({ query, selectedIndex, setSelectedIndex, setActions, showToast }) => {
  const [providers, setProviders] = useState<ProviderStatus[]>([]);
  const [items, setItems] = useState<VaultItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [unlocking, setUnlocking] = useState<ProviderId | null>(null);
  const [bwSetup, setBwSetup] = useState<'login' | 'session' | null>(null);
  const [masterPw, setMasterPw] = useState('');
  const [busy, setBusy] = useState(false);
  const [revealed, setRevealed] = useState<{ id: string; value: string } | null>(null);
  const [totp, setTotp] = useState<{ id: string; code: string } | null>(null);
  const pwRef = useRef<HTMLInputElement>(null);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  const loadStatus = useCallback(async () => {
    setLoading(true);
    try {
      const st = await callBridge<ProviderStatus[]>('passwords.status');
      setProviders(Array.isArray(st) ? st : []);
      notifyVaultChanged();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Could not read password manager status');
    } finally {
      setLoading(false);
    }
  }, [showToast]);

  useEffect(() => { loadStatus(); }, [loadStatus]);
  // Refresh as soon as a required CLI finishes installing.
  useEffect(() => onToolInstalled((id) => {
    if (id === 'bitwarden-cli' || id === 'keepassxc') loadStatus();
    // Continue the setup automatically: right after installing the CLI, ask to sign in.
    if (id === 'bitwarden-cli') setBwSetup('login');
  }), [loadStatus]);
  const { tools, install } = useRequiredTools();

  const anyUnlocked = providers.some((p) => p.state === 'unlocked');

  // Jump straight to the next setup step when the view opens: sign in or unlock.
  const autoStepDone = useRef(false);
  useEffect(() => {
    if (autoStepDone.current || providers.length === 0 || anyUnlocked) return;
    const bw = providers.find((p) => p.id === 'bitwarden');
    const kp = providers.find((p) => p.id === 'keepass');
    autoStepDone.current = true;
    if (bw?.state === 'unauthenticated') setBwSetup('login');
    else if (bw?.state === 'locked') { setMasterPw(''); setUnlocking('bitwarden'); }
    else if (kp?.state === 'locked') { setMasterPw(''); setUnlocking('keepass'); }
  }, [providers, anyUnlocked]);

  // Search the unlocked vaults (metadata only; secrets are fetched on demand).
  useEffect(() => {
    if (!anyUnlocked) { setItems([]); return; }
    let cancelled = false;
    const t = window.setTimeout(async () => {
      const res = await callBridge<VaultItem[]>('passwords.search', { query });
      if (!cancelled) setItems(Array.isArray(res) ? res : []);
    }, 90);
    return () => { cancelled = true; window.clearTimeout(t); };
  }, [query, anyUnlocked, providers]);

  // Hide revealed secrets whenever the selection or query changes.
  useEffect(() => { setRevealed(null); setTotp(null); }, [selectedIndex, query]);

  useEffect(() => {
    if (unlocking) window.setTimeout(() => pwRef.current?.focus(), 30);
  }, [unlocking]);

  const rows: Row[] = useMemo(() => {
    const provRows: Row[] = providers.filter((p) => p.state !== 'unlocked' || !query.trim()).map((p) => ({ kind: 'provider', provider: p }));
    const itemRows: Row[] = items.map((item) => ({ kind: 'item', item }));
    // When searching an unlocked vault, results come first.
    return query.trim() ? [...itemRows, ...provRows] : [...provRows, ...itemRows];
  }, [providers, items, query]);

  useEffect(() => {
    if (selectedIndex >= rows.length) setSelectedIndex(Math.max(0, rows.length - 1));
  }, [rows.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = rows[selectedIndex];

  const copy = useCallback(async (item: VaultItem, field: 'password' | 'username' | 'totp' | 'url') => {
    try {
      const res = await callBridge<{ ok: boolean; message: string }>('passwords.copy', { id: item.id, field });
      if (res?.message) showToast(res.message);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Copy failed');
    }
  }, [showToast]);

  const reveal = useCallback(async (item: VaultItem) => {
    if (revealed?.id === item.id) { setRevealed(null); return; }
    const value = await callBridge<string | null>('passwords.reveal', { id: item.id, field: 'password' });
    if (value) setRevealed({ id: item.id, value });
    else showToast('No password saved for this item');
  }, [revealed, showToast]);

  const showTotp = useCallback(async (item: VaultItem) => {
    const code = await callBridge<string | null>('passwords.reveal', { id: item.id, field: 'totp' });
    if (code) setTotp({ id: item.id, code });
    else showToast('No one-time code for this item');
  }, [showToast]);

  const lock = useCallback(async (provider?: ProviderId) => {
    await callBridge('passwords.lock', provider ? { provider } : {});
    setRevealed(null);
    setTotp(null);
    showToast(provider ? 'Vault locked' : 'All vaults locked');
    loadStatus();
  }, [loadStatus, showToast]);

  const submitUnlock = useCallback(async () => {
    if (!unlocking || !masterPw || busy) return;
    setBusy(true);
    try {
      const res = await callBridge<{ ok: boolean; message: string }>('passwords.unlock', { provider: unlocking, password: masterPw });
      if (res?.message) showToast(res.message);
      if (res?.ok) {
        setUnlocking(null);
        setMasterPw('');
        await loadStatus();
      } else if (unlocking === 'bitwarden' && /not logged in|sign in/i.test(res?.message ?? '')) {
        setUnlocking(null);
        setMasterPw('');
        setBwSetup('login');
      }
    } finally {
      setBusy(false);
    }
  }, [unlocking, masterPw, busy, loadStatus, showToast]);

  const providerPrimary = useCallback((p: ProviderStatus): ActionItem => {
    switch (p.state) {
      case 'not-installed':
        return {
          id: 'install', title: p.id === 'bitwarden' ? 'Install Bitwarden CLI' : 'Install KeePassXC', shortcut: ['↵'],
          icon: <Download size={14} />, onSelect: () => installTool(PROVIDER_TOOL[p.id], showToast),
        };
      case 'not-configured':
        return {
          id: 'pick-db', title: 'Choose KeePass Database (.kdbx)', shortcut: ['↵'], icon: <FolderOpen size={14} />,
          onSelect: async () => { const f = await callBridge<string | null>('passwords.pickDatabase'); if (f) { showToast('Database selected'); loadStatus(); } },
        };
      case 'unauthenticated':
        return {
          id: 'login', title: 'Sign In to Bitwarden', shortcut: ['↵'], icon: <LogIn size={14} />,
          onSelect: () => { setUnlocking(null); setBwSetup('login'); },
        };
      case 'locked':
        return { id: 'unlock', title: `Unlock ${p.name}`, shortcut: ['↵'], icon: <Unlock size={14} />, onSelect: () => { setMasterPw(''); setUnlocking(p.id); } };
      case 'unlocked':
        return { id: 'lock', title: `Lock ${p.name}`, shortcut: ['↵'], icon: <Lock size={14} />, onSelect: () => lock(p.id) };
    }
  }, [loadStatus, lock, showToast]);

  useEffect(() => {
    const common: ActionItem[] = [
      { id: 'refresh', title: 'Refresh', shortcut: ['Ctrl', 'R'], icon: <RefreshCw size={14} />, onSelect: () => loadStatus() },
      { id: 'clear-index', title: 'Clear Password Search Index (names only; rebuilt on next unlock)', icon: <Lock size={14} />, onSelect: async () => { await callBridge('passwords.clearIndex'); notifyVaultChanged(); showToast('Password search index cleared'); } },
      ...(anyUnlocked ? [{ id: 'lock-all', title: 'Lock All Vaults', shortcut: ['Ctrl', 'L'], icon: <Lock size={14} />, onSelect: () => lock() }] : []),
    ];
    if (bwSetup) {
      setActions([{ id: 'bw-cancel', title: 'Cancel Bitwarden Setup', shortcut: ['Esc'], icon: <Lock size={14} />, onSelect: () => setBwSetup(null) }]);
      return;
    }
    if (unlocking) {
      setActions([{ id: 'unlock-submit', title: 'Unlock', shortcut: ['↵'], icon: <Unlock size={14} />, onSelect: submitUnlock }, { id: 'unlock-cancel', title: 'Cancel', icon: <Lock size={14} />, onSelect: () => { setUnlocking(null); setMasterPw(''); } }]);
      return;
    }
    if (!current) { setActions(common); return; }
    if (current.kind === 'provider') {
      const p = current.provider;
      const extra: ActionItem[] = [];
      if (p.id === 'keepass' && p.cliInstalled) {
        extra.push(
          { id: 'change-db', title: 'Change KeePass Database...', shortcut: ['Ctrl', 'D'], icon: <FolderOpen size={14} />, onSelect: async () => { const f = await callBridge<string | null>('passwords.pickDatabase'); if (f) loadStatus(); } },
          { id: 'key-file', title: 'Choose Key File (optional)...', shortcut: ['Ctrl', 'K'], icon: <KeyRound size={14} />, onSelect: async () => { const f = await callBridge<string | null>('passwords.pickDatabase', { keyFile: true }); if (f) showToast('Key file selected'); } },
        );
      }
      if (p.id === 'bitwarden' && (p.state === 'locked' || p.state === 'unauthenticated')) {
        extra.push(
          { id: 'bw-session', title: 'Use a Session Key (from bw unlock)...', shortcut: ['Ctrl', 'K'], icon: <KeyRound size={14} />, onSelect: () => { setUnlocking(null); setBwSetup('session'); } },
          { id: 'bw-terminal', title: 'Log In via Terminal (bw login)', shortcut: ['Ctrl', 'T'], icon: <LogIn size={14} />, onSelect: () => callBridge('passwords.login') },
        );
      }
      if (p.id === 'bitwarden' && p.state === 'unlocked') {
        extra.push({ id: 'sync', title: 'Sync Bitwarden Vault', shortcut: ['Ctrl', 'S'], icon: <RefreshCw size={14} />, onSelect: async () => { const r = await callBridge<{ ok: boolean; message: string }>('passwords.sync'); if (r?.message) showToast(r.message); loadStatus(); } });
      }
      setActions([providerPrimary(p), ...extra, ...common]);
      return;
    }
    const it = current.item;
    setActions([
      { id: 'copy-password', title: 'Copy Password', shortcut: ['↵'], icon: <Copy size={14} />, onSelect: () => copy(it, 'password') },
      { id: 'copy-username', title: 'Copy Username', shortcut: ['Ctrl', 'U'], icon: <User size={14} />, onSelect: () => copy(it, 'username') },
      ...(it.hasTotp ? [{ id: 'copy-totp', title: 'Copy One-Time Code (TOTP)', shortcut: ['Ctrl', 'T'], icon: <Timer size={14} />, onSelect: () => copy(it, 'totp') }] : []),
      { id: 'reveal', title: revealed?.id === it.id ? 'Hide Password' : 'Show Password', shortcut: ['Ctrl', 'E'], icon: revealed?.id === it.id ? <EyeOff size={14} /> : <Eye size={14} />, onSelect: () => reveal(it) },
      ...(it.hasTotp ? [{ id: 'show-totp', title: 'Show One-Time Code', shortcut: ['Ctrl', 'Shift', 'T'], icon: <ShieldCheck size={14} />, onSelect: () => showTotp(it) }] : []),
      ...(it.url ? [
        { id: 'open-url', title: 'Open Website', shortcut: ['Ctrl', 'O'], icon: <ExternalLink size={14} />, onSelect: () => callBridge('quicklinks.open', { url: /^https?:/i.test(it.url) ? it.url : `https://${it.url}` }) },
        { id: 'copy-url', title: 'Copy URL', shortcut: ['Ctrl', 'Shift', 'C'], icon: <Copy size={14} />, onSelect: () => copy(it, 'url') },
      ] : []),
      ...common,
    ]);
  }, [current, unlocking, bwSetup, anyUnlocked, revealed, submitUnlock, providerPrimary, copy, reveal, showTotp, lock, loadStatus, setActions, showToast]);

  const runPrimary = (row: Row) => {
    if (row.kind === 'item') copy(row.item, 'password');
    else providerPrimary(row.provider).onSelect();
  };

  let lastSection = '';
  return (
    <div className="ray-scroll">
      {bwSetup && (
        <BitwardenSetupPanel
          mode={bwSetup}
          defaultEmail={providers.find((p) => p.id === 'bitwarden')?.detail}
          showToast={showToast}
          onCancel={() => setBwSetup(null)}
          onDone={() => { setBwSetup(null); loadStatus(); }}
        />
      )}
      {unlocking && (
        <div className="ray-settings-group" style={{ margin: '8px 6px', padding: 10, display: 'flex', gap: 8, alignItems: 'center' }}>
          <Lock size={15} style={{ opacity: 0.7, flexShrink: 0 }} />
          <input
            ref={pwRef}
            className="ray-input"
            type="password"
            autoComplete="off"
            spellCheck={false}
            placeholder={`${unlocking === 'bitwarden' ? 'Bitwarden' : 'KeePass'} master password`}
            value={masterPw}
            disabled={busy}
            style={{ flex: 1 }}
            onChange={(e) => setMasterPw(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); submitUnlock(); }
              else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); setUnlocking(null); setMasterPw(''); }
            }}
          />
          <button className="ray-btn" disabled={busy || !masterPw} onClick={submitUnlock}>{busy ? 'Unlocking...' : 'Unlock'}</button>
          {unlocking === 'bitwarden' && (
            <button className="ray-btn" disabled={busy} title="Paste a key from `bw unlock`" onClick={() => { setUnlocking(null); setMasterPw(''); setBwSetup('session'); }}>Session key</button>
          )}
          <button className="ray-btn" disabled={busy} onClick={() => { setUnlocking(null); setMasterPw(''); }}>Cancel</button>
        </div>
      )}

      {loading && providers.length === 0 ? (
        <div className="ray-empty">Checking password managers...</div>
      ) : rows.length === 0 ? (
        <div className="ray-empty">
          <KeyRound size={26} opacity={0.45} />
          <div>No matching logins</div>
        </div>
      ) : (
        rows.map((row, idx) => {
          const section = row.kind === 'provider' ? 'Password Managers' : 'Logins';
          const header = section !== lastSection ? <div className="ray-section-title">{section}</div> : null;
          lastSection = section;
          const selected = idx === selectedIndex;
          if (row.kind === 'provider') {
            const p = row.provider;
            return (
              <React.Fragment key={`p:${p.id}`}>
                {header}
                <div
                  ref={(el) => { rowRefs.current[idx] = el; }}
                  className={`ray-row ${selected ? 'is-selected' : ''}`}
                  onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                  onClick={() => { setSelectedIndex(idx); runPrimary(row); }}
                >
                  <div className="ray-row-icon"><span className="ray-cmd-badge" style={{ background: PROVIDER_COLORS[p.id] }}><KeyRound size={12} /></span></div>
                  <div className="ray-row-main">
                    <span className="ray-row-title">{p.name}</span>
                    <span className="ray-row-subtitle">
                      {p.state === 'not-installed' ? toolStatusText(tools[PROVIDER_TOOL[p.id]], install[PROVIDER_TOOL[p.id]]) || stateLabel(p) : stateLabel(p)}
                    </span>
                  </div>
                  {install[PROVIDER_TOOL[p.id]]?.installing && <span className="ray-row-spinner" title="Installing..." />}
                  <span className={`ray-tag ${p.state === 'unlocked' ? 'accent' : ''}`}>
                    {p.state === 'unlocked' ? 'Unlocked' : p.state === 'locked' ? 'Locked' : p.state === 'not-installed' ? 'Install' : 'Set up'}
                  </span>
                </div>
              </React.Fragment>
            );
          }
          const it = row.item;
          const isRevealed = revealed?.id === it.id;
          const code = totp?.id === it.id ? totp.code : null;
          return (
            <React.Fragment key={it.id}>
              {header}
              <div
                ref={(el) => { rowRefs.current[idx] = el; }}
                className={`ray-row ${selected ? 'is-selected' : ''}`}
                onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
                onClick={() => { setSelectedIndex(idx); runPrimary(row); }}
                title="Click to copy password"
              >
                <div className="ray-row-icon"><span className="ray-cmd-badge" style={{ background: PROVIDER_COLORS[it.source] }}><KeyRound size={12} /></span></div>
                <div className="ray-row-main">
                  <span className="ray-row-title">{it.name || '(untitled)'}</span>
                  <span className="ray-row-subtitle" style={isRevealed ? { fontFamily: 'Cascadia Mono, Consolas, monospace', color: 'var(--color-text-primary)' } : undefined}>
                    {isRevealed ? revealed!.value : [it.username, it.url.replace(/^https?:\/\//i, '').replace(/\/.*$/, '')].filter(Boolean).join(' · ')}
                  </span>
                </div>
                <div className="ray-row-accessories">
                  {code && <span className="ray-tag accent" style={{ fontFamily: 'Cascadia Mono, Consolas, monospace' }}>{code}</span>}
                  {it.hasTotp && !code && <span className="ray-tag" title="Has one-time code">2FA</span>}
                  {it.folder && <span className="ray-type-label">{it.folder}</span>}
                  <span className="ray-tag">{it.source === 'bitwarden' ? 'Bitwarden' : 'KeePass'}</span>
                </div>
              </div>
            </React.Fragment>
          );
        })
      )}
    </div>
  );
};
