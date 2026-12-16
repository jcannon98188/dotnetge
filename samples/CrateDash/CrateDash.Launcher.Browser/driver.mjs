// The driver page of the sample game's browser build: it loads the published Launcher's own boot module (/dotnetge-boot.mjs) the way index.html does, so everything it
// exercises is what a player's browser gets. Every output line is POSTed to main.mjs as NDJSON (the same events as the Case runner, plus one `browser-run` event with the
// measurements the lane checks against its budget) and the exit code last.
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

// crate-dash:frame:N:tick:T
const frameOf = () => Number(document.title.split(':')[2]);
const tickOf = () => Number(document.title.split(':')[4]);

const total = 3;
const cases = [];
let failed = 0;
async function run(name, fn) {
  const start = performance.now();
  try {
    await fn();
    cases.push(name);
    await log({ event: 'case', name: `CrateDash.Launcher.Browser.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
    return true;
  } catch (error) {
    failed++;
    await log({ event: 'case', name: `CrateDash.Launcher.Browser.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.stack ?? error) });
    return false;
  }
}

await log({ event: 'run-start', registered: total });
let shim = null;
try {
  const { start } = await import('/dotnetge-boot.mjs');
  const canvas = document.getElementById('game');
  let reported = 0;
  let bootError = null;
  await run('The_published_Game_boots_in_the_browser', async () => {
    shim = await start({ canvas, placement, appArgs, storage: 'memory', onMemory: (bytes) => { reported = bytes; } });
    try { await shim.ready; } catch (error) { bootError = error; throw new Error(`${error.reasonCode ?? 'error'}: ${error.message}`); }
    if (shim.placement() !== placement) throw new Error(`the Game ran in the ${shim.placement()} placement, expected ${placement}`);
  });

  await run('The_Game_runs_its_rules_and_the_Hero_clock_advances', async () => {
    if (shim === null || bootError) throw new Error('the Launcher did not boot');
    await until(() => document.title.startsWith('crate-dash:frame:'), 'the first Frame to set the window title');
    // The title changes every thirty Frames; the round clock is in Fixed Updates, so a Game whose physics and rules run moves it on with the Frames.
    const first = frameOf();
    await until(() => frameOf() >= first + 90, 'ninety more Frames', 120000);
    if (!(tickOf() > 30)) throw new Error(`the Hero's round clock did not advance: ${document.title}`);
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
await log({ event: 'run-end', total, passed: cases.length, failed, skipped: 0, ok: failed === 0 && cases.length === total });
await finish(failed === 0 && cases.length === total ? 0 : 1);
