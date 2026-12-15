// Merges the sliced output of extract-cts.mjs into one JSON list of distinct programs (usage: node merge-cts.mjs <dir of .jsonl> <out.json>).
// A program that two tests expect differently, and a program recorded without an expectation (createShaderModule), are dropped.
import fs from 'node:fs';
import path from 'node:path';

const dir = process.argv[2];
const out = process.argv[3];
const byCode = new Map();
let total = 0;
let conflicts = 0;
for (const f of fs.readdirSync(dir).filter(f => f.endsWith('.jsonl'))) {
  for (const line of fs.readFileSync(path.join(dir, f), 'utf8').split('\n')) {
    if (!line.trim()) continue;
    let r;
    try { r = JSON.parse(line); } catch { continue; }
    total++;
    const key = r.code.replace(/\r\n/g, '\n');
    const prev = byCode.get(key);
    if (!prev) byCode.set(key, { ...r, code: key, ids: [r.id] });
    else {
      if (prev.expected !== r.expected) { prev.conflict = true; conflicts++; }
      if (prev.ids.length < 3) prev.ids.push(r.id);
    }
  }
}
const list = [...byCode.values()].filter(r => !r.conflict && typeof r.expected === "boolean");
fs.writeFileSync(out, JSON.stringify(list));
const acc = list.filter(r => r.expected === true).length;
const bytes = list.reduce((n, r) => n + r.code.length, 0);
console.log(`records ${total}, unique programs ${byCode.size}, conflicting duplicates ${conflicts}, kept ${list.length} (accept ${acc}, reject ${list.length - acc}), ${bytes} bytes`);
const via = {};
for (const r of list) via[r.via] = (via[r.via] ?? 0) + 1;
console.log(JSON.stringify(via));
const big = list.filter(r => r.code.length > 100000).length;
console.log(`programs over 100 KB: ${big}`);
