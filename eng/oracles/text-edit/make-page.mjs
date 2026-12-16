// Generates the Oracle input page for GUI text editing (ADR 0026, ADR 0020).
//
//   node eng/oracles/text-edit/make-page.mjs [outFile]
//
// The page holds a corpus of editing scenarios: a text, a width, and a list of operations (caret movement by character, line edge, line and text
// edge; selection extension; Backspace and Delete; typing; select all). It loads Lato Regular from the Oracle cache by a relative file URL (the same
// baked font the engine lays out with), runs every scenario in a `contenteditable` element, and after each operation records the DOM Selection's anchor
// and focus as UTF-16 offsets and the text. Run in headless Chromium with `--dump-dom` the page's output is the recorded Oracle output
// (`oracles record text-edit`); the engine's Cases replay each scenario's operations on the edit model and compare the trace.
//
// The random sequences use a fixed seed, so the page is the same on every run.
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';

const outFile = process.argv[2] ?? join(import.meta.dirname, '..', '..', '..', 'tests', 'recordings', 'text-edit', 'text-edit.html');

// Operation codes:
//   L R          move one grapheme left or right (a selection collapses to its start or end)
//   SL SR        extend the selection one grapheme left or right
//   H E          move to the start or end of the visual line;  SH SE extend to it
//   U D          move one visual line up or down (remembering x);  SU SD extend
//   CH CE        move to the start or end of the text;  SCH SCE extend
//   BS DEL       Backspace and Delete
//   ALL          select all
//   T:<text>     type text
//   P:<n>        place the caret at UTF-16 offset n;  X:<a>:<f> select from anchor a to focus f
const TEXTS = [
  { id: 'prose', text: 'The quick brown fox jumps over the lazy dog and keeps running far away', width: 300, vertical: true },
  { id: 'short', text: 'hello world', width: 600, vertical: true },
  { id: 'accents', text: 'fíne café éé ffi', width: 600, vertical: true },
  { id: 'hard-breaks', text: 'one two\nthree four five six seven eight\n\nlast line here', width: 200, vertical: true },
  { id: 'emoji', text: 'a\u{1F468}‍\u{1F469}‍\u{1F467}b \u{1F1EB}\u{1F1F7}x \u{1F44D}\u{1F3FD}z', width: 600, vertical: false },
  { id: 'scripts', text: '한 कुक्षि x', width: 600, vertical: false },
];

// Hand-written sequences, one per behaviour a reader of the recording wants to see named.
const HAND = [
  ['prose', 'walk-right-across-a-wrap', Array(40).fill('R')],
  ['prose', 'walk-left-across-a-wrap', ['CE', ...Array(40).fill('L')]],
  ['prose', 'line-edges', ['E', 'E', 'R', 'H', 'D', 'D', 'D', 'U', 'U', 'U', 'U', 'CE', 'CH', 'E']],
  ['prose', 'down-keeps-x', ['R', 'R', 'R', 'D', 'D', 'U', 'U', 'U']],
  ['prose', 'end-then-right-left', ['E', 'R', 'L', 'L', 'L', 'E', 'D', 'E', 'H']],
  ['prose', 'select-by-grapheme-and-delete', ['R', 'R', 'R', 'SR', 'SR', 'BS', 'L', 'DEL', 'E', 'H']],
  ['prose', 'selection-collapses-to-its-ends', ['X:4:9', 'L', 'X:4:9', 'R', 'X:9:4', 'L', 'X:9:4', 'R']],
  ['prose', 'extend-down-and-up', ['R', 'SD', 'SD', 'SU', 'SU', 'SU', 'BS']],
  ['prose', 'select-all-and-type', ['ALL', 'T:x', 'T:yz', 'BS', 'BS', 'BS', 'BS']],
  ['prose', 'delete-at-the-edges', ['BS', 'DEL', 'CE', 'DEL', 'BS']],
  ['prose', 'type-in-the-middle-reflows', ['P:28', 'T:abcdefghij', 'D', 'U', 'U', 'E']],
  ['short', 'walk-and-delete', ['R', 'R', 'R', 'SR', 'SR', 'BS', 'L', 'DEL', 'E', 'H']],
  ['short', 'extend-to-line-edges', ['P:5', 'SE', 'SH', 'SH', 'SE']],
  ['short', 'extend-to-text-edges', ['P:5', 'SCE', 'SCH', 'BS']],
  ['accents', 'combining-mark-moves-with-its-base', ['R', 'R', 'R', 'R', 'L', 'L']],
  ['accents', 'backspace-over-a-combining-sequence', ['P:13', 'BS', 'BS']],
  ['accents', 'delete-over-a-combining-sequence', ['P:11', 'DEL', 'DEL']],
  ['emoji', 'walk-over-zwj-flag-and-modifier-sequences', Array(14).fill('R')],
  ['emoji', 'walk-back-over-zwj-flag-and-modifier-sequences', ['CE', ...Array(14).fill('L')]],
  ['emoji', 'backspace-over-a-zwj-sequence', ['R', 'R', 'BS', 'BS']],
  ['emoji', 'delete-over-a-zwj-sequence', ['R', 'DEL', 'DEL']],
  ['emoji', 'backspace-over-a-flag', ['P:11', 'R', 'BS', 'BS']],
  ['emoji', 'backspace-over-a-skin-tone-modifier', ['P:17', 'R', 'BS', 'BS']],
  ['scripts', 'walk-over-hangul-and-devanagari-clusters', Array(8).fill('R')],
  ['scripts', 'backspace-over-an-indic-cluster', ['P:6', 'R', 'BS', 'BS', 'BS']],
  ['hard-breaks', 'walk-lines-and-hard-breaks', ['E', 'R', 'R', 'E', 'D', 'D', 'D', 'U', 'U', 'U', 'U', 'U']],
  ['hard-breaks', 'edges-of-lines-with-hard-breaks', ['E', 'D', 'H', 'D', 'E', 'D', 'E', 'D', 'H']],
  ['hard-breaks', 'backspace-joins-lines', ['P:8', 'BS', 'BS', 'DEL']],
];

// A deterministic generator (mulberry32) for the random sequences.
function rng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const horizontal = ['L', 'L', 'R', 'R', 'R', 'SL', 'SR', 'SR', 'H', 'E', 'CH', 'CE', 'SH', 'SE', 'ALL', 'BS', 'BS', 'DEL', 'T:a', 'T:b', 'T:é', 'T: '];
const vertical = ['U', 'D', 'D', 'SU', 'SD'];
const SEED = 20260101;
const RANDOM_PER_TEXT = 12;
const RANDOM_LENGTH = 24;

const segmenter = new Intl.Segmenter('en', { granularity: 'grapheme' });
function boundaries(text) {
  const list = [];
  for (const s of segmenter.segment(text)) list.push(s.index);
  list.push(text.length);
  return list;
}

const random = rng(SEED);
const scenarios = [];
for (const [textId, name, ops] of HAND) {
  const t = TEXTS.find((x) => x.id === textId);
  scenarios.push({ id: `${textId}/${name}`, text: t.text, width: t.width, ops });
}
for (const t of TEXTS) {
  const stops = boundaries(t.text);
  const alphabet = t.vertical ? [...horizontal, ...vertical, ...vertical] : horizontal;
  for (let i = 0; i < RANDOM_PER_TEXT; i++) {
    const ops = [`P:${stops[Math.floor(random() * stops.length)]}`];
    for (let k = 0; k < RANDOM_LENGTH; k++) ops.push(alphabet[Math.floor(random() * alphabet.length)]);
    scenarios.push({ id: `${t.id}/random-${String(i).padStart(2, '0')}`, text: t.text, width: t.width, ops });
  }
}

// A right-to-left run inside left-to-right text. The engine's layout shapes left-to-right text only (visual reordering of caret movement is carried
// over), and this walk records logical offsets in headless Chromium too, so the scenario is a plain hand-written one that pins that agreement.
scenarios.push({ id: 'bidi/walk-right-over-hebrew', text: 'abc אבג def', width: 600, ops: ['R', 'R', 'R', 'R', 'R', 'R', 'R', 'R', 'R', 'R'] });

const run = `
(async function () {
  const scenarios = ${JSON.stringify(scenarios)};
  await document.fonts.load('20px Lato');
  const ed = document.getElementById('ed');
  function locate(offset) {
    let total = 0;
    const walker = document.createTreeWalker(ed, NodeFilter.SHOW_TEXT);
    let n, last = null;
    while ((n = walker.nextNode())) {
      if (offset <= total + n.textContent.length) return [n, offset - total];
      total += n.textContent.length;
      last = n;
    }
    return last ? [last, last.textContent.length] : [ed, 0];
  }
  function offsetOf(node, off) {
    let total = 0;
    const walker = document.createTreeWalker(ed, NodeFilter.SHOW_TEXT);
    let n;
    while ((n = walker.nextNode())) {
      if (n === node) return total + off;
      total += n.textContent.length;
    }
    if (node === ed) { let t = 0; for (let i = 0; i < off; i++) t += ed.childNodes[i].textContent.length; return t; }
    return -1;
  }
  const MOVES = {
    L: ['move', 'left', 'character'], R: ['move', 'right', 'character'], SL: ['extend', 'left', 'character'], SR: ['extend', 'right', 'character'],
    H: ['move', 'backward', 'lineboundary'], E: ['move', 'forward', 'lineboundary'], SH: ['extend', 'backward', 'lineboundary'], SE: ['extend', 'forward', 'lineboundary'],
    U: ['move', 'backward', 'line'], D: ['move', 'forward', 'line'], SU: ['extend', 'backward', 'line'], SD: ['extend', 'forward', 'line'],
    CH: ['move', 'backward', 'documentboundary'], CE: ['move', 'forward', 'documentboundary'],
    SCH: ['extend', 'backward', 'documentboundary'], SCE: ['extend', 'forward', 'documentboundary'],
  };
  function state() {
    const s = getSelection();
    return [offsetOf(s.anchorNode, s.anchorOffset), offsetOf(s.focusNode, s.focusOffset), ed.textContent];
  }
  const results = [];
  for (const sc of scenarios) {
    ed.style.width = sc.width + 'px';
    ed.textContent = sc.text;
    ed.focus();
    const s = getSelection();
    s.collapse(ed.firstChild, 0);
    const trace = [state()];
    for (const op of sc.ops) {
      if (op in MOVES) s.modify(...MOVES[op]);
      else if (op === 'BS') document.execCommand('delete');
      else if (op === 'DEL') document.execCommand('forwardDelete');
      else if (op === 'ALL') document.execCommand('selectAll');
      else if (op.startsWith('T:')) document.execCommand('insertText', false, op.slice(2));
      else if (op.startsWith('P:')) { const [n, o] = locate(+op.slice(2)); s.collapse(n, o); }
      else if (op.startsWith('X:')) { const p = op.split(':'); const a = locate(+p[1]), f = locate(+p[2]); s.setBaseAndExtent(a[0], a[1], f[0], f[1]); }
      else throw new Error('unknown op ' + op);
      trace.push(state());
    }
    results.push({ id: sc.id, text: sc.text, width: sc.width, ops: sc.ops, trace });
  }
  const result = document.createElement('script');
  result.type = 'application/json';
  result.id = 'result';
  result.textContent = JSON.stringify({ font: 'Lato Regular 20px', scenarios: results });
  document.head.textContent = '';
  document.body.textContent = '';
  document.body.appendChild(result);
})();
`;

const page = `<!DOCTYPE html>
<html>
<head>
<meta charset="UTF-8">
<title>text-edit</title>
<style>
@font-face { font-family: 'Lato'; src: url('../../../eng/oracles/.cache/font-lato-regular/Lato-Regular.ttf'); }
body { margin: 8px; }
#ed { font-family: 'Lato'; font-size: 20px; white-space: pre-wrap; outline: none; padding: 0; margin: 0; }
</style>
</head>
<body><div id="ed" contenteditable="true"></div>
<script>${run}</script>
</body>
</html>
`;

mkdirSync(dirname(outFile), { recursive: true });
writeFileSync(outFile, page);
console.log('wrote', outFile, scenarios.length, 'scenarios');
