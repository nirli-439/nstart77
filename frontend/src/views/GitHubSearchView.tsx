import React, { useEffect, useRef, useState } from 'react';
import { Copy, ExternalLink, GitBranch, Star } from 'lucide-react';
import { callBridge } from '../lib/bridge';
import { isHoverSelection, selectOnHover } from '../lib/hoverSelect';
import type { ActionItem } from '../components/ActionPanel';

interface Props {
  query: string;
  selectedIndex: number;
  setSelectedIndex: (i: number) => void;
  setActions: (actions: ActionItem[]) => void;
  showToast: (msg: string) => void;
}

interface RepoItem {
  id: number;
  full_name: string;
  description: string | null;
  html_url: string;
  clone_url: string;
  stargazers_count: number;
  language: string | null;
}

export const GitHubSearchView: React.FC<Props> = ({
  query,
  selectedIndex,
  setSelectedIndex,
  setActions,
  showToast,
}) => {
  const [repos, setRepos] = useState<RepoItem[]>([]);
  const [loading, setLoading] = useState(false);
  const rowRefs = useRef<(HTMLDivElement | null)[]>([]);

  useEffect(() => {
    const q = query.trim();
    if (!q) {
      setRepos([]);
      setLoading(false);
      return;
    }
    const ctrl = new AbortController();
    const timer = setTimeout(async () => {
      setLoading(true);
      try {
        const resp = await fetch(`https://api.github.com/search/repositories?q=${encodeURIComponent(q)}&per_page=20`, {
          signal: ctrl.signal,
          headers: { Accept: 'application/vnd.github+json' },
        });
        if (!resp.ok) return;
        const data = await resp.json();
        setRepos(Array.isArray(data?.items) ? data.items : []);
        setSelectedIndex(0);
      } catch {
        // ignore abort/network errors
      } finally {
        setLoading(false);
      }
    }, 260);
    return () => {
      clearTimeout(timer);
      ctrl.abort();
    };
  }, [query, setSelectedIndex]);

  useEffect(() => {
    if (selectedIndex >= repos.length) setSelectedIndex(Math.max(0, repos.length - 1));
  }, [repos.length, selectedIndex, setSelectedIndex]);

  useEffect(() => {
    if (isHoverSelection()) return;
    rowRefs.current[selectedIndex]?.scrollIntoView({ block: 'nearest' });
  }, [selectedIndex]);

  const current = repos[selectedIndex];

  useEffect(() => {
    if (!current) {
      const q = query.trim();
      setActions(
        q
          ? [
              {
                id: 'gh-web',
                title: `Search GitHub for "${q}"`,
                shortcut: ['↵'],
                icon: <ExternalLink size={14} />,
                onSelect: () => callBridge('quicklinks.open', { url: `https://github.com/search?q=${encodeURIComponent(q)}` }),
              },
            ]
          : [],
      );
      return;
    }

    setActions([
      {
        id: 'open-repo',
        title: `Open ${current.full_name}`,
        shortcut: ['↵'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: current.html_url }),
      },
      {
        id: 'copy-clone',
        title: 'Copy git clone Command',
        shortcut: ['Ctrl', 'C'],
        icon: <Copy size={14} />,
        onSelect: async () => {
          const cmd = `git clone ${current.clone_url}`;
          await callBridge('clipboard.copyText', { text: cmd });
          showToast(`Copied: ${cmd}`);
        },
      },
      {
        id: 'open-issues',
        title: 'Open Issues',
        shortcut: ['Ctrl', 'I'],
        icon: <ExternalLink size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: `${current.html_url}/issues` }),
      },
      {
        id: 'open-prs',
        title: 'Open Pull Requests',
        shortcut: ['Ctrl', 'P'],
        icon: <GitBranch size={14} />,
        onSelect: () => callBridge('quicklinks.open', { url: `${current.html_url}/pulls` }),
      },
    ]);
  }, [current, query, setActions, showToast]);

  return (
    <div className="ray-scroll">
      {!query.trim() ? (
        <div className="ray-empty">
          <GitBranch size={28} opacity={0.45} />
          <div>Type a repository name or topic to search GitHub live</div>
        </div>
      ) : loading && repos.length === 0 ? (
        <div className="ray-empty">Searching GitHub for "{query.trim()}"...</div>
      ) : repos.length === 0 ? (
        <div className="ray-empty">No repositories found for "{query.trim()}"</div>
      ) : (
        repos.map((r, idx) => (
          <div
            key={r.id}
            ref={(el) => { rowRefs.current[idx] = el; }}
            className={`ray-row ${idx === selectedIndex ? 'is-selected' : ''}`}
            onMouseMove={(e) => selectOnHover(e, idx, selectedIndex, setSelectedIndex)}
            onClick={() => setSelectedIndex(idx)}
            onDoubleClick={() => callBridge('quicklinks.open', { url: r.html_url })}
          >
            <div className="ray-row-icon"><GitBranch size={14} style={{ color: 'var(--color-text-primary)' }} /></div>
            <div className="ray-row-main">
              <span className="ray-row-title">{r.full_name}</span>
              {r.description && <span className="ray-row-subtitle">{r.description}</span>}
            </div>
            <div className="ray-row-accessories">
              {r.language && <span className="ray-tag">{r.language}</span>}
              <span className="ray-tag" style={{ display: 'inline-flex', alignItems: 'center', gap: 3 }}>
                <Star size={10} /> {r.stargazers_count >= 1000 ? `${(r.stargazers_count / 1000).toFixed(1)}k` : r.stargazers_count}
              </span>
            </div>
          </div>
        ))
      )}
    </div>
  );
};
