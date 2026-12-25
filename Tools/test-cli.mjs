#!/usr/bin/env node
/**
 * Kernel CLI integration gate (stage D / #99, M12 §2): runs the real headless kernel against the
 * three scenarios plus model+program replay and checks exit codes, CSV structure and determinism.
 *
 * Runs the same fixed-step 1/240 s pipeline as the engine (ProgramPlayer / SafetyGuard / dynamics
 * / CPU collision / telemetry) without Unity. Intended to stay fast (single-digit seconds); the
 * Palletizing run is bounded to 300 simulated seconds and completes in ~4 s of CPU time.
 *
 * Usage: node Tools/test-cli.mjs
 * Exit: 0 only when every check passes.
 */
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dllPath = path.join(repoRoot, 'cli', 'bin', 'Debug', 'net8.0', 'robo-cli.dll');
const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'robosim-cli-test-'));

let failures = 0;
let checks = 0;

function check(name, condition, detail = '') {
  checks++;
  if (condition) {
    console.log(`[cli-test] PASS ${name}`);
  } else {
    failures++;
    console.error(`[cli-test] FAIL ${name}${detail ? ': ' + detail : ''}`);
  }
}

function runCli(args) {
  const started = Date.now();
  const result = spawnSync('dotnet', [dllPath, ...args], {
    cwd: repoRoot,
    encoding: 'utf8',
    timeout: 180000,
    maxBuffer: 16 * 1024 * 1024,
  });
  const seconds = ((Date.now() - started) / 1000).toFixed(1);
  if (result.error) {
    throw new Error(`failed to spawn dotnet: ${result.error.message}`);
  }
  return { status: result.status, stdout: result.stdout || '', stderr: result.stderr || '', seconds };
}

function parseLastJsonLine(stdout) {
  const lines = stdout.split(/\r?\n/).map((line) => line.trim()).filter(Boolean);
  return JSON.parse(lines[lines.length - 1]);
}

function sha256File(file) {
  return crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
}

/** Parses the exported CSV and returns header/metadata/data rows for structural checks. */
function parseCsv(file) {
  const text = fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '');
  const lines = text.split(/\r?\n/).filter((line) => line.length > 0);
  const comments = [];
  let header = null;
  const rows = [];
  for (const line of lines) {
    if (line.startsWith('#')) {
      if (header === null) comments.push(line);
      continue;
    }
    if (header === null) {
      header = line.split(',');
      continue;
    }
    rows.push(line.split(','));
  }
  return { comments, header, rows };
}

try {
  if (!fs.existsSync(dllPath)) {
    console.log('[cli-test] building CLI (Debug) ...');
    const built = spawnSync('dotnet', ['build', 'cli', '--nologo', '-v', 'q'], {
      cwd: repoRoot,
      encoding: 'utf8',
      timeout: 300000,
    });
    if (built.status !== 0) {
      throw new Error('dotnet build cli failed: ' + (built.stderr || built.stdout));
    }
  }

  // 1) doctor reports the CPU collision backend and repository layout.
  const doctor = runCli(['doctor', '--ndjson']);
  check('doctor exit 0', doctor.status === 0, `exit=${doctor.status}`);
  const doctorJson = parseLastJsonLine(doctor.stdout);
  check('doctor ok', doctorJson.ok === true);
  check('doctor CPU collision enabled', doctorJson.algorithms?.collisionQuery?.enabled === true);
  check(
    'doctor collider JSON + scenario count',
    doctorJson.algorithms?.collisionQuery?.backend?.includes('CpuCollisionWorld') === true &&
      doctorJson.data?.scenarioCount >= 3,
  );

  // 2) PickAndPlace real scenario: completes, real CSV fields, deterministic bytes.
  const pickCsv = path.join(tempDir, 'pick.csv');
  const pick = runCli(['sim', 'run', '--scenario', 'PickAndPlace', '--out', pickCsv, '--json']);
  check('PickAndPlace exit 0', pick.status === 0, pick.stderr.slice(-400));
  const pickJson = parseLastJsonLine(pick.stdout);
  check(
    'PickAndPlace completed with metrics',
    pickJson.ok === true &&
      pickJson.status === 'Completed' &&
      pickJson.cycleCount === 1 &&
      pickJson.samples > 0 &&
      pickJson.maxAbsTorqueNm > 0 &&
      pickJson.samplesWithCycleId > 0,
    JSON.stringify(pickJson),
  );
  const pickParsed = parseCsv(pickCsv);
  check('PickAndPlace CSV 30 columns', pickParsed.header?.length === 30 && pickParsed.rows.length > 0);
  check('PickAndPlace CSV degraded=none', pickParsed.comments.some((line) => line.includes('degraded=none')));
  const pickColumnsOk = pickParsed.rows.every(
    (row) =>
      row.length === 30 &&
      Number(row[2]) >= 1 &&
      Number(row[28]) >= 0 &&
      Number(row[29]) > 0 &&
      row.slice(15, 21).some((value) => Math.abs(Number(value)) > 0),
  );
  check('PickAndPlace CSV rows: robot_id>=1, flags/torque non-zero', pickColumnsOk);
  check(
    'PickAndPlace CSV has cycle_id>0 and cycle_time>0',
    pickParsed.rows.some((row) => Number(row[28]) > 0 && Number(row[27]) > 0),
  );

  const pickCsv2 = path.join(tempDir, 'pick2.csv');
  const pick2 = runCli(['sim', 'run', '--scenario', 'PickAndPlace', '--out', pickCsv2, '--quiet']);
  check(
    'PickAndPlace deterministic SHA-256',
    pick2.status === 0 && sha256File(pickCsv) === sha256File(pickCsv2),
  );

  // 3) Welding real scenario.
  const weldCsv = path.join(tempDir, 'weld.csv');
  const weld = runCli(['sim', 'run', '--scenario', 'Welding', '--out', weldCsv, '--json']);
  check('Welding exit 0', weld.status === 0, weld.stderr.slice(-400));
  const weldJson = parseLastJsonLine(weld.stdout);
  check(
    'Welding completed',
    weldJson.ok === true && weldJson.status === 'Completed' && weldJson.cycleCount === 1,
  );

  // 4) Palletizing long scenario (27 cycles, ~200 simulated seconds).
  const palletCsv = path.join(tempDir, 'pallet.csv');
  const pallet = runCli([
    'sim', 'run', '--scenario', 'Palletizing', '--duration', '300', '--out', palletCsv, '--json',
  ]);
  check('Palletizing exit 0', pallet.status === 0, pallet.stderr.slice(-400));
  const palletJson = parseLastJsonLine(pallet.stdout);
  check(
    'Palletizing completed 27 cycles with cycle ids',
    palletJson.ok === true &&
      palletJson.status === 'Completed' &&
      palletJson.cycleCount === 27 &&
      palletJson.samplesWithCycleId > 0,
    JSON.stringify(palletJson),
  );

  // 5) Model + program replay mode.
  const replayCsv = path.join(tempDir, 'replay.csv');
  const replay = runCli([
    'sim', 'run',
    '--model', 'Assets/Robots/IRB1200/irb1200_5_90.json',
    '--program', 'Assets/Scenarios/PickAndPlace/Programs/pick_and_place.roboprogram',
    '--duration', '60', '--out', replayCsv, '--json',
  ]);
  check('program replay exit 0', replay.status === 0, replay.stderr.slice(-400));
  const replayJson = parseLastJsonLine(replay.stdout);
  check(
    'program replay completed',
    replayJson.mode === 'program' && replayJson.status === 'Completed' && replayJson.cycleCount === 1,
  );

  // 6) Legacy synthetic --model mode still works and declares collision query disabled.
  const legacyCsv = path.join(tempDir, 'legacy.csv');
  const legacy = runCli([
    'sim', 'run', '--model', 'Assets/Robots/IRB1200/irb1200_5_90.json',
    '--duration', '0.1', '--out', legacyCsv, '--quiet',
  ]);
  check('legacy --model exit 0', legacy.status === 0, legacy.stderr.slice(-400));
  const legacyParsed = parseCsv(legacyCsv);
  check(
    'legacy CSV declares collision_query_disabled',
    legacyParsed.comments.some((line) => line.includes('degraded=collision_query_disabled')) &&
      legacyParsed.header?.length === 30,
  );

  // 7) Error paths / exit codes.
  const missingScenario = runCli(['sim', 'run', '--scenario', 'NoSuchScenario']);
  check('missing scenario exit 2', missingScenario.status === 2, `exit=${missingScenario.status}`);
  const conflict = runCli([
    'sim', 'run', '--scenario', 'PickAndPlace', '--model', 'Assets/Robots/IRB1200/irb1200_5_90.json',
  ]);
  check('conflicting arguments exit 2', conflict.status === 2, `exit=${conflict.status}`);
  const incomplete = runCli([
    'sim', 'run', '--scenario', 'PickAndPlace', '--duration', '0.1',
    '--out', path.join(tempDir, 'incomplete.csv'),
  ]);
  check(
    'incomplete run exit 3 with ERR-M12-027',
    incomplete.status === 3 && incomplete.stderr.includes('ERR-M12-027'),
    `exit=${incomplete.status}`,
  );
} catch (error) {
  failures++;
  console.error('[cli-test] ERROR ' + (error instanceof Error ? error.message : String(error)));
} finally {
  try {
    fs.rmSync(tempDir, { recursive: true, force: true });
  } catch {
    // Best-effort cleanup of the temp directory.
  }
}

console.log(`[cli-test] SUMMARY checks=${checks} failed=${failures}`);
process.exit(failures === 0 ? 0 : 1);
