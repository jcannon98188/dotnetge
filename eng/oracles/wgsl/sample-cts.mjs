// Samples the WebGPU CTS shader-validation programs into tests/corpus/wgsl/cts (ADR 0020).
//
// The input is the JSON list that extract-cts.mjs writes (merge step included): one entry per distinct program with the CTS expectation (accept or
// reject) the test asserts. The sample is deterministic and needs no random seed: a program is kept when the SHA-256 of its text, read as a number,
// is divisible by <modulus> (default 28, about one program in 28); and every test (spec file plus test name) keeps at least its lowest-hash
// program, so no rare test is lost. The files are named after the test and a hash prefix, and cts-expectations.txt records the expectation:
//
//   node eng/oracles/wgsl/sample-cts.mjs <merged.json> [modulus]
//
// The programs are third-party test data under the BSD 3-Clause license of gpuweb/cts (see tests/corpus/wgsl/README.md). Nothing here runs the
// tests: the expectation comes from the CTS source, and the verdicts that gate the compiler come from Tint (eng/oracles/manifest.json).
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const corpus = path.join(repo, 'tests', 'corpus', 'wgsl');
const [input, modulusArg] = process.argv.slice(2);
if (!input) {
  console.error('usage: node eng/oracles/wgsl/sample-cts.mjs <merged.json> [modulus]');
  process.exit(2);
}

const modulus = BigInt(modulusArg ?? 28);
const programs = JSON.parse(fs.readFileSync(input, 'utf8'));
const groups = new Map();
for (const p of programs) {
  const text = p.code.replace(/\r\n/g, '\n');
  const digest = crypto.createHash('sha256').update(text, 'utf8').digest('hex');
  const parts = p.id.split(':');
  const spec = parts[0].replace('webgpu/shader/validation/', '');
  const test = parts[1];
  const key = `${spec}:${test}`;
  const entry = { text, digest, key, spec, test, expected: p.expected, id: p.id };
  const list = groups.get(key) ?? [];
  list.push(entry);
  groups.set(key, list);
}

const chosen = [];
for (const [, list] of groups) {
  list.sort((a, b) => (a.digest < b.digest ? -1 : 1));
  const hits = list.filter(e => BigInt('0x' + e.digest) % modulus === 0n);
  chosen.push(...(hits.length > 0 ? hits : [list[0]]));
}

const dir = path.join(corpus, 'cts');
fs.rmSync(dir, { recursive: true, force: true });
fs.mkdirSync(dir, { recursive: true });
const lines = [];
let accept = 0;
let bytes = 0;
for (const e of chosen.sort((a, b) => (a.spec + a.test + a.digest < b.spec + b.test + b.digest ? -1 : 1))) {
  const name = `${e.spec.replaceAll('/', '.')}.${e.test}.${e.digest.slice(0, 10)}.wgsl`;
  fs.writeFileSync(path.join(dir, name), e.text);
  bytes += Buffer.byteLength(e.text);
  if (e.expected) accept++;
  lines.push(`${name}\t${e.expected ? 'accept' : 'reject'}\n`);
}

fs.writeFileSync(path.join(corpus, 'cts-expectations.txt'), lines.join(''));
console.log(`${programs.length} programs, ${groups.size} tests, sampled ${chosen.length} (${accept} accept, ${chosen.length - accept} reject), ${bytes} bytes`);
