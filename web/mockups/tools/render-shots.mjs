#!/usr/bin/env node
/**
 * render-shots.mjs - headless screenshot pipeline for M9 mockup (zero dependency).
 * Renders each ?shot=<id> at 1920x1080 into out/, validates PNG IHDR size and
 * byte threshold. Any failure aborts the batch with a non-zero exit code.
 *
 * Usage: node render-shots.mjs [--chrome <path>] [--ids boot,main-ready,...] [--outdir <path>]
 *                               [--check-collapsed] [--check-corners] [--probe] [--no-clean]
 *   --probe           : reliable "stage fills" gate. Renders ?shot=<id>&clean=1 in a
 *                       temp wrapper iframe (1920x1080), reads window.__M9_PROBE__
 *                       via Chrome --dump-dom, and asserts stageRect == 0,0,1920,1080
 *                       (±1px) and shellHidden === true. Needs build to set that probe
 *                       object on the page; no mockups.html edits from this script.
 *   --check-collapsed : require each shot to exceed its per-shot byte floor —
 *                       a coarse blank / near-empty frame screen only (modal and
 *                       boot get a lower floor; all other shots use 200KB).
 *   --check-corners   : decode PNG with node:zlib, sample four 120px corner boxes,
 *                       require >=3 dark. Also only a blank / near-empty (or LIGHT
 *                       shell) screen. LIMIT: v1's shell is dark-themed (measured
 *                       avgLum 9-45 at all corners) so this does NOT detect its center
 *                       placeholder; center variance does not separate it either.
 *                       NOT evidence of "stage fills" — use --probe for that.
 *                       All checks are opt-in and combinable.
 *   --no-clean        : omit the &clean=1 screenshot param. By default it is appended
 *                       so a v2 page that implements it renders a shell-free single
 *                       scene; an older/newer page that ignores the param is unaffected.
 */
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import zlib from 'node:zlib';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '..');
const HTML = path.join(ROOT, 'mockups.html');

// Blank / near-empty frame screening only — NOT a "stage fills" proof (use
// --probe for that). Keep the default floor at 200KB so a genuine blank frame
// is still caught; only scenes that legitimately compress well are exempted.
// `modal` is a dark full-screen overlay + small dialog: visually correct at
// ~167KB (confirmed by main), so it gets a 100KB floor. `boot` gets the same
// allowance as a startup scene. All other shots keep 200KB. No image dep.
const COLLAPSED_MIN_BYTES = 200 * 1024;
const LOW_CONTENT_SHOTS = { modal: true, boot: true };
const LOW_CONTENT_MIN_BYTES = 100 * 1024;
function minBytesFor(id) {
  return LOW_CONTENT_SHOTS[id] ? LOW_CONTENT_MIN_BYTES : COLLAPSED_MIN_BYTES;
}

// Chrome headless=new reserves window chrome (16px width / 95px height), so
// the --window-size value and the CSS viewport differ. They affect two paths
// differently, and we must decouple them (verified empirically, not assumed):
//   * --screenshot captures the OUTER window size, i.e. exactly --window-size.
//     -> use 1920,1080 so the PNG IHDR is 1920x1080 (contract §7 / validatePng).
//   * a 100vw/100vh .stage measures the CSS viewport = window-size minus
//     16x95, so --window-size=1936,1175 is needed for stageRect=0,0,1920,1080.
//     -> used only by the --probe path.
const CHROME_SHOT_WINDOW_SIZE = '1920,1080';
const CHROME_PROBE_WINDOW_SIZE = '1936,1175';

// Corner check: blank / near-empty frame screening ONLY (not a "stage fills"
// proof). A blank page or a LIGHT shell leaves bright corners. v1's shell is
// dark-themed with dark corners (measured avgLum 9-45 on all four corners), so
// this cannot detect its center placeholder — use --probe for that instead.
// Bit-depth 8, non-interlaced, color types 0/2/4/6 (Chrome/Edge) are supported;
// other variants skip gracefully rather than fail the batch.
const CORNER_BOX = 120;
const CORNER_LIGHT_LUM = 180;
const CORNER_MAX_SHELL = 1; // allow at most 1 light corner; >=2 => shell present

function arg(name, fallback) {
  const i = process.argv.indexOf(name);
  return i >= 0 && process.argv[i + 1] ? process.argv[i + 1] : fallback;
}

function hasFlag(name) {
  return process.argv.includes(name);
}

function findChrome() {
  const explicit = arg('--chrome', '');
  const candidates = [
    explicit,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    '/usr/bin/google-chrome', '/usr/bin/chromium', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  throw new Error('No Chrome/Edge binary found. Pass --chrome <path>.');
}

function extractIds(html) {
  // Only ids declared inside the SCREENS array are real shots. PANELS/axis labels
  // also use id:"..." and would otherwise be captured as empty 36KB frames.
  const start = html.search(/\b(?:var|const|let)\s+SCREENS\s*=/);
  if (start < 0) return [];
  const tail = html.slice(start);
  const end = tail.indexOf('\n];');
  const block = end > 0 ? tail.slice(0, end) : tail;
  const ids = [];
  const re = /\bid\s*:\s*["']([a-z0-9_-]+)["']/gi;
  let m;
  while ((m = re.exec(block))) {
    if (!ids.includes(m[1])) ids.push(m[1]);
  }
  return ids;
}

function validatePng(file) {
  const buf = fs.readFileSync(file);
  if (buf.length < 3000) return `too small (${buf.length} bytes)`;
  const sig = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
  if (!buf.subarray(0, 8).equals(sig)) return 'not a PNG';
  const w = buf.readUInt32BE(16), h = buf.readUInt32BE(20);
  if (w !== 1920 || h !== 1080) return `wrong size ${w}x${h} (expected 1920x1080)`;
  return null;
}

function paethPredictor(a, b, c) {
  const p = a + b - c;
  const pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
  if (pa <= pb && pa <= pc) return a;
  if (pb <= pc) return b;
  return c;
}

/**
 * Decode a Chrome/Edge PNG using only node:zlib and return the average
 * luminance of each 120px corner box as [topLeft, topRight, bottomLeft, bottomRight].
 * Throws on unsupported variants so the caller can skip the check gracefully.
 */
function cornerLuminances(file) {
  const buf = fs.readFileSync(file);
  let off = 8;
  let width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
  const idat = [];
  while (off + 12 <= buf.length) {
    const len = buf.readUInt32BE(off);
    const type = buf.toString('ascii', off + 4, off + 8);
    const data = buf.subarray(off + 8, off + 8 + len);
    if (type === 'IHDR') {
      width = data.readUInt32BE(0);
      height = data.readUInt32BE(4);
      bitDepth = data[8];
      colorType = data[9];
      interlace = data[12];
    } else if (type === 'IDAT') {
      idat.push(Buffer.from(data));
    } else if (type === 'IEND') {
      break;
    }
    off += 12 + len;
  }
  if (!width || !height) throw new Error('PNG missing IHDR');
  if (bitDepth !== 8) throw new Error(`unsupported bit depth ${bitDepth}`);
  if (interlace !== 0) throw new Error('interlaced PNG unsupported');
  let channels;
  if (colorType === 0) channels = 1;
  else if (colorType === 2) channels = 3;
  else if (colorType === 4) channels = 2;
  else if (colorType === 6) channels = 4;
  else throw new Error(`unsupported color type ${colorType}`);

  const raw = zlib.inflateSync(Buffer.concat(idat));
  const stride = width * channels;
  if (raw.length < (stride + 1) * height) throw new Error('truncated IDAT');
  const box = Math.min(CORNER_BOX, width, height);
  const acc = [[0, 0], [0, 0], [0, 0], [0, 0]]; // [sum, count] per corner
  let prev = Buffer.alloc(stride);
  let pos = 0;

  for (let y = 0; y < height; y++) {
    const filter = raw[pos++];
    const cur = Buffer.allocUnsafe(stride);
    for (let x = 0; x < stride; x++) {
      const rv = raw[pos + x];
      const a = x >= channels ? cur[x - channels] : 0;
      const b = prev[x];
      const c = x >= channels ? prev[x - channels] : 0;
      let v;
      switch (filter) {
        case 0: v = rv; break;
        case 1: v = rv + a; break;
        case 2: v = rv + b; break;
        case 3: v = rv + ((a + b) >> 1); break;
        case 4: v = rv + paethPredictor(a, b, c); break;
        default: throw new Error(`bad PNG filter ${filter}`);
      }
      cur[x] = v & 0xff;
    }
    pos += stride;

    if (y < box || y >= height - box) {
      const isTop = y < box;
      for (let k = 0; k < box; k++) {
        for (const x of [k, width - 1 - k]) {
          const isLeft = x < box;
          const idx = (isTop ? 0 : 2) + (isLeft ? 0 : 1);
          const pi = x * channels;
          let lum;
          if (channels === 1 || channels === 2) lum = cur[pi];
          else lum = 0.299 * cur[pi] + 0.587 * cur[pi + 1] + 0.114 * cur[pi + 2];
          acc[idx][0] += lum;
          acc[idx][1]++;
        }
      }
    }
    prev = cur;
  }
  return acc.map(a => (a[1] ? a[0] / a[1] : null));
}

function checkCorners(file) {
  let lum;
  try {
    lum = cornerLuminances(file);
  } catch (e) {
    return { skip: true, reason: e.message };
  }
  const fmt = lum.map(v => (v === null ? 'n/a' : v.toFixed(0))).join('/');
  const shellCount = lum.filter(v => v !== null && v > CORNER_LIGHT_LUM).length;
  if (shellCount > CORNER_MAX_SHELL) {
    return { ok: false, detail: `${shellCount}/4 corners light (avgLum ${fmt}); blank/near-empty frame or light shell?` };
  }
  return { ok: true, detail: `corners-dark (avgLum ${fmt})` };
}

// ---- DOM geometry probe (--probe) -----------------------------------------
// Build sets window.__M9_PROBE__ = {stageRect:{x,y,width,height},shellHidden,
// shotRect} in clean=1 mode. --dump-dom only serializes DOM, not JS globals, so
// a temp same-origin wrapper iframe loads the shot, copies the global into a
// <pre>, and we read that. No edits to mockups.html are required here.
function probeShot(chrome, htmlUrl, id, profileRoot) {
  const stamp = id + '-' + Date.now() + '-' + Math.random().toString(36).slice(2, 8);
  const wrapper = path.join(profileRoot, 'probe-' + stamp + '.html');
  const profile = path.join(profileRoot, 'probe-profile-' + stamp);
  const shotUrl = htmlUrl + '?shot=' + encodeURIComponent(id) + '&clean=1';
  const esc = shotUrl.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;');
  const wrapperHtml = [
    '<!doctype html><html><head><meta charset="utf-8"><style>',
    'html,body{margin:0;padding:0;overflow:hidden}',
    '#m9probe{position:absolute;left:-9999px;top:0}',
    'iframe{display:block;width:1920px;height:1080px;border:0}',
    '</style></head><body><pre id="m9probe">PENDING</pre>',
    '<iframe id="m9frame" src="' + esc + '"></iframe>',
    '<script>(function(){',
    'var out=document.getElementById("m9probe"),f=document.getElementById("m9frame"),n=0;',
    'function read(){',
    'try{var w=f.contentWindow,p=w&&w.__M9_PROBE__;',
    'if(p){out.textContent="M9PROBE:"+JSON.stringify(p);return;}}',
    'catch(e){out.textContent="M9PROBE_ERR:"+e.message;return;}',
    'if(++n<40){setTimeout(read,50);}else{out.textContent="M9PROBE_ERR:timeout-no-probe";}}',
    'f.onload=function(){setTimeout(read,0);};',
    '})();</script></body></html>'
  ].join('');
  fs.writeFileSync(wrapper, wrapperHtml);

  const args = [
    '--headless=new', '--disable-gpu', '--hide-scrollbars',
    '--force-device-scale-factor=1', `--window-size=${CHROME_PROBE_WINDOW_SIZE}`,
    '--allow-file-access-from-files', '--virtual-time-budget=8000',
    `--user-data-dir=${profile}`, '--dump-dom',
    'file:///' + wrapper.replace(/\\/g, '/')
  ];
  let dom;
  try {
    dom = execFileSync(chrome, args, {
      encoding: 'utf8', timeout: 30000, maxBuffer: 16 * 1024 * 1024,
      stdio: ['ignore', 'pipe', 'ignore'] // Chrome emits harmless extension-registry warnings on Windows
    });
  } catch (e) {
    return { ok: false, detail: 'chrome --dump-dom failed (' + e.message.split('\n')[0] + ')' };
  } finally {
    try { fs.unlinkSync(wrapper); } catch { }
    try { fs.rmSync(profile, { recursive: true, force: true }); } catch { }
  }
  const m = dom.match(/<pre id="m9probe">([\s\S]*?)<\/pre>/);
  if (!m) return { ok: false, detail: 'probe <pre> missing from --dump-dom output' };
  const raw = m[1]
    .replace(/&lt;/g, '<').replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"').replace(/&amp;/g, '&');
  if (raw.startsWith('M9PROBE_ERR:')) {
    return { ok: false, detail: raw.slice('M9PROBE_ERR:'.length) };
  }
  if (!raw.startsWith('M9PROBE:')) {
    return { ok: false, detail: 'probe not set (raw=' + raw.slice(0, 80) + ')' };
  }
  let p;
  try {
    p = JSON.parse(raw.slice('M9PROBE:'.length));
  } catch (e) {
    return { ok: false, detail: 'probe JSON parse failed: ' + e.message + ' (raw=' + raw.slice(0, 120) + ')' };
  }
  return { ok: true, probe: p };
}

function probeProblems(p) {
  const problems = [];
  const r = p && p.stageRect;
  const tol = 1;
  if (!r || typeof r !== 'object') {
    problems.push('stageRect missing');
  } else {
    for (const [key, want] of [['x', 0], ['y', 0], ['width', 1920], ['height', 1080]]) {
      if (typeof r[key] !== 'number' || Math.abs(r[key] - want) > tol) {
        problems.push(`stageRect.${key}=${r[key]} (want ${want})`);
      }
    }
  }
  if (!p || p.shellHidden !== true) problems.push(`shellHidden=${p && p.shellHidden} (want true)`);
  return problems;
}

function main() {
  if (!fs.existsSync(HTML)) {
    console.error(`[FAIL] missing ${HTML}`);
    process.exit(2);
  }
  const chrome = findChrome();
  const html = fs.readFileSync(HTML, 'utf8');
  const ids = arg('--ids', '').split(',').filter(Boolean);
  const shots = ids.length ? ids : extractIds(html);
  if (shots.length === 0) {
    console.error('[FAIL] no shot ids found (SCREENS empty or --ids not given)');
    process.exit(1);
  }
  const outdir = path.resolve(arg('--outdir', path.join(ROOT, 'out')));
  fs.mkdirSync(outdir, { recursive: true });

  const checkCollapsed = hasFlag('--check-collapsed');
  const checkCornersFlag = hasFlag('--check-corners');
  const probeFlag = hasFlag('--probe');
  // v2 §4: ?shot=<id> must show the single scene without the review/nav shell.
  // Append &clean=1 so a build that implements it renders a clean scene; a page
  // that ignores the param is unaffected. Use --no-clean to opt out.
  const cleanParam = hasFlag('--no-clean') ? '' : '&clean=1';

  const urlBase = 'file:///' + HTML.replace(/\\/g, '/');
  const profileRoot = path.join(os.tmpdir(), 'm9-shot-profiles');
  fs.mkdirSync(profileRoot, { recursive: true });

  const failures = [];
  for (const id of shots) {
    const out = path.join(outdir, id + '.png');
    if (fs.existsSync(out)) fs.unlinkSync(out);
    const profile = path.join(profileRoot, id + '-' + Date.now());
    const args = [
      '--headless=new', '--disable-gpu', '--hide-scrollbars',
      '--force-device-scale-factor=1', `--window-size=${CHROME_SHOT_WINDOW_SIZE}`,
      '--virtual-time-budget=3000',
      `--user-data-dir=${profile}`,
      `--screenshot=${out}`,
      `${urlBase}?shot=${encodeURIComponent(id)}${cleanParam}`
    ];
    try {
      execFileSync(chrome, args, { stdio: 'ignore', timeout: 30000 });
    } catch (e) {
      failures.push(`${id}: chrome failed (${e.message.split('\n')[0]})`);
      continue;
    }
    if (!fs.existsSync(out)) {
      failures.push(`${id}: no output file`);
      continue;
    }
    const err = validatePng(out);
    if (err) {
      failures.push(`${id}: ${err}`);
    } else {
      const bytes = fs.statSync(out).size;
      const notes = [];
      if (checkCollapsed) {
        const floor = minBytesFor(id);
        if (bytes < floor) {
          failures.push(`${id}: collapsed/blank frame (${bytes} bytes < ${floor})`);
        } else {
          notes.push('content-ok');
        }
      }
      if (checkCornersFlag) {
        const cr = checkCorners(out);
        if (cr.skip) {
          notes.push(`corners-skipped(${cr.reason})`);
        } else if (!cr.ok) {
          failures.push(`${id}: corners: ${cr.detail}`);
        } else {
          notes.push(cr.detail);
        }
      }
      if (probeFlag) {
        const pr = probeShot(chrome, urlBase, id, profileRoot);
        if (!pr.ok) {
          failures.push(`${id}: probe ${pr.detail}`);
        } else {
          const problems = probeProblems(pr.probe);
          if (problems.length) {
            failures.push(`${id}: probe ${problems.join('; ')} [measured ${JSON.stringify(pr.probe)}]`);
          } else {
            notes.push('probe-ok(stage 0,0,1920,1080; shellHidden=true)');
          }
        }
      }
      if (!failures.some(f => f.startsWith(id + ':'))) {
        console.log(`[OK] ${id}.png (${bytes} bytes, 1920x1080${notes.length ? ', ' + notes.join(', ') : ''})`);
      }
    }
    try { fs.rmSync(profile, { recursive: true, force: true }); } catch { }
  }
  if (failures.length) {
    failures.forEach(f => console.error('[FAIL] ' + f));
    console.error(`render-shots: ${failures.length}/${shots.length} failed`);
    process.exit(1);
  }
  console.log(`[OK] render-shots: ${shots.length}/${shots.length} passed -> ${outdir}`);
}

main();
