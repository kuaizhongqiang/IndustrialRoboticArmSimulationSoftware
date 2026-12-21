#!/usr/bin/env node
/**
 * Positive/negative self-tests for Tools/compare-csv.mjs (P-25 / #120).
 *
 * The fixtures are synthetic CSV text in the exact 30-column layout of CsvExporter; they verify
 * the comparison policy itself (exact identifier/time/frame columns, numeric tolerance, structural
 * checks) and the CLI exit codes. They are not a substitute for a real cross-runtime export.
 *
 * Usage: node Tools/test-compare-csv.mjs   (exit 0 = all cases pass)
 */
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { compareCsvText } from './compare-csv.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const tool = path.join(here, 'compare-csv.mjs');

const HEADER =
  'time_s,frame_index,robot_id,' +
  'joint_1_deg,joint_2_deg,joint_3_deg,joint_4_deg,joint_5_deg,joint_6_deg,' +
  'joint_vel_1_deg_s,joint_vel_2_deg_s,joint_vel_3_deg_s,joint_vel_4_deg_s,joint_vel_5_deg_s,joint_vel_6_deg_s,' +
  'joint_torque_1_nm,joint_torque_2_nm,joint_torque_3_nm,joint_torque_4_nm,joint_torque_5_nm,joint_torque_6_nm,' +
  'tcp_x_mm,tcp_y_mm,tcp_z_mm,tcp_rx_deg,tcp_ry_deg,tcp_rz_deg,' +
  'cycle_time_s,cycle_id,flags';

const COLUMNS = HEADER.split(',');

function row({ time = '0.000000', frame = 0, robot = 1, joint2 = '12.3456', rowIndex = 0 }) {
  const joints = ['0.0000', joint2, '0.0000', '0.0000', '0.0000', '0.0000'];
  const velocities = ['0.0000', '0.0000', '0.0000', '0.0000', '0.0000', '0.0000'];
  const torques = ['0.0000', '0.0000', '0.0000', '0.0000', '0.0000', '0.0000'];
  const tcp = ['100.000', '0.000', '200.000', '0.0000', '0.0000', '0.0000'];
  return [time, String(frame), String(robot), ...joints, ...velocities, ...torques, ...tcp, '0.0000', '0', String(rowIndex)].join(',');
}

function document(rows, { header = HEADER, comments = true } = {}) {
  const lines = [];
  if (comments) {
    lines.push('# robot_model=irb1200');
    lines.push('# steps_per_second=240 sample_every=1 sim_version=test degraded=none');
    lines.push('# friction_enabled=true gravity=0,0,-9.80665');
  }
  lines.push(header);
  for (const value of rows) {
    lines.push(value);
  }
  return lines.join('\r\n') + '\r\n';
}

let passed = 0;
function check(name, fn) {
  fn();
  passed++;
  console.log(`  ok ${name}`);
}

const base = [row({ rowIndex: 0, frame: 0, time: '0.000000' }), row({ rowIndex: 1, frame: 1, time: '0.004167' })];

check('identical documents pass', () => {
  const result = compareCsvText(document(base), document(base));
  assert.equal(result.ok, true);
  assert.equal(result.rows, 2);
  assert.equal(result.columns, 30);
  assert.equal(result.maxDeviation, 0);
});

check('numeric perturbation within tolerance passes', () => {
  const perturbed = base.map((line, index) => (index === 1 ? line.replace('12.3456', '12.3456000005') : line));
  const result = compareCsvText(document(base), document(perturbed), 1e-9);
  assert.equal(result.ok, true);
  assert.ok(result.maxDeviation > 0 && result.maxDeviation <= 1e-9, `maxDeviation=${result.maxDeviation}`);
});

check('numeric perturbation beyond tolerance fails with column and row', () => {
  const perturbed = base.map((line, index) => (index === 1 ? line.replace('12.3456', '12.3458') : line));
  const result = compareCsvText(document(base), document(perturbed), 1e-9);
  assert.equal(result.ok, false);
  assert.equal(result.firstMismatch.row, 2);
  assert.equal(result.firstMismatch.column, 'joint_2_deg');
  assert.ok(Math.abs(result.firstMismatch.delta - 2e-4) < 1e-12);
});

check('time column is compared as exact text', () => {
  const perturbed = base.map((line, index) => (index === 1 ? line.replace('0.004167', '0.004168') : line));
  const result = compareCsvText(document(base), document(perturbed), 1e-3);
  assert.equal(result.ok, false);
  assert.equal(result.firstMismatch.column, 'time_s');
  assert.equal(result.firstMismatch.reason, 'exact column differs');
});

check('frame index is compared as exact text', () => {
  const perturbed = base.map((line, index) => (index === 1 ? line.replace(/,1,1,/, ',2,1,') : line));
  const result = compareCsvText(document(base), document(perturbed), 1e-3);
  assert.equal(result.ok, false);
  assert.equal(result.firstMismatch.column, 'frame_index');
});

check('robot id is compared as exact text', () => {
  const perturbed = base.map((line, index) => (index === 1 ? line.replace(/,1,1,/, ',1,2,') : line));
  const result = compareCsvText(document(base), document(perturbed), 1e-3);
  assert.equal(result.ok, false);
  assert.equal(result.firstMismatch.column, 'robot_id');
});

check('row count mismatch fails', () => {
  const result = compareCsvText(document(base), document(base.slice(0, 1)));
  assert.equal(result.ok, false);
  assert.match(result.messages.join(' '), /row count differs/);
});

check('column count mismatch fails', () => {
  const shortHeader = COLUMNS.slice(0, 29).join(',');
  const shortRows = base.map((line) => line.split(',').slice(0, 29).join(','));
  const result = compareCsvText(document(base), document(shortRows, { header: shortHeader }));
  assert.equal(result.ok, false);
  assert.match(result.messages.join(' '), /column count differs/);
});

check('header order mismatch fails', () => {
  const swapped = [...COLUMNS];
  [swapped[3], swapped[4]] = [swapped[4], swapped[3]];
  const result = compareCsvText(document(base), document(base, { header: swapped.join(',') }));
  assert.equal(result.ok, false);
  assert.match(result.messages.join(' '), /header column/);
});

check('empty field equality is honoured and mismatch fails', () => {
  const emptyTorque = (line) => {
    const fields = line.split(',');
    for (let i = 0; i < 6; i++) {
      fields[15 + i] = '';
    }
    return fields.join(',');
  };
  const bothEmpty = compareCsvText(document(base.map(emptyTorque)), document(base.map(emptyTorque)));
  assert.equal(bothEmpty.ok, true);
  const oneEmpty = compareCsvText(document(base), document(base.map(emptyTorque)));
  assert.equal(oneEmpty.ok, false);
  assert.equal(oneEmpty.firstMismatch.reason, 'empty field mismatch');
});

check('CLI exits 0 for matching files and 1 for out-of-tolerance files', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'compare-csv-'));
  try {
    const expectedPath = path.join(dir, 'expected.csv');
    const samePath = path.join(dir, 'same.csv');
    const driftPath = path.join(dir, 'drift.csv');
    fs.writeFileSync(expectedPath, document(base), 'utf8');
    fs.writeFileSync(samePath, document(base), 'utf8');
    fs.writeFileSync(
      driftPath,
      document(base.map((line, index) => (index === 1 ? line.replace('12.3456', '12.3500') : line))),
      'utf8',
    );

    const pass = spawnSync(process.execPath, [tool, expectedPath, samePath], { encoding: 'utf8' });
    assert.equal(pass.status, 0, pass.stderr);
    assert.match(pass.stdout, /PASS/);

    const fail = spawnSync(process.execPath, [tool, expectedPath, driftPath, '--atol', '1e-9'], {
      encoding: 'utf8',
    });
    assert.equal(fail.status, 1);
    assert.match(fail.stderr, /column=joint_2_deg/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

console.log(`[test-compare-csv] ${passed} checks passed`);
