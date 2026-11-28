import React, { useEffect, useMemo, useState } from 'react';
import { Code2, Copy, KeyRound, RefreshCw } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

interface ToolResult {
  id: string;
  title: string;
  subtitle: string;
  tag: string;
  output: string;
}

function toWords(str: string): string[] {
  return str
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_\-./]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean);
}

function decodeJwt(token: string): string | null {
  const parts = token.trim().split('.');
  if (parts.length !== 3) return null;
  try {
    const b64 = (s: string) => {
      const pad = s.replace(/-/g, '+').replace(/_/g, '/');
      return JSON.parse(decodeURIComponent(escape(atob(pad + '='.repeat((4 - (pad.length % 4)) % 4)))));
    };
    const header = b64(parts[0]);
    const payload = b64(parts[1]);
    const expNote =
      typeof payload?.exp === 'number'
        ? `\n\n// Expires: ${new Date(payload.exp * 1000).toLocaleString()} (${payload.exp * 1000 < Date.now() ? 'EXPIRED' : 'VALID'})`
        : '';
    return JSON.stringify({ header, payload }, null, 2) + expNote;
  } catch {
    return null;
  }
}

async function digestHex(algo: 'SHA-256' | 'SHA-1' | 'SHA-512', text: string): Promise<string> {
  const data = new TextEncoder().encode(text);
  const hash = await crypto.subtle.digest(algo, data);
  return Array.from(new Uint8Array(hash))
    .map((b) => b.toString(16).padStart(2, '0'))
    .join('');
}

export const DevToolsView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [clipText, setClipText] = useState('');
  const [hashes, setHashes] = useState<{ sha256: string; sha1: string; sha512: string }>({ sha256: '', sha1: '', sha512: '' });
  const [nonce, setNonce] = useState(0);

  useEffect(() => {
    callBridge<string>('clipboard.readText')
      .then((t) => setClipText(t ?? ''))
      .catch(() => {});
  }, [nonce]);

  const input = query.trim() || clipText.trim();

  useEffect(() => {
    let active = true;
    if (!input) {
      setHashes({ sha256: '', sha1: '', sha512: '' });
      return;
    }
    Promise.all([digestHex('SHA-256', input), digestHex('SHA-1', input), digestHex('SHA-512', input)])
      .then(([sha256, sha1, sha512]) => {
        if (active) setHashes({ sha256, sha1, sha512 });
      })
      .catch(() => {});
    return () => { active = false; };
  }, [input]);

  const tools = useMemo<ToolResult[]>(() => {
    const items: ToolResult[] = [];

    // 1. JWT Decoder (auto-promoted if input looks like a JWT)
    if (input) {
      const jwt = decodeJwt(input);
      if (jwt) {
        items.push({ id: 'jwt', title: 'Decode JWT Token', subtitle: 'Header, payload & expiration status', tag: 'JWT', output: jwt });
      }
    }

    // 2. JSON Pretty & Minify
    if (input) {
      try {
        const parsed = JSON.parse(input);
        items.push({ id: 'json-pretty', title: 'Format JSON (Pretty)', subtitle: 'Valid JSON detected — 2-space indented', tag: 'JSON', output: JSON.stringify(parsed, null, 2) });
        items.push({ id: 'json-min', title: 'Minify JSON', subtitle: 'Compact single-line JSON', tag: 'JSON', output: JSON.stringify(parsed) });
      } catch { }
    }

    // 3. Unix Timestamp <-> Date
    const numMatch = input.match(/^\d{10,13}$/);
    if (numMatch) {
      const n = Number(input);
      const ms = input.length <= 10 ? n * 1000 : n;
      const d = new Date(ms);
      items.push({
        id: 'ts-to-date',
        title: 'Timestamp → Date',
        subtitle: d.toLocaleString(),
        tag: 'Time',
        output: `Local: ${d.toLocaleString()}\nUTC:   ${d.toISOString()}\nUnix (s):  ${Math.floor(ms / 1000)}\nUnix (ms): ${ms}`,
      });
    } else {
      const now = new Date();
      items.push({
        id: 'now-ts',
        title: 'Current Unix Timestamp',
        subtitle: `${Math.floor(now.getTime() / 1000)} (${now.toISOString()})`,
        tag: 'Time',
        output: String(Math.floor(now.getTime() / 1000)),
      });
    }

    // 4. Base64 & URL Encode/Decode
    if (input) {
      try {
        const enc = btoa(unescape(encodeURIComponent(input)));
        items.push({ id: 'b64-enc', title: 'Base64 Encode', subtitle: enc.slice(0, 52), tag: 'Base64', output: enc });
      } catch { }
      try {
        const dec = decodeURIComponent(escape(atob(input)));
        if (dec && dec !== input) {
          items.push({ id: 'b64-dec', title: 'Base64 Decode', subtitle: dec.slice(0, 52), tag: 'Base64', output: dec });
        }
      } catch { }
      items.push({ id: 'url-enc', title: 'URL Encode', subtitle: encodeURIComponent(input).slice(0, 52), tag: 'URL', output: encodeURIComponent(input) });
      try {
        const udec = decodeURIComponent(input);
        if (udec !== input) {
          items.push({ id: 'url-dec', title: 'URL Decode', subtitle: udec.slice(0, 52), tag: 'URL', output: udec });
        }
      } catch { }
    }

    // 5. Hashes
    if (hashes.sha256) {
      items.push({ id: 'sha256', title: 'SHA-256 Hash', subtitle: hashes.sha256.slice(0, 48) + '…', tag: 'Hash', output: hashes.sha256 });
      items.push({ id: 'sha1', title: 'SHA-1 Hash', subtitle: hashes.sha1, tag: 'Hash', output: hashes.sha1 });
      items.push({ id: 'sha512', title: 'SHA-512 Hash', subtitle: hashes.sha512.slice(0, 48) + '…', tag: 'Hash', output: hashes.sha512 });
    }

    // 6. Case Converters
    if (input && input.length <= 160 && !input.includes('\n')) {
      const words = toWords(input);
      if (words.length > 0) {
        const camel = words.map((w, i) => (i === 0 ? w.toLowerCase() : w[0].toUpperCase() + w.slice(1).toLowerCase())).join('');
        const snake = words.map((w) => w.toLowerCase()).join('_');
        const kebab = words.map((w) => w.toLowerCase()).join('-');
        const pascal = words.map((w) => w[0].toUpperCase() + w.slice(1).toLowerCase()).join('');
        items.push({ id: 'camel', title: 'camelCase', subtitle: camel, tag: 'Case', output: camel });
        items.push({ id: 'snake', title: 'snake_case', subtitle: snake, tag: 'Case', output: snake });
        items.push({ id: 'kebab', title: 'kebab-case', subtitle: kebab, tag: 'Case', output: kebab });
        items.push({ id: 'pascal', title: 'PascalCase', subtitle: pascal, tag: 'Case', output: pascal });
      }
    }

    // 7. Generators
    const uuid = crypto.randomUUID();
    const charset = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_+=';
    const rand = new Uint32Array(22);
    crypto.getRandomValues(rand);
    const pw = Array.from(rand, (b) => charset[b % charset.length]).join('');
    items.push({ id: 'uuid', title: 'Generate UUID v4', subtitle: uuid, tag: 'Gen', output: uuid });
    items.push({ id: 'password', title: 'Generate Strong Password (22 chars)', subtitle: pw, tag: 'Gen', output: pw });

    return items;
  }, [input, hashes, nonce]);

  useEffect(() => {
    if (selectedIndex >= tools.length) setSelectedIndex(Math.max(0, tools.length - 1));
  }, [tools.length, selectedIndex, setSelectedIndex]);

  const current = tools[selectedIndex];

  useEffect(() => {
    const acts: ActionItem[] = [];
    if (current) {
      acts.push({
        id: 'copy',
        title: `Copy ${current.title}`,
        shortcut: ['↵'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          await callBridge('clipboard.copyText', { text: current.output });
          showToast(`Copied ${current.title}`);
        },
      });
    }
    acts.push({
      id: 'refresh',
      title: 'Refresh Clipboard & Regenerate',
      shortcut: ['Ctrl', 'R'],
      icon: <RefreshCw size={14} />,
      onSelect: () => setNonce((n) => n + 1),
    });
    setActions(acts);
  }, [current, setActions, showToast]);

  return (
    <div className="ray-split">
      <div className="ray-split-left">
        <div className="ray-section-title" style={{ display: 'flex', justifyContent: 'space-between' }}>
          <span>Developer Tools</span>
          <span style={{ opacity: 0.6, fontWeight: 400 }}>{query.trim() ? 'Using Query' : clipText.trim() ? 'Using Clipboard' : 'Generators'}</span>
        </div>
        {tools.map((t, idx) => (
          <div
            key={t.id}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={async () => {
              await callBridge('clipboard.copyText', { text: t.output });
              showToast(`Copied ${t.title}`);
            }}
          >
            <div className="ray-row-icon">
              {t.tag === 'Gen' ? <KeyRound size={14} style={{ color: 'var(--yellow)' }} /> : <Code2 size={14} style={{ color: 'var(--accent)' }} />}
            </div>
            <div className="ray-row-main">
              <span className="ray-row-title">{t.title}</span>
              <span className="ray-row-subtitle">{t.subtitle}</span>
            </div>
            <span className="ray-tag">{t.tag}</span>
          </div>
        ))}
      </div>
      <div className="ray-split-right">
        {current ? (
          <div className="ray-preview-body" style={{ padding: 14 }}>
            <div style={{ fontSize: 11.5, color: 'var(--color-text-tertiary)', marginBottom: 8 }}>
              {current.title} — Press Enter to Copy
            </div>
            <pre
              style={{
                margin: 0,
                fontFamily: 'var(--font-mono)',
                fontSize: 12,
                lineHeight: 1.55,
                whiteSpace: 'pre-wrap',
                wordBreak: 'break-all',
              }}
            >
              {current.output}
            </pre>
          </div>
        ) : (
          <div className="ray-empty">Type text or copy JSON/JWT to inspect</div>
        )}
      </div>
    </div>
  );
};
