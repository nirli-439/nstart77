export const AGENTS = [
  { id: 'codex', label: 'Codex' },
  { id: 'agy', label: 'Antigravity' },
  { id: 'claude', label: 'Claude Code' },
  { id: 'gemini', label: 'Gemini CLI' },
] as const;

export type AgentPrompt = { agent: typeof AGENTS[number]; task: string };

/** A name by itself is still an ordinary search. Only a complete prefix starts a task. */
export function parseAgentPrompt(query: string): AgentPrompt | null {
  const match = /^(\S+)\s+([\s\S]+)$/.exec(query.trim());
  if (!match) return null;
  const key = match[1].toLowerCase();
  const agent = AGENTS.find(a => a.id === key || (key === 'antigravity' && a.id === 'agy'));
  return agent ? { agent, task: match[2] } : null;
}
