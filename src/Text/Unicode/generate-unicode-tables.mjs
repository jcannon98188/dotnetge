// Generates UnicodeTables.g.cs from the pinned Unicode Character Database Oracles (eng/oracles/manifest.json:
// unicode-data and unicode-derived-normalization-props, Unicode 18.0.0, the version HarfBuzz 15.2.0 ships).
//
// Usage: node generate-unicode-tables.mjs <repo root>
//
// The tables are the stop-gap UCD slice the Latin shaper needs (general category, canonical combining class, canonical
// decomposition and composition). Engine-v1-build/32 replaces them with the source-generated Unicode data.
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const repo = process.argv[2];
if (!repo) {
  console.error('usage: node generate-unicode-tables.mjs <repo root>');
  process.exit(2);
}

const cache = join(repo, 'eng', 'oracles', '.cache');
const unicodeData = readFileSync(join(cache, 'unicode-data', 'UnicodeData.txt'), 'utf8').split(/\r?\n/);
const normProps = readFileSync(join(cache, 'unicode-derived-normalization-props', 'DerivedNormalizationProps.txt'), 'utf8').split(/\r?\n/);
const mirroring = readFileSync(join(cache, 'unicode-bidi-mirroring', 'BidiMirroring.txt'), 'utf8').split(/\r?\n/);
const arabicShaping = readFileSync(join(cache, 'unicode-arabic-shaping', 'ArabicShaping.txt'), 'utf8').split(/\r?\n/);

// HarfBuzz numbers the general categories like this.
const GC = {
  Cc: 0, Cf: 1, Cn: 2, Co: 3, Cs: 4, Ll: 5, Lm: 6, Lo: 7, Lt: 8, Lu: 9, Mc: 10, Me: 11, Mn: 12, Nd: 13, Nl: 14, No: 15,
  Pc: 16, Pd: 17, Pe: 18, Pf: 19, Pi: 20, Po: 21, Ps: 22, Sc: 23, Sk: 24, Sm: 25, So: 26, Zl: 27, Zp: 28, Zs: 29,
};

const MAX = 0x110000;
const gc = new Uint8Array(MAX).fill(GC.Cn);
const ccc = new Uint8Array(MAX);
const dm = new Map(); // code point -> number[] (canonical only)
let rangeFirst = null;
for (const line of unicodeData) {
  if (!line) continue;
  const f = line.split(';');
  const cp = parseInt(f[0], 16);
  const name = f[1];
  if (name.endsWith(', First>')) {
    rangeFirst = cp;
    continue;
  }

  const first = name.endsWith(', Last>') ? rangeFirst : cp;
  for (let c = first; c <= cp; c++) {
    gc[c] = GC[f[2]];
    ccc[c] = +f[3];
  }

  if (f[5] && !f[5].startsWith('<') && !(cp >= 0xac00 && cp < 0xac00 + 11172)) {
    dm.set(cp, f[5].split(' ').map(h => parseInt(h, 16)));
  }
}

const compEx = new Set();
for (const raw of normProps) {
  const line = raw.replace(/#.*$/, '').trim();
  if (!line) continue;
  const [range, prop] = line.split(';').map(s => s.trim());
  if (prop !== 'Full_Composition_Exclusion') continue;
  const [a, b = a] = range.split('..').map(h => parseInt(h, 16));
  for (let c = a; c <= b; c++) compEx.add(c);
}

// Bidi_Mirroring_Glyph pairs, sorted by code point.
const mirror = [];
for (const raw of mirroring) {
  const line = raw.replace(/#.*$/, '').trim();
  if (!line) continue;
  const [a, b] = line.split(';').map(s => parseInt(s.trim(), 16));
  mirror.push([a, b]);
}

mirror.sort((x, y) => x[0] - y[0]);

// Joining types the way hb-ot-shaper-arabic.cc numbers its state machine columns: U 0, L 1, R 2, D 3 (Join_Causing joins both
// sides like a dual-joining letter), the Syriac Alaph group 4, the Dalath/Rish group 5, Transparent 7. Code points the file does
// not list are decided by the shaper from their general category.
const JT = { U: 0, L: 1, R: 2, D: 3, C: 3, T: 7 };
const joinList = [];
for (const raw of arabicShaping) {
  const line = raw.replace(/#.*$/, '').trim();
  if (!line) continue;
  const [cp, , type, group] = line.split(';').map(s => s.trim());
  let value = JT[type];
  if (group === 'ALAPH') value = 4;
  else if (group === 'DALATH RISH') value = 5;
  joinList.push([parseInt(cp, 16), value]);
}

joinList.sort((x, y) => x[0] - y[0]);

// General category ranges.
const gcStarts = [];
const gcValues = [];
for (let c = 0; c < MAX; c++) {
  if (c === 0 || gc[c] !== gc[c - 1]) {
    gcStarts.push(c);
    gcValues.push(gc[c]);
  }
}

// Canonical combining class ranges (non-zero only; a zero range ends the previous one).
const cccStarts = [];
const cccValues = [];
for (let c = 0; c < MAX; c++) {
  if (ccc[c] !== (c ? ccc[c - 1] : 0)) {
    cccStarts.push(c);
    cccValues.push(ccc[c]);
  }
}

// Decompositions: one entry per code point with a canonical mapping (singletons have b = 0).
const decompKeys = [...dm.keys()].sort((x, y) => x - y);
const decompA = decompKeys.map(k => dm.get(k)[0]);
const decompB = decompKeys.map(k => (dm.get(k).length > 1 ? dm.get(k)[1] : 0));

// Compositions: HarfBuzz composes a pair only when the composite is not excluded and is a starter.
const compose = [];
for (const [k, v] of dm) {
  if (v.length !== 2) continue;
  compose.push([v[0] * 0x200000 + v[1], !compEx.has(k) && ccc[k] === 0 ? k : 0]);
}
compose.sort((x, y) => x[0] - y[0]);

// The modified combining class table, copied from hb-unicode.cc (_hb_modified_combining_class).
const mcc = [0,1,2,3,4,5,6,7,8,9,22,15,16,17,23,18,19,20,21,14,24,12,25,13,10,11,26,28,29,30,31,32,33,27,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,4,85,86,87,88,89,90,5,92,93,94,95,96,97,98,99,100,101,102,3,104,105,106,107,108,109,110,111,112,113,114,115,116,117,118,119,120,121,122,123,124,125,126,127,128,129,132,131,131,133,134,135,136,137,138,139,140,141,142,143,144,145,146,147,148,149,150,151,152,153,154,155,156,157,158,159,160,161,162,163,164,165,166,167,168,169,170,171,172,173,174,175,176,177,178,179,180,181,182,183,184,185,186,187,188,189,190,191,192,193,194,195,196,197,198,199,200,201,202,203,204,205,206,207,208,209,210,211,212,213,214,215,216,217,218,219,220,221,222,223,224,225,226,227,228,229,230,231,232,233,234,235,236,237,238,239,240,241,242,243,244,245,246,247,248,249,250,251,252,253,254,255];

function emit(name, type, values, perLine = 12, hex = false) {
  const lines = [];
  for (let i = 0; i < values.length; i += perLine) {
    lines.push('        ' + values.slice(i, i + perLine).map(v => (hex ? '0x' + v.toString(16).toUpperCase() : String(v)) + (type === 'ulong' ? 'UL' : type === 'uint' ? 'u' : '')).join(', ') + ',');
  }

  const cast = type === 'byte' ? 'byte' : type;
  return `    internal static ReadOnlySpan<${type}> ${name} => new ${cast}[]\n    {\n${lines.join('\n')}\n    };\n`;
}

const out = `// <auto-generated>
// Generated by generate-unicode-tables.mjs from the pinned Unicode 18.0.0 Oracles (unicode-data, unicode-derived-normalization-props, unicode-bidi-mirroring, unicode-arabic-shaping).
// Do not edit by hand; run: node src/Text/Unicode/generate-unicode-tables.mjs .
// </auto-generated>
using System;

namespace DotNetGE.Text.Unicode;

/// <summary>The raw Unicode tables behind <see cref="UnicodeProperties"/>.</summary>
internal static class UnicodeTables
{
${emit('GcStarts', 'uint', gcStarts, 10)}
${emit('GcValues', 'byte', gcValues, 24)}
${emit('CccStarts', 'uint', cccStarts, 10)}
${emit('CccValues', 'byte', cccValues, 24)}
${emit('DecompKeys', 'uint', decompKeys, 10, true)}
${emit('DecompA', 'uint', decompA, 10, true)}
${emit('DecompB', 'uint', decompB, 10, true)}
${emit('ComposeKeys', 'ulong', compose.map(c => c[0]), 6, true)}
${emit('ComposeValues', 'uint', compose.map(c => c[1]), 10, true)}
${emit('MirrorKeys', 'uint', mirror.map(m => m[0]), 10, true)}
${emit('MirrorValues', 'uint', mirror.map(m => m[1]), 10, true)}
${emit('JoiningKeys', 'uint', joinList.map(j => j[0]), 10, true)}
${emit('JoiningValues', 'byte', joinList.map(j => j[1]), 24)}
${emit('ModifiedCombiningClass', 'byte', mcc, 24)}}
`;

writeFileSync(join(repo, 'src', 'Text', 'Unicode', 'UnicodeTables.g.cs'), out.replace(/\n/g, '\r\n'));
console.log(`gc ranges ${gcStarts.length}, ccc ranges ${cccStarts.length}, decompositions ${decompKeys.length}, compositions ${compose.length}`);
