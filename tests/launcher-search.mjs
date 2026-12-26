// node --experimental-strip-types --test tests/launcher-search.mjs
import assert from 'node:assert/strict';
import test from 'node:test';
import { parseAgentPrompt } from '../frontend/src/lib/agentPrompt.ts';
import { fuzzyMatch } from '../frontend/src/lib/fuzzy.ts';
import { fileScore, matchLocal } from '../frontend/src/lib/localSearch.ts';
import { detectScopePrefix, loadSearchHistory, parseCmdQuery, rootPlaceholderHints } from '../frontend/src/lib/searchBar.ts';

test('cmd runs only an explicit command and does not consume other scopes', () => {
  assert.equal(parseCmdQuery('  CmD   dir "A & B" | sort  '), 'dir "A & B" | sort');
  assert.equal(parseCmdQuery('cmd echo שלום && ver'), 'echo שלום && ver');
  for (const q of ['cmd', 'cmd  ', 'cmd.exe', 'cmdlet', 'files cmd notes', 'codex cmd dir', 'cmd echo one\necho two']) {
    assert.equal(parseCmdQuery(q), null);
  }
  assert.equal(detectScopePrefix('cmd dir', true), null);
  assert.equal(detectScopePrefix('command settings', true).scope.id, 'commands');
  assert.equal(detectScopePrefix('commands settings').scope.id, 'commands');
  globalThis.window = { localStorage: { getItem: () => JSON.stringify(['cmd settings', 'cmd']) } };
  try {
    assert.deepEqual(loadSearchHistory(), ['command settings', 'cmd']);
  } finally {
    delete globalThis.window;
  }
});

test('only a complete tool name plus text starts a Herdr task', () => {
  for (const q of ['codex', 'agy   ', 'codex.exe file', 'my codex task', 'files codex notes', 'claude.md', 'cmd hello']) {
    assert.equal(parseAgentPrompt(q), null);
  }
  const task = 'Review "UI & API"  --help | %PATH%\nבדיקה 😀';
  for (const key of ['codex', 'agy', 'claude', 'gemini', 'antigravity']) {
    const prompt = parseAgentPrompt(`  ${key.toUpperCase()}   ${task}  `);
    assert.equal(prompt.agent.id, key === 'antigravity' ? 'agy' : key);
    assert.equal(prompt.task, task);
  }
  assert.equal(detectScopePrefix('files codex notes').rest, 'codex notes');
  assert.equal(detectScopePrefix('notes tax receipts', true), null);
  assert.equal(detectScopePrefix('notes tax receipts', false).scope.id, 'notes');
});

test('match executable filenames and aliases without matching their folders', () => {
  const match = q => matchLocal(q, 'Visual Studio Code', undefined, undefined, [], 'C:\\Desktop\\Tools\\Code.exe');
  assert.equal(match('desktop'), null);
  assert.equal(match('tools'), null);
  assert.ok(match('code.EXE').score > match('Visual').score);
  assert.ok(match('code').score > match('vsc').score);
  assert.equal(matchLocal('code', 'Code', { enabled: false }), null);
  assert.ok(matchLocal('vs', 'Visual Studio', { enabled: true, alias: 'VS' }).score > matchLocal('vs', 'VS').score);
});

test('exact names outrank loose pins and frequent prefixes, including long queries', () => {
  const pin = { enabled: true, pinned: true };
  const usage = { count: 1000, lastUsedAt: Date.now() };
  assert.ok(fileScore('exact', 0) > matchLocal('docs', 'Documents', pin, usage).score);
  assert.ok(fileScore('stem', 0) > matchLocal('docs', 'Docs Preview', pin, usage).score);
  assert.ok(matchLocal('docs', 'Docs').score > fileScore('stem', 0));
  assert.ok(fileScore('prefix', 4) > fileScore('contains', 0));
  assert.ok(fileScore('mixed', 0) > fileScore('path', 0));
  assert.ok(fileScore('exact', 0) > fileScore('exact', 1));
  assert.ok(fuzzyMatch('longfilename', 'long_filename').score < fileScore('prefix', 0));
});

test('keyword weight is independent of ordering', () => {
  const words = ['foo bar', 'xxfooxx'];
  assert.deepEqual(fuzzyMatch('foo', 'abc', words), fuzzyMatch('foo', 'abc', words.reverse()));
  assert.deepEqual(fuzzyMatch('foo', 'f_o_o', ['foo']).indices, []);
});

test('simple hints respect Herdr and hide advanced features', () => {
  const hints = herdr => rootPlaceholderHints({ simple: true, herdr, bangs: true, scopes: true }).join(' ');
  assert.match(hints(true), /codex/);
  assert.doesNotMatch(hints(false), /codex|agy|Shell|weather|YouTube/);
});
