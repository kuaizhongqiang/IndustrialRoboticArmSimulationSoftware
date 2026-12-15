#!/usr/bin/env node
/**
 * Stage-R W1 build driver: builds Addressables content (local, WebGL) + the WebGL player,
 * stages web/assets/WebGL and runs the Addressables/WebGL gate.
 *
 * Requirements: no Tuanjie editor may be open on this project (Unity holds a single-project lock).
 * The same entry point can be run from the editor menu (RoboSim/Build/Build WebGL Player after
 * RoboSim/Build/Build Addressables Content) or via MCP execute_code calling
 * RoboSim.EditorTools.RoboSimWebGLBuilder.BuildAll().
 *
 * Usage: node Tools/build-webgl.mjs [--editor <Tuanjie.exe>] [--skip-verify]
 *        TUANJIE_EDITOR env var overrides the default editor path.
 */
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
let editor = process.env.TUANJIE_EDITOR || 'D:/Unity/2022.3.62t16/Editor/Tuanjie.exe';
let skipVerify = false;
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--editor') editor = args[++i];
  else if (args[i] === '--skip-verify') skipVerify = true;
}

if (!fs.existsSync(editor)) {
  console.error(`[build-webgl] Tuanjie editor not found: ${editor} (pass --editor or set TUANJIE_EDITOR)`);
  process.exit(2);
}

const logFile = path.join(repoRoot, 'Logs', 'webgl-build.log');
fs.mkdirSync(path.dirname(logFile), { recursive: true });

const editorArgs = [
  '-batchmode',
  '-quit',
  '-projectPath', repoRoot,
  '-executeMethod', 'RoboSim.EditorTools.RoboSimWebGLBuilder.BuildAll',
  '-logFile', logFile,
];
console.log(`[build-webgl] ${editor} ${editorArgs.join(' ')}`);
const result = spawnSync(editor, editorArgs, { stdio: 'inherit', cwd: repoRoot });
if (result.error) {
  console.error('[build-webgl] failed to launch editor: ' + result.error.message);
  process.exit(1);
}
if (result.status !== 0) {
  console.error(`[build-webgl] editor exited with code ${result.status}; see ${logFile}`);
  const log = fs.existsSync(logFile) ? fs.readFileSync(logFile, 'utf8') : '';
  const errors = log.split(/\r?\n/).filter((line) => /error CS|Build failed|Exception|error:/i.test(line)).slice(0, 20);
  if (errors.length > 0) console.error(errors.join('\n'));
  process.exit(result.status ?? 1);
}
console.log('[build-webgl] editor build finished');

if (!skipVerify) {
  const verify = spawnSync(process.execPath, [path.join(repoRoot, 'Tools', 'verify-addressables-build.mjs')], {
    stdio: 'inherit',
    cwd: repoRoot,
  });
  process.exit(verify.status ?? 1);
}
