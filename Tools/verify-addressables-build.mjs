#!/usr/bin/env node
/**
 * Stage-R W1 gate: Addressables (local deployment, no content update) + WebGL build output.
 *
 * For each build root (defaults: BuildTools/WebGL and, when present, web/assets/WebGL):
 *  1. locates StreamingAssets/aa/<target>/catalog.json + settings.json;
 *  2. checks settings.json is local-only (no remote catalog / catalog update disabled);
 *  3. checks every bundle referenced by the catalog exists on disk with non-zero size;
 *  4. starts a throw-away 127.0.0.1 HTTP server rooted at the build root and fetches
 *     catalog.json, settings.json and every bundle over HTTP, comparing byte length and
 *     SHA-256 with the file on disk (minimal HTTP load evidence for the local layout);
 *  5. checks the WebGL player files (Build.loader.js / Build.data / Build.framework.js /
 *     Build.wasm + BuildTools/WebGL/Build/WebGL.*) exist and are non-empty.
 *
 * Usage: node Tools/verify-addressables-build.mjs [--root <dir>]... [--min-bundles N]
 * Exit code 0 = all checks passed, 1 = at least one failed.
 */
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const roots = [];
let minBundles = 1;
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--root') roots.push(args[++i]);
  else if (args[i] === '--min-bundles') minBundles = Number(args[++i]);
}
if (roots.length === 0) {
  roots.push(path.join(repoRoot, 'BuildTools', 'WebGL'));
  const staged = path.join(repoRoot, 'web', 'assets', 'WebGL');
  if (fs.existsSync(staged)) roots.push(staged);
}

const failures = [];
function fail(msg) {
  failures.push(msg);
  console.log('  [FAIL] ' + msg);
}
function ok(msg) {
  console.log('  [OK] ' + msg);
}
function sha256(buf) {
  return crypto.createHash('sha256').update(buf).digest('hex');
}

function findFiles(dir, fileName, out = []) {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) findFiles(full, fileName, out);
    else if (entry.name === fileName) out.push(full);
  }
  return out;
}

function serve(root) {
  return new Promise((resolve, reject) => {
    const server = http.createServer((req, res) => {
      const requestPath = decodeURIComponent((req.url || '/').split('?')[0]);
      const target = path.normalize(path.join(root, requestPath));
      if (!target.startsWith(root)) {
        res.writeHead(403).end();
        return;
      }
      fs.readFile(target, (err, data) => {
        if (err) {
          res.writeHead(404).end('not found');
          return;
        }
        res.writeHead(200, { 'content-type': 'application/octet-stream', 'content-length': data.length });
        res.end(data);
      });
    });
    server.on('error', reject);
    server.listen(0, '127.0.0.1', () => resolve(server));
  });
}

function getOverHttp(port, urlPath) {
  return new Promise((resolve, reject) => {
    const req = http.get({ host: '127.0.0.1', port, path: urlPath }, (res) => {
      const chunks = [];
      res.on('data', (chunk) => chunks.push(chunk));
      res.on('end', () => resolve({ status: res.statusCode, body: Buffer.concat(chunks) }));
    });
    req.on('error', reject);
    req.setTimeout(30000, () => req.destroy(new Error('timeout fetching ' + urlPath)));
  });
}

// ---- player file checks (per root layout) ----
function checkPlayerFiles(root) {
  const isRawPlayer = path.basename(root) === 'WebGL' && fs.existsSync(path.join(root, 'Build', 'WebGL.loader.js'));
  const names = isRawPlayer
    ? ['Build/WebGL.loader.js', 'Build/WebGL.data', 'Build/WebGL.framework.js', 'Build/WebGL.wasm']
    : ['Build.loader.js', 'Build.data', 'Build.framework.js', 'Build.wasm'];
  for (const name of names) {
    const full = path.join(root, name);
    if (!fs.existsSync(full)) {
      fail('player file missing: ' + path.relative(repoRoot, full));
      continue;
    }
    const size = fs.statSync(full).size;
    if (size <= 0) fail('player file is empty: ' + path.relative(repoRoot, full));
    else ok(`player file ${name}: ${size} bytes`);
  }
}

async function checkRoot(root) {
  console.log(`\n== ${path.relative(repoRoot, root)} ==`);
  if (!fs.existsSync(root)) {
    fail('build root does not exist: ' + path.relative(repoRoot, root));
    return;
  }
  checkPlayerFiles(root);

  const streamingAssets = path.join(root, 'StreamingAssets');
  const catalogs = findFiles(path.join(streamingAssets, 'aa'), 'catalog.json');
  if (catalogs.length === 0) {
    fail('no Addressables catalog.json under ' + path.relative(repoRoot, path.join(streamingAssets, 'aa')));
    return;
  }
  const catalogPath = catalogs[0];
  const catalogDir = path.dirname(catalogPath);
  const settingsPath = path.join(catalogDir, 'settings.json');
  // catalog.json sits directly in the directory that {Addressables.RuntimePath} maps to
  // (StreamingAssets/aa); its bundle ids are "<BuildTarget>/<hash>.bundle".
  const runtimeBase = catalogDir;
  const relBase = path.relative(root, runtimeBase).split(path.sep).join('/');

  if (!fs.existsSync(settingsPath)) {
    fail('settings.json missing next to catalog.json');
    return;
  }
  const settings = JSON.parse(fs.readFileSync(settingsPath, 'utf8'));
  if (settings.m_DisableCatalogUpdateOnStart === true) ok('settings: catalog update on startup disabled (no content update)');
  else fail('settings: expected m_DisableCatalogUpdateOnStart=true');
  if (Array.isArray(settings.m_ExtraInitializationData) && settings.m_ExtraInitializationData.length > 0) {
    fail('settings: unexpected extra initialization data');
  }
  const catalogLocation = (settings.m_CatalogLocations || [])[0] || {};
  if (!String(catalogLocation.m_InternalId || '').startsWith('{UnityEngine.AddressableAssets.Addressables.RuntimePath}')) {
    fail('settings: main catalog is not RuntimePath-local: ' + catalogLocation.m_InternalId);
  } else {
    ok('settings: main catalog is local RuntimePath: ' + catalogLocation.m_InternalId);
  }

  const catalogRaw = fs.readFileSync(catalogPath, 'utf8');
  const catalog = JSON.parse(catalogRaw);
  const internalIds = Array.isArray(catalog.m_InternalIds) ? catalog.m_InternalIds : [];
  const runtimePrefix = '{UnityEngine.AddressableAssets.Addressables.RuntimePath}/';
  const bundleIds = internalIds.filter((id) => typeof id === 'string' && id.startsWith(runtimePrefix) && id.endsWith('.bundle'));
  if (bundleIds.length < minBundles) {
    fail(`catalog references only ${bundleIds.length} bundle(s); expected at least ${minBundles}`);
  } else {
    ok(`catalog references ${bundleIds.length} bundle(s) (catalog version ${catalog.m_AddressablesVersion ?? '?'}, locator ${catalog.m_LocatorId ?? '?'})`);
  }

  // Addresses are stored on the group assets (Assets/AddressableAssetsData/AssetGroups/*.asset).
  const groupsDir = path.join(repoRoot, 'Assets', 'AddressableAssetsData', 'AssetGroups');
  if (fs.existsSync(groupsDir)) {
    const yaml = fs
      .readdirSync(groupsDir)
      .filter((name) => name.endsWith('.asset'))
      .map((name) => fs.readFileSync(path.join(groupsDir, name), 'utf8'))
      .join('\n');
    const expected = ['robots/irb1200', 'robots/irb2600', 'scenarios/pickandplace', 'scenarios/welding', 'scenarios/palletizing', 'environments/factory'];
    const missing = expected.filter((a) => !yaml.includes('m_Address: ' + a));
    if (missing.length > 0) fail('addressable settings missing addresses: ' + missing.join(', '));
    else ok('addressable entries present: ' + expected.join(', '));
  }

  const server = await serve(root);
  const port = server.address().port;
  try {
    for (const [label, file] of [['catalog.json', catalogPath], ['settings.json', settingsPath]]) {
      const rel = path.relative(root, file).split(path.sep).join('/');
      const disk = fs.readFileSync(file);
      const res = await getOverHttp(port, '/' + rel.split('/').map(encodeURIComponent).join('/'));
      if (res.status !== 200) fail(`HTTP GET ${rel} -> ${res.status}`);
      else if (res.body.length !== disk.length || sha256(res.body) !== sha256(disk)) fail(`HTTP body mismatch for ${rel}`);
      else ok(`HTTP GET ${rel} -> 200 (${disk.length} bytes, sha256 ${sha256(disk).slice(0, 12)}…)`);
    }

    let bundlesOk = 0;
    let bundlesBytes = 0;
    for (const id of bundleIds) {
      const relInRuntime = id.substring(runtimePrefix.length);
      const file = path.join(runtimeBase, ...relInRuntime.split('/'));
      if (!fs.existsSync(file)) {
        fail('bundle missing on disk: ' + relInRuntime);
        continue;
      }
      const disk = fs.readFileSync(file);
      if (disk.length === 0) {
        fail('bundle is empty: ' + relInRuntime);
        continue;
      }
      const rel = path.relative(root, file).split(path.sep).join('/');
      const res = await getOverHttp(port, '/' + rel.split('/').map(encodeURIComponent).join('/'));
      if (res.status !== 200) {
        fail(`HTTP GET ${rel} -> ${res.status}`);
        continue;
      }
      if (res.body.length !== disk.length || sha256(res.body) !== sha256(disk)) {
        fail(`HTTP body mismatch for ${rel}`);
        continue;
      }
      bundlesOk++;
      bundlesBytes += disk.length;
    }
    if (bundlesOk === bundleIds.length && bundleIds.length >= minBundles) {
      ok(`${bundlesOk}/${bundleIds.length} bundles fetched over HTTP with matching SHA-256 (${bundlesBytes} bytes total)`);
    }
  } finally {
    server.close();
  }
}

for (const rootArg of roots) {
  await checkRoot(path.resolve(repoRoot, rootArg));
}

console.log('');
if (failures.length > 0) {
  console.error(`[FAIL] addressables build gate: ${failures.length} failure(s)`);
  process.exit(1);
}
console.log(`[OK] addressables build gate: ${roots.length} root(s) verified`);
