// The driver page of the browser lane: it loads the published Launcher's own boot module (/dotnetge-boot.mjs) the way index.html does, so everything it
// exercises is what a player's browser gets, and checks what the acceptance of the browser Launcher asks for. Every output line is POSTed to main.mjs as NDJSON
// (the same events as the Case runner, plus one `browser-run` event with the measurements the lane checks against its budgets) and the exit code last.
const query = new URLSearchParams(location.search);
const placement = query.get('placement') ?? 'worker';
const appArgs = JSON.parse(query.get('args') ?? '[]');

let chain = Promise.resolve();
const post = (path, body) => { chain = chain.then(() => fetch(path, { method: 'POST', body }).catch(() => {})); return chain; };
const log = (value) => post('/log', typeof value === 'string' ? value : JSON.stringify(value));
const finish = async (code) => { await post('/done', String(code)); };

addEventListener('error', (e) => { log({ event: 'error', message: `page error: ${e.message}` }); });
addEventListener('unhandledrejection', (e) => { log({ event: 'error', message: `unhandled rejection: ${e.reason?.stack ?? e.reason}` }); });

const until = async (condition, what, timeoutMs = 60000) => {
  const start = performance.now();
  while (!condition()) {
    if (performance.now() - start > timeoutMs) throw new Error(`timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 20));
  }
};

const cases = [];
let failed = 0;
async function run(name, fn) {
  const start = performance.now();
  try {
    await fn();
    cases.push(name);
    await log({ event: 'case', name: `Launcher.Browser.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
    return true;
  } catch (error) {
    failed++;
    await log({ event: 'case', name: `Launcher.Browser.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.stack ?? error) });
    return false;
  }
}

await log({ event: 'run-start', registered: 4 });
let shim = null;
try {
  await run('The_published_build_carries_the_Boot_Manifest_the_generator_computed', async () => {
    const response = await fetch('/dotnetge.boot-manifest.json');
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const manifest = await response.json();
    if (JSON.stringify(manifest.optionalFeatures) !== '["depth-clip-control"]') throw new Error(`optionalFeatures: ${JSON.stringify(manifest.optionalFeatures)}`);
    if (manifest.minimumLimits?.maxBindGroups !== 4) throw new Error(`minimumLimits: ${JSON.stringify(manifest.minimumLimits)}`);
  });

  const { start } = await import('/dotnetge-boot.mjs');
  const canvas = document.getElementById('game');
  let reported = 0;
  let bootError = null;
  await run('The_published_Launcher_boots_the_Game_after_the_Boot_Manifest_check', async () => {
    shim = await start({ canvas, placement, appArgs, storage: 'memory', onMemory: (bytes) => { reported = bytes; } });
    try { await shim.ready; } catch (error) { bootError = error; throw new Error(`${error.reasonCode ?? 'error'}: ${error.message}`); }
    if (shim.placement() !== placement) throw new Error(`the Game ran in the ${shim.placement()} placement, expected ${placement}`);
  });

  await run('The_Game_runs_Frames_and_its_Platform_Commands_reach_the_page', async () => {
    if (shim === null || bootError) throw new Error('the Launcher did not boot');
    await until(() => document.title.startsWith('smoke:frame:'), 'the first Frame to set the window title');
    // The title changes every thirty Frames: reaching a later one proves the Frame loop keeps running.
    const first = Number(document.title.split(':')[2]);
    await until(() => Number(document.title.split(':')[2]) >= first + 60, 'sixty more Frames', 120000);
  });

  let linearMemoryBytes = 0;
  await run('The_Worker_Host_reports_the_linear_memory_the_runtime_holds', async () => {
    if (shim === null || bootError) throw new Error('the Launcher did not boot');
    await until(() => shim.linearMemoryBytes() > 0, 'the linear memory size');
    linearMemoryBytes = shim.linearMemoryBytes();
    if (reported <= 0) throw new Error('the onMemory callback never ran');
  });

  await log({ event: 'browser-run', placement, linearMemoryBytes, title: document.title });
} catch (error) {
  failed++;
  await log({ event: 'error', message: String(error?.stack ?? error) });
}
shim?.stop();
const total = 4;
await log({ event: 'run-end', total, passed: cases.length, failed, skipped: 0, ok: failed === 0 && cases.length === total });
await finish(failed === 0 && cases.length === total ? 0 : 1);
