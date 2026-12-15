// Records naga's accept or reject verdict for every corpus program (ADR 0020).
//
// naga-cli is published only as a Rust crate (and as source), so it cannot be a hash-pinned download in manifest.json ("nothing is built from
// source"). Its verdicts are therefore recorded by hand, with the tool installed locally:
//
//   cargo install naga-cli --version 31.0.1 --locked
//   node eng/oracles/wgsl/record-naga.mjs <path to naga> [set ...]       (sets default to: own cts)
//
// Each line of tests/corpus/wgsl/<set>.naga.verdicts.txt is  name TAB verdict TAB sha256-of-the-program  (line endings normalised to LF), so
// the Case that reads it detects a corpus file that changed after the recording. naga.json names the tool and its version. Because naga is not
// in the manifest, the nightly drift run does not rerun it: re-record by hand when the pinned version changes.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const corpus = path.join(repo, 'tests', 'corpus', 'wgsl');
const [naga, ...requested] = process.argv.slice(2);
if (!naga) {
  console.error('usage: node eng/oracles/wgsl/record-naga.mjs <path to naga> [set ...]');
  process.exit(2);
}

const version = spawnSync(naga, ['--version'], { encoding: 'utf8' }).stdout.trim();
if (!/^\d+\.\d+\.\d+$/.test(version)) {
  console.error(`could not read the naga version from '${naga} --version'`);
  process.exit(2);
}

const sets = requested.length > 0 ? requested : ['own', 'cts'];
for (const set of sets) {
  const dir = path.join(corpus, set);
  const files = fs.readdirSync(dir).filter(f => f.endsWith('.wgsl')).sort();
  const lines = [];
  for (const file of files) {
    const bytes = fs.readFileSync(path.join(dir, file));
    const sha = crypto.createHash('sha256').update(bytes.toString('latin1').replace(/\r\n/g, '\n'), 'latin1').digest('hex');
    const run = spawnSync(naga, [file], { cwd: dir, encoding: 'utf8', timeout: 60000 });
    const text = `${run.stdout ?? ''}${run.stderr ?? ''}`;
    let verdict = 'error';
    if (run.status === 0) verdict = 'accept';
    else if (run.status !== null && run.status !== 101 && /error/i.test(text) && !/panicked/i.test(text)) verdict = 'reject';
    lines.push(`${file}\t${verdict}\t${sha}\n`);
  }

  fs.writeFileSync(path.join(corpus, `${set}.naga.verdicts.txt`), lines.join(''));
  const tally = {};
  for (const l of lines) tally[l.split('\t')[1]] = (tally[l.split('\t')[1]] ?? 0) + 1;
  console.log(`${set}: ${files.length} programs ${JSON.stringify(tally)}`);
}

fs.writeFileSync(path.join(corpus, 'naga.json'), JSON.stringify({ tool: 'naga-cli', version, install: `cargo install naga-cli --version ${version} --locked` }, null, 2) + '\n');
console.log(`naga ${version}`);
