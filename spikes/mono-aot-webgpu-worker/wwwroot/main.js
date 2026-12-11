// SPIKE (engine-architecture/19) - throwaway.
// The "platform half": owns the canvas element and DOM input, batches input, and speaks one message
// protocol to the game half. Placements (?mode=):
//   worker   game half in a dedicated Worker (the ADR 0006 design)
//   channel  game half on the main thread, same protocol over an in-process MessageChannel (the fallback)
//   direct   game half on the main thread, input handed over by a plain function call (no message hop: the baseline)
// Input flush policy (?flush=): raf = one batch per animation frame (ADR 0006 as written), event = post at event time.
const params = new URLSearchParams(location.search);
const mode = ['worker', 'channel', 'direct'].includes(params.get('mode')) ? params.get('mode') : 'worker';
const flushMode = params.get('flush') === 'event' ? 'event' : 'raf';
const W = 800, H = 600, N = Number(params.get('n') ?? 10000);
const epoch = () => performance.timeOrigin + performance.now();

const canvas = document.getElementById('c');
const out = document.getElementById('out');
const spike = window.__spike = { mode, flushMode, ready: false, error: null, logs: [], stats: null, dump: null, pointerLock: { requests: 0, changes: 0, errors: 0, locked: false, lockedMoves: 0, nonZeroMovement: 0 }, sentBatches: 0 };
const show = () => { out.textContent = JSON.stringify({ mode, flushMode, ready: spike.ready, error: spike.error, stats: spike.stats, pointerLock: spike.pointerLock }, null, 1); };

let port, offscreen;
const deliverRef = { fn: null };
const stall = Number(params.get('stall') ?? 0);
const raw = params.get('raw') === '1';   // use pointerrawupdate (not frame-aligned) instead of pointermove
const initMsg = { type: 'init', placement: mode, w: W, h: H, n: N, stall };
// Main-thread responsiveness probe: its own rAF cadence, independent of where the game runs.
spike.mainIntervals = [];
{ let last = 0; (function probe(ts) { if (last) spike.mainIntervals.push(ts - last); last = ts; requestAnimationFrame(probe); })(performance.now()); }
spike.resetMain = () => { spike.mainIntervals.length = 0; };
if (mode === 'worker') {
  offscreen = canvas.transferControlToOffscreen();
  const worker = new Worker('./worker.js', { type: 'module' });
  worker.addEventListener('error', (e) => { spike.error = 'worker error: ' + (e.message || e.filename); show(); });
  port = worker;
} else {
  const ch = new MessageChannel();
  port = ch.port1;
  const { start } = await import('./game-host.js');
  start(canvas, ch.port2, { ...initMsg, deliverRef: mode === 'direct' ? deliverRef : null });
  ch.port2.start();
}
port.addEventListener?.('message', onMsg);
if (port.start) port.start();
function onMsg(e) {
  const m = e.data;
  if (m.type === 'ready') { spike.ready = true; spike.info = m.info; }
  else if (m.type === 'error') { spike.error = m.stage + ': ' + m.text; }
  else if (m.type === 'stats') spike.stats = m;
  else if (m.type === 'log') spike.logs.push(m.text);
  else if (m.type === 'dump') spike.dump = m.result;
  else if (m.type === 'reset-ack') spike.resetAck = true;
  show();
}
if (mode === 'worker') port.postMessage({ ...initMsg, canvas: offscreen }, [offscreen]);

// ---- DOM input -> batch (5 doubles per event: kind, event.timeStamp epoch, handler epoch, a, b) ----
const batch = [];
let scheduled = false;
const tsEpoch = (e) => performance.timeOrigin + e.timeStamp;
const push = (kind, e, a, b) => {
  batch.push(kind, tsEpoch(e), epoch(), a, b);
  if (flushMode === 'event' && !scheduled) { scheduled = true; queueMicrotask(() => { scheduled = false; flush(); }); }
};
const pos = (e) => [e.offsetX * (W / canvas.clientWidth), e.offsetY * (H / canvas.clientHeight)];
canvas.addEventListener(raw ? 'pointerrawupdate' : 'pointermove', (e) => {
  if (document.pointerLockElement === canvas) { spike.pointerLock.lockedMoves++; if (e.movementX || e.movementY) spike.pointerLock.nonZeroMovement++; push(5, e, e.movementX, e.movementY); }
  else push(1, e, ...pos(e));
});
canvas.addEventListener('pointerdown', (e) => push(2, e, ...pos(e)));
canvas.addEventListener('pointerup', (e) => push(3, e, 0, 0));
addEventListener('keydown', (e) => push(4, e, e.keyCode, 1));
canvas.addEventListener('click', () => { spike.pointerLock.requests++; canvas.requestPointerLock?.(); });
document.addEventListener('pointerlockchange', () => { spike.pointerLock.changes++; spike.pointerLock.locked = document.pointerLockElement === canvas; show(); });
document.addEventListener('pointerlockerror', () => { spike.pointerLock.errors++; show(); });

function flush() {
  const buf = new Float64Array(2 + batch.length);
  buf[0] = batch.length / 5; buf[1] = epoch(); buf.set(batch, 2); batch.length = 0;
  if (mode === 'direct') deliverRef.fn?.(buf.buffer);
  else port.postMessage({ type: 'input', buf: buf.buffer }, [buf.buffer]); // transferable
  spike.sentBatches++;
}
// raf policy: always one batch per animation frame, even if empty. Registered before the game's rAF
// callback so that in `direct` mode the batch is in before the same frame's game callback runs.
(function pump() { if (spike.ready && flushMode === 'raf') flush(); requestAnimationFrame(pump); })();

spike.reset = () => { spike.resetAck = false; port.postMessage({ type: 'reset' }); };
spike.requestDump = () => { spike.dump = null; port.postMessage({ type: 'dump' }); };
addEventListener('error', (e) => { spike.error = 'window error: ' + e.message; show(); });
