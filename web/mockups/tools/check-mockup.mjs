#!/usr/bin/env node
/**
 * check-mockup.mjs - zero-dependency static gate for web/mockups.
 * Rules: R-EXT R-EMOJI R-PATH R-TOKEN R-BAL R-REF R-GLASS R-JS R-SHOT R-STAGE R-FLOAT R-GLASS2
 * Exit codes: 0 = pass / 1 = violation or self-test failure / 2 = missing input.
 * Only Node built-in modules are used (fs, path, vm, url).
 */
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_ROOT = path.resolve(HERE, '..');
const SCAN_EXTS = new Set(['.html', '.css', '.js', '.mjs']);
const SKIP_DIRS = new Set(['node_modules', '.git', 'out', 'tools']);

function lineOf(text, index) {
  return text.slice(0, Math.max(0, index)).split('\n').length;
}

// Blank out CSS comments but keep length/newlines so line numbers stay accurate.
function stripCommentsKeepLines(text) {
  return text.replace(/\/\*[\s\S]*?\*\//g, (s) => s.replace(/[^\n]/g, ' '));
}

// Extract an alpha channel from a CSS color value (rgba / rgb-slash / 8-digit hex).
function parseAlpha(value) {
  let m = /\brgba?\(\s*[\d.]+\s*,\s*[\d.]+\s*,\s*[\d.]+\s*,\s*([\d.]+)\s*\)/i.exec(value);
  if (m) return parseFloat(m[1]);
  m = /\brgba?\(\s*[\d.]+\s+[\d.]+\s+[\d.]+\s*\/\s*([\d.]+)\s*\)/i.exec(value);
  if (m) return parseFloat(m[1]);
  m = /#([0-9a-f]{8})\b/i.exec(value);
  if (m) return parseInt(m[1].slice(6, 8), 16) / 255;
  if (/\brgba?\(/i.test(value)) return 1; // rgb() without alpha is opaque
  return null;
}

function decodeEntities(s) {
  let prev;
  for (let i = 0; i < 4 && s !== prev; i++) {
    prev = s;
    s = s.replace(/&#x([0-9a-fA-F]+);/g, (_, h) => {
      try { return String.fromCodePoint(parseInt(h, 16)); } catch { return ''; }
    });
    s = s.replace(/&#(\d+);/g, (_, d) => {
      try { return String.fromCodePoint(parseInt(d, 10)); } catch { return ''; }
    });
    s = s.replace(/&(amp|lt|gt|quot|apos|nbsp|colon);/g, (_, n) => ({
      amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: '\u00A0', colon: ':'
    })[n]);
  }
  return s;
}

// ---------------- rules: (text, ctx) => [{ line, message }] ----------------

// R-EXT: external links / CDN / remote fonts (http(s) or protocol-relative in url()/@import)
function ruleExt(text) {
  const out = [];
  const re = /(https?:\/\/)|((?:url\(|@import)\s*['"]?\/\/)/g;
  let m;
  while ((m = re.exec(text))) {
    out.push({ line: lineOf(text, m.index), message: `external link/CDN: ${m[0].slice(0, 60)}` });
  }
  return out;
}

// R-EMOJI: decode HTML entities (incl. double-encoded) before scanning pictographs
function ruleEmoji(text) {
  const out = [];
  const decoded = decodeEntities(text);
  const re = /[\u{1F000}-\u{1FAFF}\u{2600}-\u{27BF}\u{FE0F}\u{20E3}]/gu;
  let m;
  while ((m = re.exec(decoded))) {
    out.push({
      line: lineOf(decoded, m.index),
      message: `emoji/pictograph U+${m[0].codePointAt(0).toString(16).toUpperCase()}`
    });
  }
  return out;
}

// R-PATH: local absolute paths (X:/, /Users/, /home/, file://)
function rulePath(text) {
  const out = [];
  const re = /\b[A-Za-z]:[\\/]|\/Users\/|\/home\/|file:\/\//g;
  let m;
  while ((m = re.exec(text))) {
    out.push({ line: lineOf(text, m.index), message: `absolute path: ${m[0]}` });
  }
  return out;
}

function collectDefinedTokens(cssText) {
  const set = new Set();
  const re = /(--[A-Za-z0-9_-]+)\s*:/g;
  // Strip CSS comments so example text / separator dashes are not mistaken for definitions.
  const clean = cssText.replace(/\/\*[\s\S]*?\*\//g, '');
  let m;
  while ((m = re.exec(clean))) set.add(m[1]);
  return set;
}

// R-TOKEN: var(--x) not defined in tokens.css
function ruleToken(text, ctx) {
  const out = [];
  const defined = ctx.definedTokens || new Set();
  // Any reference to an undefined token fails, including var(--x, fallback) forms.
  const re = /var\(\s*(--[A-Za-z0-9_-]+)/g;
  let m;
  while ((m = re.exec(text))) {
    if (!defined.has(m[1])) {
      out.push({ line: lineOf(text, m.index), message: `undefined CSS token ${m[1]}` });
    }
  }
  return out;
}

const VOID_TAGS = new Set(['area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input',
  'link', 'meta', 'param', 'source', 'track', 'wbr', 'command', 'keygen']);

// R-BAL: HTML open/close tag counts must match (void elements ignored)
function ruleBal(text, ctx) {
  if (ctx.ext !== 'html') return [];
  const out = [];
  let s = text.replace(/<!--[\s\S]*?-->/g, '').replace(/<!DOCTYPE[^>]*>/gi, '');
  s = s.replace(/(<script\b[^>]*>)[\s\S]*?(<\/script>)/gi, '$1$2');
  s = s.replace(/(<style\b[^>]*>)[\s\S]*?(<\/style>)/gi, '$1$2');
  const tagRe = /<\/?([A-Za-z][\w-]*)\b[^>]*>/g;
  const counts = new Map();
  const first = new Map();
  let m;
  while ((m = tagRe.exec(s))) {
    const name = m[1].toLowerCase();
    if (VOID_TAGS.has(name)) continue;
    if (/\/>$/.test(m[0].trim())) continue;
    const closing = m[0].startsWith('</');
    counts.set(name, (counts.get(name) || 0) + (closing ? -1 : 1));
    if (!first.has(name)) first.set(name, m.index);
  }
  for (const [name, diff] of counts) {
    if (diff !== 0) {
      out.push({
        line: lineOf(s, first.get(name)),
        message: `unbalanced tag <${name}> (delta ${diff > 0 ? '+' : ''}${diff})`
      });
    }
  }
  return out;
}

// R-REF: link/script/img href/src pointing to a missing local file
function ruleRef(text, ctx) {
  if (ctx.ext !== 'html') return [];
  const out = [];
  const re = /<(?:link|script|img)\b[^>]*?\b(?:href|src)\s*=\s*["']([^"']+)["'][^>]*>/gi;
  let m;
  while ((m = re.exec(text))) {
    const ref = m[1].trim();
    if (!ref || /^(?:https?:)?\/\//.test(ref) || ref.startsWith('#') || /^(?:data|javascript|blob):/i.test(ref)) continue;
    const exists = ctx.refChecker ? ctx.refChecker(ref) : true;
    if (!exists) out.push({ line: lineOf(text, m.index), message: `dangling local reference: ${ref}` });
  }
  return out;
}

// A high alpha on a rim/border/shadow/highlight is not a glass fill; exempt it.
function isNonFillContext(text, idx) {
  const start = text.lastIndexOf('\n', idx - 1) + 1;
  const end = text.indexOf('\n', idx);
  const line = text.slice(start, end === -1 ? text.length : end);
  return /\b(?:rim|border|outline|shadow|highlight|stroke|ring|backdrop|scrim|overlay|mask)\b/i.test(line);
}

// R-GLASS: fill alpha > 0.55, or a glass component missing --glass-rim
function checkGlassBody(body, baseLine, out) {
  const at = (idx) => baseLine + lineOf(body, idx) - 1;
  const fnRe = /\b(rgba|hsla)\([^,)]+,[^)]*\)/gi;
  let m;
  while ((m = fnRe.exec(body))) {
    const parts = m[0].replace(/^\w+\(/, '').replace(/\)$/, '').split(',');
    const alpha = parseFloat(parts[parts.length - 1]);
    if (!Number.isNaN(alpha) && alpha > 0.55 && !isNonFillContext(body, m.index)) {
      out.push({ line: at(m.index), message: `glass fill opacity ${alpha} > 0.55` });
    }
  }
  const slashRe = /\brgba?\(\s*[\d.]+\s+[\d.]+\s+[\d.]+\s*\/\s*(0?\.\d+|1(?:\.0+)?)\s*\)/gi;
  while ((m = slashRe.exec(body))) {
    const a = parseFloat(m[1]);
    if (!Number.isNaN(a) && a > 0.55 && !isNonFillContext(body, m.index)) {
      out.push({ line: at(m.index), message: `glass fill opacity ${a} > 0.55` });
    }
  }
  const hexRe = /#([0-9a-f]{8})\b/gi;
  while ((m = hexRe.exec(body))) {
    const a = parseInt(m[1].slice(6, 8), 16) / 255;
    if (a > 0.55 && !isNonFillContext(body, m.index)) {
      out.push({ line: at(m.index), message: `glass fill opacity ${a.toFixed(2)} > 0.55` });
    }
  }
  const blockRe = /([^{}]*glass[^{}]*)\{([^{}]*)\}/gi;
  while ((m = blockRe.exec(body))) {
    if (!/--glass-rim/.test(m[2])) {
      out.push({ line: at(m.index), message: 'glass component missing --glass-rim' });
    }
  }
}

function ruleGlass(text, ctx) {
  const out = [];
  if (ctx && ctx.ext === 'html') {
    // REVIEW-ONLY inline <style> is the mockup shell, not product UI: skip the glass gate.
    const firstStyle = text.indexOf('<style');
    const head = text.slice(0, firstStyle === -1 ? text.length : firstStyle);
    if (/\bREVIEW-ONLY\b/i.test(head)) return out;
    // Inspect only <style> blocks; map inner line numbers back to the source file.
    const styleRe = /<style\b[^>]*>([\s\S]*?)<\/style>/gi;
    let sm;
    while ((sm = styleRe.exec(text))) {
      const innerStart = sm.index + sm[0].indexOf(sm[1]);
      checkGlassBody(sm[1], lineOf(text, innerStart), out);
    }
  } else {
    checkGlassBody(text, 1, out);
  }
  return out;
}

// R-JS: syntax check via node:vm Script; strip ESM syntax first so .mjs/.js both work
function stripEsm(code) {
  return code
    .replace(/\bimport\.meta\b/g, '({})')
    .replace(/^\s*import\s+[\s\S]*?\bfrom\s*['"][^'"]+['"]\s*;?[ \t]*$/gm, '')
    .replace(/^\s*import\s*\{[^}]*\}\s*from\s*['"][^'"]+['"]\s*;?[ \t]*$/gm, '')
    .replace(/^\s*import\s*['"][^'"]+['"]\s*;?[ \t]*$/gm, '')
    .replace(/^\s*export\s+default\s+/gm, '')
    .replace(/^\s*export\s*\{[^}]*\}\s*;?[ \t]*$/gm, '')
    .replace(/^\s*export\s+/gm, '');
}

function syntaxFindings(code, line) {
  const out = [];
  if (!code.trim()) return out;
  try {
    new vm.Script(code, { filename: 'snippet' });
    return out;
  } catch (e) {
    const stripped = stripEsm(code);
    if (stripped !== code) {
      try {
        new vm.Script(stripped, { filename: 'snippet' });
        return out;
      } catch (e2) {
        out.push({ line, message: `JS syntax error: ${String(e2.message).split('\n')[0]}` });
        return out;
      }
    }
    out.push({ line, message: `JS syntax error: ${String(e.message).split('\n')[0]}` });
    return out;
  }
}

function ruleJs(text, ctx) {
  const out = [];
  if (ctx.ext === 'html') {
    const re = /<script\b[^>]*>([\s\S]*?)<\/script>/gi;
    let m;
    while ((m = re.exec(text))) {
      out.push(...syntaxFindings(m[1], lineOf(text, m.index)));
    }
  } else if (ctx.ext === 'js' || ctx.ext === 'mjs') {
    out.push(...syntaxFindings(text, 1));
  }
  return out;
}

// R-SHOT: every SCREENS array entry must have a unique id
function ruleShot(text, ctx) {
  const out = [];
  if (!['html', 'js', 'mjs'].includes(ctx.ext)) return out;
  // Match the actual SCREENS array declaration (not the word in comments), bounded to its [ ... ].
  const decl = /\bSCREENS\s*=\s*\[([\s\S]*?)\]/.exec(text);
  if (!decl) return out;
  const body = decl[1];
  const re = /\bid\s*:\s*['"]([^'"]+)['"]/g;
  const ids = [];
  let m;
  while ((m = re.exec(body))) ids.push(m[1]);
  const seen = new Set();
  const dup = new Set();
  for (const id of ids) { if (seen.has(id)) dup.add(id); else seen.add(id); }
  for (const id of dup) {
    out.push({ line: lineOf(text, decl.index), message: `duplicate SCREENS id: ${id}` });
  }
  return out;
}

// R-STAGE: .stage is defined in components.css (component layer, v2 contract §6).
// mockups.html only carries review overrides (.shot-frame .stage{width/height:100%}) and is exempt.
function ruleStage(text, ctx) {
  const out = [];
  if (!/components\.css$/i.test(ctx.filePath || '')) return out;
  const clean = stripCommentsKeepLines(text);
  const blockRe = /([^{}]+)\{([^{}]+)\}/g;
  let m;
  let found = false;
  while ((m = blockRe.exec(clean))) {
    const selector = m[1];
    if (!/\.stage(?![-\w])/.test(selector)) continue;
    found = true;
    const body = m[2];
    const line = lineOf(clean, m.index);
    const hasPosition = /\bposition\s*:\s*(?:fixed|absolute)\b/i.test(body);
    const hasInset = /\binset\s*:\s*0(?:px)?\b/i.test(body) ||
      (/\btop\s*:\s*0(?:px)?\b/i.test(body) && /\bright\s*:\s*0(?:px)?\b/i.test(body) &&
       /\bbottom\s*:\s*0(?:px)?\b/i.test(body) && /\bleft\s*:\s*0(?:px)?\b/i.test(body));
    const wm = /\bwidth\s*:\s*([^;}]+)/i.exec(body);
    let widthOk = true;
    if (wm) widthOk = /^(100vw|100%|100dvw)$/i.test(wm[1].trim());
    if (!hasPosition) out.push({ line, message: '.stage requires position:fixed or position:absolute' });
    if (!hasInset) out.push({ line, message: '.stage requires inset:0 (or top/right/bottom/left:0)' });
    if (!widthOk) out.push({ line, message: `.stage width must be 100vw/100%, not a centered placeholder (found ${wm[1].trim()})` });
  }
  if (!found) out.push({ line: 1, message: 'components.css missing a .stage rule' });
  return out;
}

// R-FLOAT (global, cross-file): components.css .float carries the expanded default
// state plus a .is-collapsed override + transition. mockups.html may use is-collapsed
// statically (class="...") or dynamically (classList.toggle/add/remove("is-collapsed")).
function ruleFloat(text, ctx) {
  const out = [];
  const files = ctx.files;
  if (!files) return out;
  let css = '';
  let html = '';
  for (const [rel, content] of files) {
    if (/components\.css$/i.test(rel)) css = content;
    if (/\.html$/i.test(rel)) html = content;
  }
  const cleanCss = stripCommentsKeepLines(css);
  const hasFloat = /\.float(?![-\w])/.test(cleanCss);
  const hasCollapsed = /\.is-collapsed\b/.test(cleanCss);
  const floatBlock = /\.float(?![-\w])[^{}]*\{([^{}]*)\}/.exec(cleanCss);
  const hasTransition = !!floatBlock && /\btransition\s*:/i.test(floatBlock[1]);
  if (!hasFloat) {
    out.push({ line: 1, message: 'components.css missing .float base rule' });
  } else {
    if (!hasCollapsed) out.push({ line: 1, message: '.float missing .is-collapsed state' });
    if (!hasTransition) out.push({ line: 1, message: '.float base rule missing transition' });
  }
  // Expanded state needs no separate selector: the base .float rule is the default.
  const usageRe = /class\s*=\s*["'][^"']*\bis-collapsed\b[^"']*["']|classList\.(?:toggle|add|remove)\(\s*["']is-collapsed["']|["']is-collapsed["']/i;
  if (!usageRe.test(html)) {
    out.push({ line: 1, message: 'mockups.html has no is-collapsed class usage' });
  }
  return out;
}

// R-GLASS2: expanded-state --glass-fill alpha must be <= 0.38 (stricter than product max 0.55).
function ruleGlass2(text, ctx) {
  const out = [];
  const clean = stripCommentsKeepLines(text);
  const re = /--glass-fill(?![-\w])\s*:\s*([^;]+);?/gi;
  let m;
  while ((m = re.exec(clean))) {
    const alpha = parseAlpha(m[1].trim());
    if (alpha !== null && alpha > 0.38) {
      out.push({ line: lineOf(text, m.index), message: `--glass-fill alpha ${alpha} > 0.38 (expanded state must transmit the scene)` });
    }
  }
  return out;
}

const RULES = [
  { id: 'R-EXT', run: (t) => ruleExt(t) },
  { id: 'R-EMOJI', run: (t) => ruleEmoji(t) },
  { id: 'R-PATH', run: (t) => rulePath(t) },
  { id: 'R-TOKEN', run: (t, c) => ruleToken(t, c) },
  { id: 'R-BAL', run: (t, c) => ruleBal(t, c) },
  { id: 'R-REF', run: (t, c) => ruleRef(t, c) },
  { id: 'R-GLASS', run: (t, c) => ruleGlass(t, c) },
  { id: 'R-JS', run: (t, c) => ruleJs(t, c) },
  { id: 'R-SHOT', run: (t, c) => ruleShot(t, c) },
  { id: 'R-STAGE', run: (t, c) => ruleStage(t, c) },
  { id: 'R-FLOAT', run: (t, c) => ruleFloat(t, c), global: true },
  { id: 'R-GLASS2', run: (t, c) => ruleGlass2(t, c) },
];

// ---------------- self test (no dependency on real project files) ----------------

function buildCtx(ext, overrides = {}) {
  return {
    filePath: `self-test.${ext}`,
    ext,
    definedTokens: new Set(['--glass-rim', '--panel-fg', '--glass-fill']),
    refChecker: () => true,
    ...overrides,
  };
}

const CLEAN_SAMPLE = `<!DOCTYPE html>
<html lang="zh">
<head>
<meta charset="utf-8">
<link rel="stylesheet" href="tokens.css">
<style>
.glass { background: rgba(255,255,255,0.50); border: 1px solid var(--glass-rim); }
.panel { color: var(--panel-fg); }
</style>
</head>
<body>
<div class="glass panel">
<img src="logo.svg" alt="logo">
</div>
<script>
var SCREENS = [ { id: 'boot' }, { id: 'main-ready' } ];
</script>
</body>
</html>
`;

const NEG = [
  { id: 'R-EXT', text: '.x{ background: url(https://cdn.example.com/a.png); }', ctx: buildCtx('css') },
  { id: 'R-EMOJI', text: '<p>hi &#x1F600; &amp;#x1F601;</p>', ctx: buildCtx('html') },
  { id: 'R-PATH', text: 'src: url(file:///C:/Users/me/a.png);', ctx: buildCtx('css') },
  { id: 'R-TOKEN', text: '.x{ color: var(--undefined-xyz); background: var(--also-missing, #fff); }', ctx: buildCtx('css') },
  { id: 'R-BAL', text: '<div><span>text</div>', ctx: buildCtx('html') },
  { id: 'R-REF', text: '<img src="missing.png" alt="x">', ctx: buildCtx('html', { refChecker: () => false }) },
  { id: 'R-GLASS', text: '.glass{ background: rgba(255,255,255,0.8); }', ctx: buildCtx('css') },
  { id: 'R-JS', text: 'function broken( { return 1; ', ctx: buildCtx('js') },
  { id: 'R-SHOT', text: "var SCREENS = [ { id: 'boot' }, { id: 'boot' } ];", ctx: buildCtx('js') },
  { id: 'R-STAGE', text: '.stage{ position:fixed; inset:0; width:800px; height:600px; }', ctx: buildCtx('css', { filePath: 'components.css' }) },
  { id: 'R-FLOAT', text: '', ctx: buildCtx('global', { files: new Map([
    ['components.css', '.float{ transition: width 280ms; }'],
    ['mockups.html', '<section class="float is-expanded"></section>']
  ]) }) },
  { id: 'R-GLASS2', text: ':root{ --glass-fill: rgba(20,30,40,0.52); }', ctx: buildCtx('css') },
];

function selfTest() {
  const byId = new Map(RULES.map((r) => [r.id, r]));
  let ok = 0;
  const total = NEG.length;
  for (const tc of NEG) {
    const hits = byId.get(tc.id).run(tc.text, tc.ctx);
    if (hits.length > 0) {
      console.log(`[OK] ${tc.id}: negative detected (${hits.length} hit${hits.length > 1 ? 's' : ''})`);
      ok++;
    } else {
      console.log(`[FAIL] ${tc.id}: negative NOT detected`);
    }
  }
  const cleanHits = [];
  for (const rule of RULES) {
    for (const h of rule.run(CLEAN_SAMPLE, buildCtx('html'))) {
      cleanHits.push(`${rule.id}:${h.line} ${h.message}`);
    }
  }
  if (cleanHits.length === 0) {
    console.log('[OK] clean sample: 0 hits across 12 rules');
  } else {
    console.log(`[FAIL] clean sample: ${cleanHits.length} hit(s)`);
    for (const h of cleanHits) console.log(`  - ${h}`);
  }
  const pass = ok === total && cleanHits.length === 0;
  console.log(`[${pass ? 'OK' : 'FAIL'}] self-test: ${ok}/${total} negatives detected`);
  return pass;
}

// ---------------- scan driver ----------------

function collectFiles(root) {
  const out = [];
  (function walk(dir) {
    let entries;
    try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = path.join(dir, e.name);
      if (e.isDirectory()) {
        if (SKIP_DIRS.has(e.name) || e.name.startsWith('.')) continue;
        walk(p);
      } else if (SCAN_EXTS.has(path.extname(e.name).toLowerCase())) {
        out.push(p);
      }
    }
  })(root);
  return out.sort();
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes('--self-test')) {
    process.exit(selfTest() ? 0 : 1);
  }

  let root = DEFAULT_ROOT;
  const dIdx = args.indexOf('--dir');
  if (dIdx !== -1 && args[dIdx + 1]) {
    root = path.resolve(args[dIdx + 1]);
  } else {
    const pos = args.find((a) => !a.startsWith('--'));
    if (pos) root = path.resolve(pos);
  }

  if (!fs.existsSync(root) || !fs.statSync(root).isDirectory()) {
    console.error(`[FAIL] input directory not found: ${root}`);
    process.exit(2);
  }

  const files = collectFiles(root);
  if (files.length === 0) {
    console.error('[FAIL] gate: 0 files scanned (red, not a false green)');
    process.exit(1);
  }

  const tokensPath = path.join(root, 'tokens.css');
  let definedTokens = null;
  if (fs.existsSync(tokensPath)) {
    definedTokens = collectDefinedTokens(fs.readFileSync(tokensPath, 'utf8'));
  }

  const fileMap = new Map();
  for (const file of files) {
    fileMap.set(path.relative(root, file).replace(/\\/g, '/'), fs.readFileSync(file, 'utf8'));
  }

  let fails = 0;
  const report = (ruleId, rel, f) => {
    console.log(`[FAIL] ${ruleId} ${rel}:${f.line} ${f.message}`);
    fails++;
  };

  for (const file of files) {
    const ext = path.extname(file).toLowerCase().slice(1);
    const rel = path.relative(root, file).replace(/\\/g, '/');
    const text = fileMap.get(rel);
    const ctx = {
      filePath: file,
      ext,
      definedTokens,
      files: fileMap,
      refChecker: (ref) => fs.existsSync(path.resolve(path.dirname(file), ref)),
    };
    for (const rule of RULES) {
      if (rule.global) continue;
      if (rule.id === 'R-TOKEN' && !definedTokens) continue;
      for (const f of rule.run(text, ctx)) report(rule.id, rel, f);
    }
  }

  // Cross-file rules run once against the whole mockup set.
  const globalCtx = { filePath: '<global>', ext: 'global', definedTokens, files: fileMap, refChecker: () => true };
  for (const rule of RULES) {
    if (!rule.global) continue;
    for (const f of rule.run('', globalCtx)) report(rule.id, '<global>', f);
  }

  if (!definedTokens) {
    console.log(`[WARN] R-TOKEN skipped: tokens.css not found at ${tokensPath}`);
  }
  if (fails > 0) {
    console.log(`[FAIL] gate: ${fails} violation(s) in ${files.length} file(s)`);
    process.exit(1);
  }
  console.log(`[OK] gate: passed (${files.length} files scanned, 0 violations)`);
  process.exit(0);
}

main();
