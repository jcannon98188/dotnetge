// The page the driver (main.mjs) opens in headless Chromium. Query: `mode=conformance|shim`, `placement=worker|same-thread`, `args=<json array of Case flags>`.
// Every output line is POSTed to the driver, and the exit code last.
const query = new URLSearchParams(location.search);
const mode = query.get('mode') ?? 'conformance';
const placement = query.get('placement') ?? 'worker';
const args = JSON.parse(query.get('args') ?? '[]');
const runtimeUrl = '/fw/_framework/dotnet.js';

let chain = Promise.resolve();
const post = (path, body) => { chain = chain.then(() => fetch(path, { method: 'POST', body }).catch(() => {})); return chain; };
const log = (line) => post('/log', String(line));
const finish = async (code) => { await post('/done', String(code)); };

addEventListener('error', (e) => { log(`{"event":"error","message":${JSON.stringify('page error: ' + e.message)}}`); });
addEventListener('unhandledrejection', (e) => { log(`{"event":"error","message":${JSON.stringify('unhandled rejection: ' + (e.reason?.stack ?? e.reason))}}`); });

try {
  if (mode === 'shim') {
    const { runShimCases } = await import('/t/shim-cases.mjs');
    await finish(await runShimCases({ runtimeUrl, log, args, canvas: document.getElementById('game') }));
  } else if (placement === 'same-thread') {
    const { runConformance } = await import('/t/conformance.mjs');
    await finish(await runConformance({ runtimeUrl, args, log }));
  } else {
    const worker = new Worker('/t/worker.mjs', { type: 'module' });
    worker.onmessage = (e) => { if ('line' in e.data) log(e.data.line); else finish(e.data.done); };
    worker.onerror = (e) => { log(`{"event":"error","message":${JSON.stringify('worker error: ' + e.message)}}`); finish(1); };
    worker.postMessage({ run: '/t/conformance.mjs', runtimeUrl, args });
  }
} catch (error) {
  await log(`{"event":"error","message":${JSON.stringify(String(error?.stack ?? error))}}`);
  await finish(1);
}
