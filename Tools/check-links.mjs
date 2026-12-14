#!/usr/bin/env node
// Markdown link and anchor gate for the documentation set.
//
// Verifies every relative link in docs/**/*.md and AGENTS.md: the target file must exist and,
// when a #anchor is present, the anchor must match a heading slug of the target document.
// External http(s) links are counted but not fetched (the gate must run offline).
//
// Usage: node Tools/check-links.mjs [--verbose]
// Exit codes: 0 every link resolves, 1 at least one broken link.

import { readFileSync, readdirSync, statSync, existsSync } from 'node:fs';
import { dirname, join, relative, resolve, extname, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const verbose = process.argv.includes('--verbose');

function walkMarkdown(directory, collected) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    if (entry.name.startsWith('.') || entry.name === 'node_modules') continue;
    const full = join(directory, entry.name);
    if (entry.isDirectory()) {
      walkMarkdown(full, collected);
    } else if (extname(entry.name).toLowerCase() === '.md') {
      collected.push(full);
    }
  }
  return collected;
}

/**
 * GitHub-style heading slug: lower case, punctuation removed, and every whitespace character
 * becomes one hyphen (consecutive spaces therefore produce consecutive hyphens, matching
 * github-slugger; collapsing them would fail on headings such as "4.1 搬运（Pick & Place）").
 */
function slugify(heading) {
  return heading
    .trim()
    .toLowerCase()
    .replace(/[^\p{L}\p{N}\s_-]/gu, '')
    .replace(/\s/gu, '-');
}

/** Collects every heading slug and its de-duplicated variants (-1, -2, ...). */
function collectAnchors(text) {
  const anchors = new Set();
  const seen = new Map();
  const fence = /^\s*```/;
  let insideFence = false;

  for (const rawLine of text.split(/\r?\n/u)) {
    if (fence.test(rawLine)) {
      insideFence = !insideFence;
      continue;
    }
    if (insideFence) continue;

    const match = /^(#{1,6})\s+(.*)$/u.exec(rawLine);
    if (!match) continue;

    const base = slugify(match[2].replace(/\s*#+\s*$/u, ''));
    const count = seen.get(base) ?? 0;
    seen.set(base, count + 1);
    anchors.add(count === 0 ? base : `${base}-${count}`);
    anchors.add(base);
  }

  return anchors;
}

/** Strips inline code spans so commented-out examples do not count as links. */
function stripCodeSpans(line) {
  return line.replace(/`[^`]*`/gu, '');
}

const files = [...walkMarkdown(join(repoRoot, 'docs'), []), join(repoRoot, 'AGENTS.md')].filter(
  (file) => existsSync(file),
);

const anchorCache = new Map();
function anchorsOf(file) {
  if (!anchorCache.has(file)) {
    anchorCache.set(file, collectAnchors(readFileSync(file, 'utf8')));
  }
  return anchorCache.get(file);
}

const linkPattern = /\[[^\]]*\]\(([^)\s]+)(?:\s+"[^"]*")?\)/gu;
const failures = [];
let checked = 0;
let external = 0;
let anchorsChecked = 0;

for (const file of files) {
  const lines = readFileSync(file, 'utf8').split(/\r?\n/u);
  let insideFence = false;

  for (let index = 0; index < lines.length; index++) {
    const raw = lines[index];
    if (/^\s*```/u.test(raw)) {
      insideFence = !insideFence;
      continue;
    }
    if (insideFence) continue;

    const line = stripCodeSpans(raw);
    linkPattern.lastIndex = 0;
    let match;
    while ((match = linkPattern.exec(line)) !== null) {
      const target = match[1];
      const where = `${relative(repoRoot, file)}:${index + 1}`;

      if (/^(https?:)?\/\//u.test(target) || target.startsWith('mailto:')) {
        external++;
        continue;
      }

      checked++;
      const [pathPart, anchorPart] = target.split('#');
      const targetFile = pathPart.length === 0 ? file : resolve(dirname(file), pathPart);
      const displayPath = relative(repoRoot, targetFile).split(sep).join('/');

      if (!existsSync(targetFile)) {
        failures.push(`${where} -> ${target} (missing file ${displayPath})`);
        continue;
      }

      if (anchorPart !== undefined && anchorPart.length > 0) {
        if (statSync(targetFile).isDirectory()) continue;
        const anchors = anchorsOf(targetFile);
        anchorsChecked++;
        if (!anchors.has(anchorPart) && !anchors.has(decodeURIComponent(anchorPart))) {
          failures.push(`${where} -> ${target} (missing anchor #${anchorPart} in ${displayPath})`);
        }
      }
    }
  }
}

const summary =
  `link-check: files=${files.length} relative=${checked} anchors=${anchorsChecked} ` +
  `external=${external} broken=${failures.length}`;

if (failures.length === 0) {
  console.log(`[OK] ${summary}`);
  process.exit(0);
}

console.error(`[FAIL] ${summary}`);
for (const failure of failures) {
  console.error(`  ${failure}`);
}
if (verbose) {
  console.error('Run with a narrower scope or fix the targets above.');
}
process.exit(1);
