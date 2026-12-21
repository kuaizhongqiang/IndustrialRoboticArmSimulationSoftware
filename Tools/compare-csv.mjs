#!/usr/bin/env node
/**
 * Two-tier telemetry CSV comparison (P-25 / #120, FR-M12-03, docs/05 §5.3).
 *
 * Tier 1 (same build + same platform): bytewise identity, asserted by the EditMode SHA-256 tests.
 * Tier 2 (cross runtime, e.g. .NET 8 CLI vs Unity Mono/IL2CPP WebGL): identifier, time and frame
 * columns must be exactly equal as text; numeric columns must agree within an absolute tolerance
 * (default 1e-9). This script implements tier 2.
 *
 * Usage: node Tools/compare-csv.mjs <expected.csv> <actual.csv> [--atol 1e-9]
 * Exit: 0 when every checked cell is within policy, 1 otherwise (including malformed input).
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

/** Columns that must match as exact text (time, frame and identifier columns). */
export const EXACT_COLUMNS = Object.freeze(['time_s', 'frame_index', 'robot_id', 'cycle_id', 'flags']);

/** Default absolute tolerance for numeric columns (issue #120 / P-25). */
export const DEFAULT_TOLERANCE = 1e-9;

/**
 * Strips a UTF-8 BOM and splits a CSV document into comments, header and data rows.
 * Rows keep their 1-based physical line number for diagnostics.
 */
export function parseCsv(text) {
  const clean = text.replace(/^\uFEFF/, '');
  const lines = clean.split(/\r?\n/);
  const comments = [];
  let header = null;
  const rows = [];
  const errors = [];

  for (let index = 0; index < lines.length; index++) {
    const lineNumber = index + 1;
    const line = lines[index];
    if (line.length === 0) {
      continue;
    }
    if (line.startsWith('#')) {
      if (header === null) {
        comments.push(line);
      } else {
        errors.push({ lineNumber, message: 'comment line after column header' });
      }
      continue;
    }
    if (header === null) {
      header = line.split(',');
      continue;
    }
    const fields = line.split(',');
    rows.push({ lineNumber, fields });
  }

  if (header === null) {
    errors.push({ lineNumber: 1, message: 'missing column header' });
  }
  return { comments, header, rows, errors };
}

/** Formats a diagnostic number with enough precision to compare against 1e-9. */
function format(value) {
  if (!Number.isFinite(value)) {
    return String(value);
  }
  return Number(value.toPrecision(12)).toString();
}

/**
 * Compares two parsed CSV documents under the cross-runtime tolerance policy.
 * @returns {{ok: boolean, rows: number, columns: number, tolerance: number, maxDeviation: number, maxDeviationAt: object|null, firstMismatch: object|null, messages: string[]}}
 */
export function compareParsed(expected, actual, tolerance = DEFAULT_TOLERANCE) {
  const messages = [];
  const result = {
    ok: false,
    rows: 0,
    columns: 0,
    tolerance,
    maxDeviation: 0,
    maxDeviationAt: null,
    firstMismatch: null,
    messages,
  };

  if (expected.errors.length > 0 || actual.errors.length > 0) {
    for (const error of [...expected.errors, ...actual.errors]) {
      messages.push(`malformed input at line ${error.lineNumber}: ${error.message}`);
    }
    return result;
  }

  if (expected.header === null || actual.header === null) {
    messages.push('missing column header');
    return result;
  }

  if (expected.header.length !== actual.header.length) {
    messages.push(
      `column count differs: expected=${expected.header.length} actual=${actual.header.length}`,
    );
    return result;
  }

  for (let column = 0; column < expected.header.length; column++) {
    if (expected.header[column] !== actual.header[column]) {
      messages.push(
        `header column ${column + 1} differs: expected="${expected.header[column]}" actual="${actual.header[column]}"`,
      );
      return result;
    }
  }

  result.columns = expected.header.length;
  result.rows = Math.min(expected.rows.length, actual.rows.length);

  if (expected.rows.length !== actual.rows.length) {
    messages.push(
      `row count differs: expected=${expected.rows.length} actual=${actual.rows.length}`,
    );
    return result;
  }

  const header = expected.header;
  for (let rowIndex = 0; rowIndex < expected.rows.length; rowIndex++) {
    const expectedRow = expected.rows[rowIndex];
    const actualRow = actual.rows[rowIndex];

    if (expectedRow.fields.length !== result.columns) {
      messages.push(
        `expected row ${rowIndex + 1} (line ${expectedRow.lineNumber}) has ${expectedRow.fields.length} columns, expected ${result.columns}`,
      );
      return result;
    }
    if (actualRow.fields.length !== result.columns) {
      messages.push(
        `actual row ${rowIndex + 1} (line ${actualRow.lineNumber}) has ${actualRow.fields.length} columns, expected ${result.columns}`,
      );
      return result;
    }

    for (let column = 0; column < result.columns; column++) {
      const name = header[column];
      const left = expectedRow.fields[column];
      const right = actualRow.fields[column];

      if (EXACT_COLUMNS.includes(name)) {
        if (left !== right) {
          result.firstMismatch ??= {
            row: rowIndex + 1,
            line: expectedRow.lineNumber,
            column: name,
            expected: left,
            actual: right,
            delta: null,
            reason: 'exact column differs',
          };
        }
        continue;
      }

      if (left === right) {
        continue;
      }

      const leftEmpty = left.length === 0;
      const rightEmpty = right.length === 0;
      if (leftEmpty || rightEmpty) {
        result.firstMismatch ??= {
          row: rowIndex + 1,
          line: expectedRow.lineNumber,
          column: name,
          expected: left,
          actual: right,
          delta: null,
          reason: 'empty field mismatch',
        };
        continue;
      }

      const leftValue = Number(left);
      const rightValue = Number(right);
      if (!Number.isFinite(leftValue) || !Number.isFinite(rightValue)) {
        result.firstMismatch ??= {
          row: rowIndex + 1,
          line: expectedRow.lineNumber,
          column: name,
          expected: left,
          actual: right,
          delta: null,
          reason: 'non-numeric value in numeric column',
        };
        continue;
      }

      const delta = Math.abs(leftValue - rightValue);
      if (delta > result.maxDeviation) {
        result.maxDeviation = delta;
        result.maxDeviationAt = { row: rowIndex + 1, line: expectedRow.lineNumber, column: name };
      }
      if (delta > tolerance) {
        result.firstMismatch ??= {
          row: rowIndex + 1,
          line: expectedRow.lineNumber,
          column: name,
          expected: left,
          actual: right,
          delta,
          reason: `delta exceeds tolerance ${format(tolerance)}`,
        };
      }
    }
  }

  result.ok = result.firstMismatch === null && messages.length === 0;
  return result;
}

/** Compares two CSV strings under the two-tier policy (tier 2 tolerance comparison). */
export function compareCsvText(expectedText, actualText, tolerance = DEFAULT_TOLERANCE) {
  return compareParsed(parseCsv(expectedText), parseCsv(actualText), tolerance);
}

/** Compares two CSV files on disk. */
export function compareCsvFiles(expectedPath, actualPath, tolerance = DEFAULT_TOLERANCE) {
  const expectedText = fs.readFileSync(expectedPath, 'utf8');
  const actualText = fs.readFileSync(actualPath, 'utf8');
  return compareCsvText(expectedText, actualText, tolerance);
}

function parseArgs(argv) {
  const args = { files: [], tolerance: DEFAULT_TOLERANCE, error: null };
  for (let index = 0; index < argv.length; index++) {
    const arg = argv[index];
    if (arg === '--atol' || arg === '--tolerance') {
      const raw = argv[++index];
      const value = Number(raw);
      if (!Number.isFinite(value) || value < 0) {
        args.error = `invalid tolerance "${raw}"`;
      } else {
        args.tolerance = value;
      }
      continue;
    }
    if (arg.startsWith('--')) {
      args.error = `unknown option "${arg}"`;
      continue;
    }
    args.files.push(arg);
  }
  if (args.error === null && args.files.length !== 2) {
    args.error = 'expected exactly two CSV paths';
  }
  return args;
}

function printReport(result) {
  console.log(
    `[compare-csv] rows=${result.rows} columns=${result.columns} tolerance=${format(result.tolerance)}`,
  );
  for (const message of result.messages) {
    console.error(`[compare-csv] ${message}`);
  }
  if (result.firstMismatch !== null) {
    const m = result.firstMismatch;
    const delta = m.delta === null ? '' : ` delta=${format(m.delta)}`;
    console.error(
      `[compare-csv] FAIL first mismatch: row ${m.row} (line ${m.line}) column=${m.column} expected=${m.expected} actual=${m.actual}${delta} (${m.reason})`,
    );
  }
  if (result.maxDeviationAt !== null) {
    console.log(
      `[compare-csv] maxDeviation=${format(result.maxDeviation)} at row ${result.maxDeviationAt.row} column=${result.maxDeviationAt.column}`,
    );
  }
  if (result.ok) {
    console.log('[compare-csv] PASS');
  } else {
    console.error('[compare-csv] FAIL');
  }
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.error !== null) {
    console.error(`[compare-csv] ${args.error}`);
    console.error('Usage: node Tools/compare-csv.mjs <expected.csv> <actual.csv> [--atol 1e-9]');
    process.exit(1);
  }
  try {
    const result = compareCsvFiles(args.files[0], args.files[1], args.tolerance);
    printReport(result);
    process.exit(result.ok ? 0 : 1);
  } catch (error) {
    console.error(`[compare-csv] ${error.message}`);
    process.exit(1);
  }
}

const isDirectRun =
  process.argv[1] !== undefined &&
  path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));

if (isDirectRun) {
  main();
}
