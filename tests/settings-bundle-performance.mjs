// Run after build.ps1: node tests/settings-bundle-performance.mjs
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { gzipSync } from 'node:zlib';
import assert from 'node:assert/strict';

const assets = resolve('host/wwwroot');
const manifest = JSON.parse(readFileSync(resolve(assets, '.vite/manifest.json'), 'utf8'));
const files = new Set();
function collect(key) {
  const item = manifest[key];
  assert(item, `Missing manifest entry: ${key}`);
  if (files.has(item.file)) return;
  files.add(item.file);
  for (const dependency of item.imports ?? []) collect(dependency);
}
const main = Object.keys(manifest).find(key => manifest[key].isEntry);
collect(main);
collect('src/apps/SettingsApp.tsx');
// Vite keys a chunk by source path or by chunk name depending on what else imports it, so look it up by output file.
const launcher = Object.values(manifest).find(item => /\/LauncherApp-[^/]+\.js$/.test(item.file));
assert(launcher, 'Missing launcher chunk');
assert(!files.has(launcher.file), 'Settings must not eagerly load the launcher');
let bytes = 0;
let gzip = 0;
for (const file of files) {
  if (!file.endsWith('.js')) continue;
  const content = readFileSync(resolve(assets, file));
  bytes += content.length;
  gzip += gzipSync(content).length;
}
// Measured v1.30.3 single-bundle baseline before window-level splitting.
const baseline = 881615;
assert(bytes < baseline * 0.9, 'Settings startup JS should be at least 10% smaller than the baseline');
console.log(JSON.stringify({ baselineBytes: baseline, settingsStartupBytes: bytes, gzipBytes: gzip,
  reductionPercent: Math.round((1 - bytes / baseline) * 100), files: [...files] }, null, 2));
