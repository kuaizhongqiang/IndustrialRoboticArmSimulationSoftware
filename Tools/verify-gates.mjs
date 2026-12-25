#!/usr/bin/env node
/**
 * Stage-R gate harness (W10): runs the host-side gates that do not need the Tuanjie editor in one
 * repeatable pass and prints a PASS/FAIL summary with exit codes.
 *
 * Gates:
 *   - contract     : node Tools/verify-contract.mjs
 *   - links        : node Tools/check-links.mjs
 *   - tools:test   : node Tools/test-compare-csv.mjs
 *   - web:typecheck: npm run typecheck (web/)
 *   - web:test     : npm test (web/)
 *   - web:build    : npm run build (web/)
 *   - addressables : node Tools/verify-addressables-build.mjs
 *   - cli:build    : dotnet build cli
 *   - cli:doctor   : dotnet run --project cli -- doctor
 *   - cli:test     : node Tools/test-cli.mjs (three scenarios + program replay + determinism)
 *
 * Unity gates (EditMode / PlayMode full runs) need the editor and are listed in Tools/GATES.md.
 * The real-browser WebGL main-path e2e is opt-in (needs Playwright + Chromium/Edge) and documented
 * there as well.
 *
 * Usage: node Tools/verify-gates.mjs [--skip-cli] [--skip-addressables] [--skip-web] [--skip-tools]
 * Exit: 0 only when every executed gate passed.
 */
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const webRoot = path.join(repoRoot, 'web');
const node = process.execPath;
const skip = new Set(process.argv.slice(2).filter((arg) => arg.startsWith('--skip-')));
const isWindows = process.platform === 'win32';
const npm = isWindows ? 'npm.cmd' : 'npm';

/** @returns {{id: string, ok: boolean, exit: number|null, seconds: number}} */
function runGate(id, command, args, cwd) {
  const started = Date.now();
  console.log(`\n[gates] > ${id}: ${command} ${args.join(' ')}  (cwd=${path.relative(repoRoot, cwd) || '.'})`);
  if (command === npm && !fs.existsSync(path.join(cwd, 'package.json'))) {
    console.error(`[gates] ${id}: package.json not found in ${cwd}`);
    return { id, ok: false, exit: null, seconds: 0 };
  }
  const result = spawnSync(command, args, {
    cwd,
    stdio: 'inherit',
    // Windows npm is a .cmd shim and needs a shell to spawn from Node.
    shell: isWindows && command === npm,
  });
  if (result.error) {
    console.error(`[gates] ${id}: failed to spawn: ${result.error.message}`);
  }
  const seconds = (Date.now() - started) / 1000;
  const ok = !result.error && result.status === 0;
  console.log(`[gates] ${ok ? 'PASS' : 'FAIL'} ${id} (exit=${result.status}, ${seconds.toFixed(1)}s)`);
  return { id, ok, exit: result.status, seconds };
}

const results = [];
const gates = [];

if (!skip.has('--skip-contract')) {
  gates.push(['contract', node, ['Tools/verify-contract.mjs'], repoRoot]);
}
if (!skip.has('--skip-links')) {
  gates.push(['links', node, ['Tools/check-links.mjs'], repoRoot]);
}
if (!skip.has('--skip-tools')) {
  gates.push(['tools:test', node, ['Tools/test-compare-csv.mjs'], repoRoot]);
}
if (!skip.has('--skip-web')) {
  gates.push(['web:typecheck', npm, ['run', 'typecheck'], webRoot]);
  gates.push(['web:test', npm, ['test'], webRoot]);
  gates.push(['web:build', npm, ['run', 'build'], webRoot]);
}
if (!skip.has('--skip-addressables')) {
  gates.push(['addressables', node, ['Tools/verify-addressables-build.mjs'], repoRoot]);
}
if (!skip.has('--skip-cli')) {
  gates.push(['cli:build', 'dotnet', ['build', 'cli', '--nologo', '-v', 'minimal'], repoRoot]);
  gates.push(['cli:doctor', 'dotnet', ['run', '--project', 'cli', '--no-build', '--', 'doctor'], repoRoot]);
  gates.push(['cli:test', node, ['Tools/test-cli.mjs'], repoRoot]);
}

for (const [id, command, args, cwd] of gates) {
  const result = runGate(id, command, args, cwd);
  results.push(result);
  if (!result.ok) {
    // Fail fast: a broken earlier gate explains later failures; rerun with --skip-* to narrow.
    break;
  }
}

console.log('\n[gates] ===== summary =====');
for (const result of results) {
  console.log(`[gates] ${result.ok ? 'PASS' : 'FAIL'} ${result.id} exit=${result.exit} (${result.seconds.toFixed(1)}s)`);
}
const skipped = gates.length > results.length ? gates.slice(results.length).map(([id]) => id) : [];
if (skipped.length > 0) {
  console.log(`[gates] NOT RUN: ${skipped.join(', ')}`);
}
console.log('[gates] Unity gates (EditMode / PlayMode full runs) are not part of this script; see Tools/GATES.md.');
const failed = results.some((result) => !result.ok);
process.exit(failed ? 1 : 0);
