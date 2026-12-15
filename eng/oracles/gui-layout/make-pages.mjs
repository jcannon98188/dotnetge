// Generates the Oracle input pages for GUI layout (ADR 0012, ADR 0020) from Yoga's gentest fixtures.
//
//   node eng/oracles/gui-layout/make-pages.mjs <yoga-checkout-or-extracted-tag> [outDir]
//
// Each page is Yoga's gentest template (gentest/test-template.html, minus the gentest scripts and the Ahem font) holding one fixture file
// twice, once for the ltr container and once for the rtl container (with Yoga's own textual start/end replacement), followed by one script
// that dumps, for every root in both containers, each element's inline longhand declarations and its border box relative to its parent.
// Run in headless Chromium with `--dump-dom` the page's output is the recorded Oracle output (`oracles record gui-layout-*`).
//
// Yoga fixtures are MIT licensed (see tests/recordings/gui-layout/YOGA-LICENSE). Source: facebook/yoga, tag v3.2.2, directory gentest/fixtures.
import { readdirSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { join, parse } from 'node:path';

const yoga = process.argv[2];
if (!yoga) {
  console.error('usage: node make-pages.mjs <yoga directory> [outDir]');
  process.exit(2);
}
const outDir = process.argv[3] ?? join(import.meta.dirname, '..', '..', '..', 'tests', 'recordings', 'gui-layout');
const fixtureDir = join(yoga, 'gentest', 'fixtures');

const style = `
    body { padding: 0; margin: 0; }
    div, span {
      box-sizing: border-box; position: relative; border: 0 solid black; margin: 0; padding: 0;
      display: flex; flex-direction: column; align-items: stretch; align-content: flex-start;
      justify-content: flex-start; flex-shrink: 0;
    }
    body>* { position: absolute; }
    #ltr-container>* { position: absolute; direction: ltr; }
    #rtl-container>* { position: absolute; direction: rtl; }
`;

// The dump script. Output is JSON in <script id="result">, so --dump-dom prints it unescaped.
const dump = `
(function () {
  function hasText(el) {
    for (const n of el.childNodes) {
      if (n.nodeType === 3 && n.textContent.trim() !== '') return true;
      if (n.nodeType === 1 && (n.tagName !== 'DIV' || hasText(n))) return true;
    }
    return false;
  }
  function declared(el) {
    const s = {};
    for (let i = 0; i < el.style.length; i++) s[el.style[i]] = el.style.getPropertyValue(el.style[i]);
    return s;
  }
  function node(el, parent) {
    const contents = getComputedStyle(el).display === 'contents';
    const rect = contents ? null : el.getBoundingClientRect();
    const box = contents ? parent : rect;
    return {
      s: declared(el),
      r: rect ? [rect.left - parent.left, rect.top - parent.top, rect.width, rect.height] : null,
      c: Array.from(el.children).map(function (c) { return node(c, box); }),
    };
  }
  const out = [];
  for (const dir of ['ltr', 'rtl']) {
    const container = document.getElementById(dir + '-container');
    for (const root of container.children) {
      if (root.id === 'default') continue;
      const origin = { left: 0, top: 0 };
      out.push({ id: dir + ':' + root.id, skipped: hasText(root) ? 'text' : null, tree: hasText(root) ? null : node(root, origin) });
    }
  }
  const json = JSON.stringify({ viewport: [innerWidth, innerHeight], roots: out });
  // Leave only the result in the DOM, so the dumped output holds the measurements and not the fixtures again.
  document.head.textContent = '';
  document.body.textContent = '';
  const result = document.createElement('script');
  result.type = 'application/json';
  result.id = 'result';
  result.textContent = json;
  document.body.appendChild(result);
})();
`;

function swap(text, a, b) {
  return text.replaceAll(a, b);
}

mkdirSync(outDir, { recursive: true });
for (const file of readdirSync(fixtureDir).sort()) {
  const name = parse(file).name;
  const fixture = readFileSync(join(fixtureDir, file), 'utf8').replaceAll('\r\n', '\n');
  // Yoga's gentest-driver.ts does exactly this textual replacement.
  const ltr = swap(swap(swap(swap(fixture, 'start', 'left'), 'end', 'right'), 'flex-left', 'flex-start'), 'flex-right', 'flex-end');
  const rtl = swap(swap(swap(swap(fixture, 'start', 'right'), 'end', 'left'), 'flex-right', 'flex-start'), 'flex-left', 'flex-end');
  const page = `<!DOCTYPE html>
<html>
<head>
<meta charset="UTF-8">
<title>${name}</title>
<style>${style}</style>
</head>
<body>
<div id="ltr-container">
${ltr}
<div id="default"></div>
</div>
<div id="rtl-container">
${rtl}
<div id="default"></div>
</div>
<script>${dump}</script>
</body>
</html>
`;
  writeFileSync(join(outDir, name + '.html'), page);
  console.log('wrote', name + '.html');
}
