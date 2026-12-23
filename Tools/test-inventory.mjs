#!/usr/bin/env node
/**
 * Test inventory proof (alternative evidence for P-26 / #121 while the code coverage package
 * `com.unity.testtools.codecoverage` awaits confirmation in issue #173).
 *
 * Counts test files and [Test]/[UnityTest]/[TestCase] methods per module for the Unity EditMode /
 * PlayMode suites and the web Vitest / e2e suites. It is a reviewable inventory, NOT line/branch
 * coverage; thresholds remain owned by docs/05 §2.1 and the tbd issue.
 *
 * Usage: node Tools/test-inventory.mjs [--json]
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const asJson = process.argv.includes('--json');

const MODULES = [
  ['M01 机型模型', /robotmodelloader/i],
  ['M02 运动学', /kinematics/i],
  ['M03 轨迹规划', /motion/i],
  ['M04 动力学', /dynamics/i],
  ['M05 碰撞', /collision/i],
  ['M06 示教与点动', /(teaching|jog)/i],
  ['M07 工况', /scenarios/i],
  ['M08 遥测与导出', /(telemetry|golden)/i],
  ['M09 仿真核心与集成', /(simulation|simulationclock|integration|acceptance|phaseab|refactor)/i],
  ['M11 桥', /bridge/i],
  ['外壳与启动链', /(bootstrap|phase2|phase3|phasec)/i],
];

function moduleOf(group, relativePath) {
  if (group === 'Web/Vitest') return 'M10 Web 前端';
  if (group === 'Web/e2e') return 'M10 Web e2e';
  for (const [name, pattern] of MODULES) {
    if (pattern.test(relativePath)) return name;
  }
  return '其他';
}

function walk(directory, extension, found = []) {
  if (!fs.existsSync(directory)) return found;
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) walk(full, extension, found);
    else if (entry.name.endsWith(extension)) found.push(full);
  }
  return found;
}

function countMatches(text, pattern) {
  let count = 0;
  let match;
  while ((match = pattern.exec(text)) !== null) count++;
  return count;
}

const groups = new Map();
function add(group, file, tests) {
  const key = group + '/' + file;
  groups.set(key, { group, file, tests });
}

for (const suite of ['EditMode', 'PlayMode']) {
  const root = path.join(repoRoot, 'Assets', 'Tests', suite);
  for (const file of walk(root, '.cs')) {
    const relative = path.relative(root, file).replace(/\\/g, '/');
    const text = fs.readFileSync(file, 'utf8');
    const tests = countMatches(text, /\[(Test|UnityTest|TestCase)\b/g);
    add(suite, relative, tests);
  }
}

const webTestsRoot = path.join(repoRoot, 'web', 'tests');
for (const file of fs.readdirSync(webTestsRoot)) {
  const full = path.join(webTestsRoot, file);
  if (file.endsWith('.test.ts')) {
    const text = fs.readFileSync(full, 'utf8');
    const tests = countMatches(text, /\b(it|test)\s*\(/g);
    add('Web/Vitest', file, tests);
  } else if (file.endsWith('.cjs')) {
    add('Web/e2e', file, 0);
  }
}

const entries = [...groups.values()].sort((a, b) =>
  a.group === b.group ? a.file.localeCompare(b.file) : a.group.localeCompare(b.group));
const byModule = new Map();
for (const entry of entries) {
  if (entry.group === 'Web/e2e') continue;
  const module = moduleOf(entry.group, entry.file);
  const bucket = byModule.get(module) ?? { files: 0, tests: 0 };
  bucket.files++;
  bucket.tests += entry.tests;
  byModule.set(module, bucket);
}

const totals = {
  files: entries.length,
  tests: entries.reduce((sum, entry) => sum + entry.tests, 0),
  e2eScripts: entries.filter((entry) => entry.group === 'Web/e2e').length,
};

if (asJson) {
  console.log(JSON.stringify({
    generatedAt: new Date().toISOString(),
    note: 'Inventory only; code coverage thresholds await issue #173 (com.unity.testtools.codecoverage).',
    modules: Object.fromEntries([...byModule.entries()].sort(([a], [b]) => a.localeCompare(b))),
    totals,
    entries,
  }, null, 2));
} else {
  console.log('module\tfiles\ttests');
  for (const [module, bucket] of [...byModule.entries()].sort(([a], [b]) => a.localeCompare(b))) {
    console.log(`${module}\t${bucket.files}\t${bucket.tests}`);
  }
  console.log(`TOTAL\t${totals.files}\t${totals.tests} (e2e scripts: ${totals.e2eScripts})`);
  console.log('note: inventory only; line/branch coverage thresholds await #173 (com.unity.testtools.codecoverage).');
}
