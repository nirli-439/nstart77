import React, { useEffect, useRef, useState } from 'react';
import { KeyRound, LogIn, ShieldCheck } from 'lucide-react';
import { callBridge } from '../lib/bridge';

/**
 * In-app Bitwarden setup: sign in with email + master password (+ 2FA code) or a
 * personal API key, pick the server, or reuse an existing session key. Replaces
 * the old "run bw login in a terminal" step. Nothing here is stored: the host
 * keeps the resulting session in memory only.
 */
export const BitwardenSetupPanel: React.FC<{
  mode: 'login' | 'session';
  defaultEmail?: string;
  onDone: () => void;
  onCancel: () => void;
  showToast: (msg: string) => void;
}> = ({ mode, defaultEmail, onDone, onCancel, showToast }) => {
  const [tab, setTab] = useState<'password' | 'apikey' | 'session'>(mode === 'session' ? 'session' : 'password');
  const [server, setServer] = useState<'us' | 'eu' | 'custom'>('us');
  const [customUrl, setCustomUrl] = useState('');
  const [email, setEmail] = useState(defaultEmail ?? '');
  const [password, setPassword] = useState('');
  const [needs2fa, setNeeds2fa] = useState(false);
  const [code, setCode] = useState('');
  const [method, setMethod] = useState(0);
  const [clientId, setClientId] = useState('');
  const [clientSecret, setClientSecret] = useState('');
  const [sessionKey, setSessionKey] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const firstRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    window.setTimeout(() => firstRef.current?.focus(), 30);
  }, [tab]);

  const submit = async () => {
    if (busy) return;
    setBusy(true);
    setError('');
    try {
      if (tab === 'session') {
        const res = await callBridge<{ ok: boolean; message: string }>('passwords.useSession', { session: sessionKey });
        if (res?.ok) { setSessionKey(''); showToast(res.message); onDone(); }
        else setError(res?.message || 'Could not use that session key');
        return;
      }
      const res = await callBridge<{ ok: boolean; message: string; next: string }>('passwords.bwLogin', {
        server: server === 'custom' ? customUrl : server,
        email,
        password,
        code: needs2fa ? code : '',
        method,
        clientId: tab === 'apikey' ? clientId : '',
        clientSecret: tab === 'apikey' ? clientSecret : '',
      });
      if (res?.ok) {
        setPassword(''); setClientSecret(''); setCode('');
        showToast(res.message);
        onDone();
        return;
      }
      setError(res?.message || 'Sign-in failed');
      if (res?.next === '2fa') setNeeds2fa(true);
      if (res?.next === 'apikey') setTab('apikey');
    } finally {
      setBusy(false);
    }
  };

  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); submit(); }
    else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); onCancel(); }
  };

  const field: React.CSSProperties = { width: '100%', marginTop: 4 };
  const label: React.CSSProperties = { fontSize: 11, opacity: 0.65, marginTop: 8, display: 'block' };
  const tabBtn = (id: typeof tab, text: string) => (
    <button className="ray-btn" style={{ height: 24, fontSize: 11, padding: '0 9px', opacity: tab === id ? 1 : 0.6, borderColor: tab === id ? 'var(--accent)' : undefined }} onClick={() => { setTab(id); setError(''); }}>
      {text}
    </button>
  );

  return (
    <div className="ray-settings-group" style={{ margin: '8px 6px', padding: 12 }} onKeyDown={onKey}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8 }}>
        <span className="ray-cmd-badge" style={{ background: 'linear-gradient(180deg,#175DDC,#0E3F9E)' }}><KeyRound size={12} /></span>
        <strong style={{ fontSize: 13 }}>Connect Bitwarden</strong>
        <span style={{ flex: 1 }} />
        {tabBtn('password', 'Email & password')}
        {tabBtn('apikey', 'API key')}
        {tabBtn('session', 'Session key')}
      </div>

      {tab !== 'session' && (
        <>
          <label style={label}>Server</label>
          <div style={{ display: 'flex', gap: 6 }}>
            <select className="ray-input" style={{ ...field, width: 170 }} value={server} onChange={(e) => setServer(e.target.value as typeof server)}>
              <option value="us">bitwarden.com</option>
              <option value="eu">bitwarden.eu</option>
              <option value="custom">Self-hosted…</option>
            </select>
            {server === 'custom' && <input className="ray-input" style={field} placeholder="https://vault.example.com" value={customUrl} onChange={(e) => setCustomUrl(e.target.value)} />}
          </div>
        </>
      )}

      {tab === 'password' && (
        <>
          <label style={label}>Email</label>
          <input ref={firstRef} className="ray-input" style={field} type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} />
        </>
      )}

      {tab === 'apikey' && (
        <>
          <div style={{ fontSize: 11, opacity: 0.6, marginTop: 8 }}>
            Web vault → Account settings → Security → Keys → <em>View API key</em>. API key sign-in skips the new-device email check.
          </div>
          <label style={label}>client_id</label>
          <input ref={firstRef} className="ray-input" style={field} autoComplete="off" spellCheck={false} placeholder="user.xxxxxxxx-..." value={clientId} onChange={(e) => setClientId(e.target.value)} />
          <label style={label}>client_secret</label>
          <input className="ray-input" style={field} type="password" autoComplete="off" value={clientSecret} onChange={(e) => setClientSecret(e.target.value)} />
        </>
      )}

      {tab !== 'session' && (
        <>
          <label style={label}>Master password</label>
          <input className="ray-input" style={field} type="password" autoComplete="off" value={password} onChange={(e) => setPassword(e.target.value)} />
        </>
      )}

      {tab === 'password' && (needs2fa ? (
        <>
          <label style={label}>Two-step login code</label>
          <div style={{ display: 'flex', gap: 6 }}>
            <select className="ray-input" style={{ ...field, width: 170 }} value={method} onChange={(e) => setMethod(Number(e.target.value))}>
              <option value={0}>Authenticator app</option>
              <option value={1}>Email code</option>
              <option value={3}>YubiKey OTP</option>
            </select>
            <input className="ray-input" style={field} autoComplete="one-time-code" inputMode="numeric" placeholder="123456" value={code} onChange={(e) => setCode(e.target.value)} />
          </div>
        </>
      ) : (
        <button className="ray-btn" style={{ height: 22, fontSize: 11, marginTop: 8, padding: '0 8px' }} onClick={() => setNeeds2fa(true)}>
          <ShieldCheck size={11} /> I use two-step login
        </button>
      ))}

      {tab === 'session' && (
        <>
          <div style={{ fontSize: 11, opacity: 0.6, marginTop: 4 }}>
            Paste the key printed by <code>bw unlock</code>. It's checked, kept in memory only, and dropped when you lock.
          </div>
          <input ref={firstRef} className="ray-input" style={field} type="password" autoComplete="off" spellCheck={false} placeholder="BW_SESSION key" value={sessionKey} onChange={(e) => setSessionKey(e.target.value)} />
        </>
      )}

      {error && <div style={{ color: 'var(--red, #F87171)', fontSize: 12, marginTop: 10 }}>{error}</div>}

      <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end', marginTop: 12 }}>
        <button className="ray-btn" disabled={busy} onClick={onCancel}>Cancel</button>
        <button className="ray-btn" disabled={busy} onClick={submit} style={{ borderColor: 'var(--accent)' }}>
          <LogIn size={12} /> {busy ? 'Connecting…' : tab === 'session' ? 'Use Session Key' : 'Connect'}
        </button>
      </div>
    </div>
  );
};
