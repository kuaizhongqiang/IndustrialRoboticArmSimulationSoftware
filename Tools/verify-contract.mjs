#!/usr/bin/env node
// Contract gate: compare contracts/bridge.json against both generated artifacts.
// Zero dependencies. Run: node Tools/verify-contract.mjs [--help]

import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const SOURCE = resolve(ROOT, 'contracts/bridge.json');

function parseArgs(argv) {
  if (argv.includes('--help') || argv.includes('-h')) {
    console.log('Usage: node Tools/verify-contract.mjs [--help]');
    console.log('Verifies that both generated artifacts match contracts/bridge.json.');
    console.log('Exit 0 when consistent, exit 1 on any mismatch or missing artifact.');
    console.log('If an artifact is missing, run: node Tools/generate-contract.mjs');
    process.exit(0);
  }
}

parseArgs(process.argv.slice(2));

function compareCodepoint(a, b) {
  return a < b ? -1 : a > b ? 1 : 0;
}

function toPascalCase(value) {
  return value
    .split(/[^A-Za-z0-9]+/)
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join('');
}

function readText(relative) {
  try {
    return readFileSync(resolve(ROOT, relative), 'utf8');
  } catch (err) {
    console.error(`[FAIL] contract: cannot read ${relative}: ${err.message}`);
    console.error('       Run "node Tools/generate-contract.mjs" first.');
    process.exit(1);
  }
}

function metaOf(message) {
  return {
    dir: message.dir,
    kind: message.kind,
    channel: message.channel,
    permission: message.permission,
    requiresId: message.requiresId === true,
    resultType: typeof message.resultType === 'string' ? message.resultType : null,
  };
}

function parseUnion(text, name) {
  const match = text.match(new RegExp(`export\\s+type\\s+${name}\\s*=\\s*([\\s\\S]*?);`));
  if (!match) return null;
  const values = [];
  const re = /'([^']+)'/g;
  let item;
  while ((item = re.exec(match[1])) !== null) values.push(item[1]);
  return values;
}

function parseQuotedArray(text, startPattern, quote) {
  const start = text.match(startPattern);
  if (!start) return null;
  const re = quote === '"' ? /"([^"]*)"/g : /'([^']*)'/g;
  const values = [];
  let item;
  while ((item = re.exec(start[1])) !== null) values.push(item[1]);
  return values;
}

function parseTsMeta(text) {
  const block = text.match(/export\s+const\s+MESSAGE_META\s*=\s*\{([\s\S]*?)\}\s+as\s+const\s+satisfies/);
  if (!block) return null;
  const map = new Map();
  const lineRe = /'([^']+)':\s*\{\s*dir:\s*'([^']+)',\s*kind:\s*'([^']+)',\s*channel:\s*'([^']+)',\s*permission:\s*'([^']+)'([\s\S]*?)\}/g;
  let item;
  while ((item = lineRe.exec(block[1])) !== null) {
    const rest = item[6];
    const resultMatch = rest.match(/resultType:\s*'([^']+)'/);
    map.set(item[1], {
      dir: item[2],
      kind: item[3],
      channel: item[4],
      permission: item[5],
      requiresId: /requiresId:\s*true/.test(rest),
      resultType: resultMatch ? resultMatch[1] : null,
    });
  }
  return map;
}

function parseCsharpConstants(text) {
  const map = new Map();
  const re = /public\s+const\s+string\s+(\w+)\s*=\s*"([^"]*)"\s*;/g;
  let item;
  while ((item = re.exec(text)) !== null) map.set(item[1], item[2]);
  return map;
}

function parseCsharpEnum(text, name) {
  const block = text.match(new RegExp(`public\\s+enum\\s+${name}\\s*\\{([\\s\\S]*?)\\}`));
  if (!block) return null;
  const values = [];
  const re = /^\s*([A-Za-z_]\w*)\s*,?\s*$/gm;
  let item;
  while ((item = re.exec(block[1])) !== null) values.push(item[1]);
  return values;
}

let source;
try {
  source = JSON.parse(readFileSync(SOURCE, 'utf8'));
} catch (err) {
  console.error(`[FAIL] contract: cannot read ${SOURCE}: ${err.message}`);
  process.exit(1);
}

const targets = source.generatedTargets ?? {};
const csText = readText(targets.csharp ?? '<missing csharp target>');
const tsText = readText(targets.typescript ?? '<missing typescript target>');

const messages = [...(source.messages ?? [])].sort((a, b) => compareCodepoint(a.type, b.type));
const jsonTypes = messages.map((m) => m.type);
const kinds = [...new Set(messages.map((m) => m.kind))].sort(compareCodepoint);
const channels = [...new Set(messages.map((m) => m.channel))].sort(compareCodepoint);
const dirs = [...new Set(messages.map((m) => m.dir))].sort(compareCodepoint);
const permissions = [...new Set(messages.map((m) => m.permission))].sort(compareCodepoint);
const commandTypes = messages.filter((m) => m.kind === 'command').map((m) => m.type);

const diffs = [];
function expect(where, expected, actual) {
  if (JSON.stringify(expected) !== JSON.stringify(actual)) {
    diffs.push(`${where}: expected ${JSON.stringify(expected)}, got ${JSON.stringify(actual)}`);
  }
}

const csVersionMatch = csText.match(/public\s+const\s+int\s+ProtocolVersion\s*=\s*(\d+)\s*;/);
const tsVersionMatch = tsText.match(/export\s+const\s+PROTOCOL_VERSION\s*=\s*(\d+)\s*;/);
expect('C# ProtocolVersion', String(source.version), csVersionMatch?.[1] ?? null);
expect('TS PROTOCOL_VERSION', String(source.version), tsVersionMatch?.[1] ?? null);

const csConsts = parseCsharpConstants(csText);
const csAllTypes = parseQuotedArray(csText, /public\s+static\s+readonly\s+string\[\]\s+AllTypes\s*=\s*\{([\s\S]*?)\};/, '"');
const csCommandTypes = parseQuotedArray(csText, /public\s+static\s+readonly\s+string\[\]\s+CommandTypes\s*=\s*\{([\s\S]*?)\};/, '"');
const csKindEnum = parseCsharpEnum(csText, 'MessageKind');
const csChannelEnum = parseCsharpEnum(csText, 'MessageChannel');

const tsUnion = parseUnion(tsText, 'MessageType');
const tsAllTypes = parseQuotedArray(tsText, /export\s+const\s+ALL_TYPES[^=]*=\s*\[([\s\S]*?)\];/, "'");
const tsMeta = parseTsMeta(tsText);

expect('C# AllTypes', jsonTypes, csAllTypes);
expect('C# type constants (values)', jsonTypes, [...csConsts.values()].sort(compareCodepoint));
expect('C# CommandTypes', commandTypes, csCommandTypes);
expect('C# MessageKind enum', kinds.map(toPascalCase).sort(compareCodepoint), csKindEnum);
expect('C# MessageChannel enum', channels.map(toPascalCase).sort(compareCodepoint), csChannelEnum);

expect('TS MessageType union', jsonTypes, tsUnion);
expect('TS ALL_TYPES', jsonTypes, tsAllTypes);
expect('TS Direction union', dirs, parseUnion(tsText, 'Direction'));
expect('TS MessageKind union', kinds, parseUnion(tsText, 'MessageKind'));
expect('TS MessageChannel union', channels, parseUnion(tsText, 'MessageChannel'));
expect('TS Permission union', permissions, parseUnion(tsText, 'Permission'));
expect('MESSAGE_META keys', jsonTypes, tsMeta ? [...tsMeta.keys()].sort(compareCodepoint) : null);

for (const message of messages) {
  const expectedName = `${toPascalCase(message.type)}Type`;
  if (!csConsts.has(expectedName)) {
    diffs.push(`C# constant ${expectedName}: missing`);
  } else {
    expect(`C# constant ${expectedName}`, message.type, csConsts.get(expectedName));
  }
}
for (const [name, value] of csConsts) {
  if (!jsonTypes.includes(value)) diffs.push(`C# constant ${name}: unexpected value "${value}"`);
}

for (const message of messages) {
  const actual = tsMeta?.get(message.type);
  if (!actual) {
    diffs.push(`MESSAGE_META[${message.type}]: missing`);
    continue;
  }
  expect(`MESSAGE_META[${message.type}]`, metaOf(message), actual);
}
if (tsMeta) {
  for (const key of tsMeta.keys()) {
    if (!jsonTypes.includes(key)) diffs.push(`MESSAGE_META[${key}]: unexpected key`);
  }
}

if (diffs.length > 0) {
  console.error(`[FAIL] contract: ${diffs.length} mismatch(es)`);
  for (const diff of diffs) console.error(`  - ${diff}`);
  process.exit(1);
}

console.log(`[OK] contract: ${messages.length} messages verified`);
