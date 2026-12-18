// Runs the published browser Launcher of the 3D stress demo in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) the way a player's browser would meet it, and checks what a player would
// see (ADR 0006, ADR 0021, ADR 0029, ADR 0044): the Game draws its lit, shadowed world, its crowd and its counter to the page's canvas, a key steps the scale up a level and the counter follows, and the Launcher has
// replayed its embedded Recording with every World-hash checkpoint matching.
// Usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread]
// This process is a plain static host for <publish-dir>/wwwroot (no cross-origin isolation headers, no server logic: ADR 0006 needs none) and, under /driver/, the page of this directory; it drives the page
// over the DevTools protocol (screenshots of the canvas, real keys) and prints the Case events as NDJSON: run-start, one case event each, a browser-run event with the measurements the lane checks against its
// budget, and run-end. It exits 0 when every Case passed. The screenshots are kept in artifacts/browser, for a person to look at.
//
// What this run is and is not: headless Chromium has no GPU in CI, so WebGPU runs on SwiftShader, Chromium's software Vulkan. It proves the published build boots, draws and steps on a WebGPU adapter and that the
// picture is not empty; it says nothing about the frame time a player's GPU would give, and the run reports the adapter it used so that is not mistaken for one.
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, normalize, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { decodePng } from '../../../tests/DotNetGE.Launcher.Browser.Canvas/png.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '..', '..', '..');
const [root, ...rest] = process.argv.slice(2);
if (!root) {
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread]');
  process.exit(2);
}

let placement = 'worker';
for (let i = 0; i < rest.length; i++) {
  if (rest[i] === '--placement') placement = rest[++i];
  else { console.error(`unknown argument '${rest[i]}'`); process.exit(2); }
}
if (placement !== 'worker' && placement !== 'same-thread') {
  console.error(`unknown placement '${placement}'`);
  process.exit(2);
}

/** The browser: the pinned chrome-headless-shell of eng/oracles, an explicit override, and (outside CI only) an installed Edge or Chrome. */
function findBrowser() {
  if (process.env.DOTNETGE_CHROME && existsSync(process.env.DOTNETGE_CHROME)) return process.env.DOTNETGE_CHROME;
  const cache = join(repo, 'eng', 'oracles', '.cache', 'chrome-headless-shell');
  const marker = join(cache, '.oracle.json');
  if (existsSync(marker)) {
    const executable = join(cache, JSON.parse(readFileSync(marker, 'utf8')).executable);
    if (existsSync(executable)) return executable;
  }
  if (!process.env.CI) {
    const candidates = [
      'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', 'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
      'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe', '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser',
      '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    ];
    for (const c of candidates) if (existsSync(c)) return c;
  }
  return null;
}

const browserPath = findBrowser();
if (!browserPath) {
  console.error('no browser: run `build oracles` to fetch the pinned chrome-headless-shell, or set DOTNETGE_CHROME to a Chromium executable');
  process.exit(2);
}

const types = {
  '.html': 'text/html', '.mjs': 'text/javascript', '.js': 'text/javascript', '.json': 'application/json', '.wasm': 'application/wasm',
  '.css': 'text/css', '.dat': 'application/octet-stream', '.dll': 'application/octet-stream', '.pdb': 'application/octet-stream',
};

/** The canvas as the page lays it out, in CSS pixels (driver.html). */
const canvasWidth = 640;
const canvasHeight = 360;

let finished;
const done = new Promise((r) => { finished = r; });

function serveFile(response, dir, relative) {
  const file = normalize(join(dir, decodeURIComponent(relative)));
  if (!file.startsWith(dir + sep) || !existsSync(file)) return false;
  response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' }).end(readFileSync(file));
  return true;
}

const server = createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1');
  if (request.method !== 'GET' && request.method !== 'HEAD') { response.writeHead(405).end(); return; }
  if (url.pathname.startsWith('/driver/') && serveFile(response, here, url.pathname.slice('/driver/'.length))) return;
  const relative = url.pathname === '/' ? 'driver/driver.html' : url.pathname.slice(1);
  if (relative === 'driver/driver.html') { response.writeHead(200, { 'content-type': 'text/html' }).end(readFileSync(join(here, 'driver.html'))); return; }
  if (!serveFile(response, resolve(root), relative)) response.writeHead(404).end('not found');
});

await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'stress-3d-browser-'));
// No --disable-gpu: WebGPU needs the GPU process, and on a machine with no GPU (CI) SwiftShader, Chromium's software Vulkan, is the adapter (ADR 0027).
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions',
  '--enable-unsafe-webgpu', '--enable-features=Vulkan', '--use-angle=swiftshader', '--use-webgpu-adapter=swiftshader', '--ignore-gpu-blocklist',
  '--remote-debugging-port=0',
  '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
  `--user-data-dir=${profile}`, '--window-size=1280,720', 'about:blank',
], { stdio: ['ignore', 'ignore', 'pipe'] });
const devtoolsUrl = new Promise((r) => {
  let seen = '';
  browser.stderr.on('data', (chunk) => {
    seen += chunk.toString('utf8');
    const match = /DevTools listening on (ws:\/\/\S+)/.exec(seen);
    if (match) r(match[1]);
  });
});
let closing = false;
browser.on('exit', (code) => { if (!closing && code !== 0) console.error(`browser exited with code ${code}`); finished(); });

// ---- DevTools ------------------------------------------------------------------------------------------------------------------------------------------------------

/** The messages the browser's console and the page's exceptions put out; the last Case reads them. */
const consoleErrors = [];
const consoleLines = [];

async function connectDevTools(url) {
  const socket = new WebSocket(url);
  await new Promise((open, fail) => { socket.onopen = open; socket.onerror = () => fail(new Error('DevTools connection failed')); });
  let next = 0;
  const waiting = new Map();
  const listeners = [];
  socket.onmessage = (event) => {
    const message = JSON.parse(event.data);
    if (message.id !== undefined) {
      const entry = waiting.get(message.id);
      if (!entry) return;
      waiting.delete(message.id);
      if (message.error) entry.reject(new Error(`${message.error.message} (${entry.method})`)); else entry.resolve(message.result);
    } else {
      for (const listener of listeners) listener(message);
    }
  };
  const send = (method, params = {}, sessionId) => new Promise((resolveSend, rejectSend) => {
    const id = ++next;
    waiting.set(id, { resolve: resolveSend, reject: rejectSend, method });
    socket.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
  });
  return { send, on: (listener) => listeners.push(listener), close: () => socket.close() };
}

/** The first few of a long list of messages, each cut short: a browser that complains once per Frame must not bury the Case's own message. */
const brief = (lines) => lines.slice(0, 3).map((l) => (l.length > 300 ? l.slice(0, 300) + '...' : l)).join(' | ') + (lines.length > 3 ? ` (and ${lines.length - 3} more)` : '');

const describeArgs = (args) => (args ?? []).map((a) => a.value ?? a.description ?? a.type).join(' ');

/** Listens for console output and exceptions on a target (the page, and the Worker Host's worker when the Game runs in one). */
async function watch(cdp, sessionId) {
  await cdp.send('Runtime.enable', {}, sessionId).catch(() => {});
  await cdp.send('Log.enable', {}, sessionId).catch(() => {});
  await cdp.send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: false, flatten: true }, sessionId).catch(() => {});
}

// ---- The Cases -----------------------------------------------------------------------------------------------------------------------------------------------------

const results = [];
let failed = 0;
const emit = (value) => process.stdout.write(JSON.stringify(value) + '\n');

async function run(name, fn) {
  const start = performance.now();
  try {
    await fn();
    results.push(name);
    emit({ event: 'case', name: `Stress3D.Launcher.Browser.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
    return true;
  } catch (error) {
    failed++;
    emit({ event: 'case', name: `Stress3D.Launcher.Browser.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.message ?? error) });
    return false;
  }
}

const timeoutAfter = Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 900000);
const timeout = setTimeout(() => { console.error('timed out waiting for the page'); emit({ event: 'error', message: 'timed out waiting for the page' }); failed++; finished(); }, timeoutAfter);

const TOTAL = 7;
emit({ event: 'run-start', registered: TOTAL });

let cdp;
let page;
try {
  cdp = await connectDevTools(await Promise.race([devtoolsUrl, new Promise((_, no) => setTimeout(() => no(new Error('the browser did not offer a DevTools port')), 30000))]));
  const target = `http://127.0.0.1:${port}/?placement=${placement}`;
  const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await cdp.send('Target.attachToTarget', { targetId, flatten: true });
  page = sessionId;
  cdp.on((message) => {
    if (message.method === 'Runtime.consoleAPICalled') {
      const text = describeArgs(message.params.args);
      consoleLines.push(`${message.params.type}: ${text}`);
      if (message.params.type === 'error') consoleErrors.push(text);
    } else if (message.method === 'Runtime.exceptionThrown') {
      consoleErrors.push('exception: ' + (message.params.exceptionDetails.exception?.description ?? message.params.exceptionDetails.text));
    } else if (message.method === 'Log.entryAdded') {
      const entry = message.params.entry;
      consoleLines.push(`${entry.level}: ${entry.text} ${entry.url ?? ''}`);
      // The boot module asks for each optional browser package's worker extension with a HEAD request and takes a 404 as "this Launcher does not link it" (dotnetge-boot.mjs). This Launcher plays no sound,
      // so it has no WebAudio package, and the browser's note of that answer is not an error of the run.
      const probe = entry.source === 'network' && /\/dotnetge-audio\/worker-extension\.mjs$/.test(entry.url ?? '');
      if (entry.level === 'error' && !probe) consoleErrors.push(`${entry.source}: ${entry.text}${entry.url ? ` (${entry.url})` : ''}`);
    } else if (message.method === 'Target.attachedToTarget') {
      void watch(cdp, message.params.sessionId);
    }
  });
  await watch(cdp, page);
  await cdp.send('Page.enable', {}, page);
  await cdp.send('Page.navigate', { url: target }, page);
} catch (error) {
  failed++;
  emit({ event: 'error', message: String(error?.stack ?? error) });
  finished();
}

const evaluate = async (expression) => {
  const { result, exceptionDetails } = await cdp.send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }, page);
  if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
  return result.value;
};

const pause = (ms) => new Promise((r) => setTimeout(r, ms));

const until = async (what, read, accept, ms = 240000) => {
  const start = performance.now();
  let last;
  while (performance.now() - start < ms) {
    last = await read();
    if (accept(last)) return last;
    await pause(50);
  }
  throw new Error(`timed out waiting for ${what}; the last value was ${JSON.stringify(last)}${consoleErrors.length ? `; console errors: ${brief(consoleErrors)}` : ''}`);
};

const titleFacts = /^stress-3d:frame:(\d+):tick:(\d+);bb=(\d+)x(\d+);scale=([\d.]+);level=(\d+);instances=(\d+);characters=(\d+);draws=(\d+);drawn=(\d+);ms=([\d.]+);broken=(\d);bc=(\d);replay=(\d+)\/(\d+)\/(\w+);errors=(\d+)$/;

/** What the Game says about itself in the window title (Program.Facts), or null before its first report. */
const readTitle = async () => {
  const title = await evaluate('document.title');
  const m = titleFacts.exec(title ?? '');
  if (!m) return null;
  const n = m.slice(1).map(Number);
  return {
    title, frame: n[0], tick: n[1], width: n[2], height: n[3], scale: n[4], level: n[5], instances: n[6], characters: n[7], draws: n[8], drawn: n[9], ms: n[10], broken: n[11] === 1,
    blockTextures: n[12] === 1, replayFrames: n[13], replayCheckpoints: n[14], replay: m[16], errors: n[16],
  };
};

const untilTitle = (what, accept, ms) => until(what, readTitle, (t) => t !== null && accept(t), ms);

/** The canvas as the compositor presented it: a screenshot of the canvas's rectangle. */
async function captureCanvas() {
  const { data } = await cdp.send('Page.captureScreenshot', { format: 'png', clip: { x: 0, y: 0, width: canvasWidth, height: canvasHeight, scale: 1 }, captureBeyondViewport: false }, page);
  return Buffer.from(data, 'base64');
}

function saveCapture(bytes, name) {
  const directory = join(repo, 'artifacts', 'browser');
  mkdirSync(directory, { recursive: true });
  const file = join(directory, `stress-3d-${placement}-${name}.png`);
  writeFileSync(file, bytes);
  return file;
}

const key = (type, k) => cdp.send('Input.dispatchKeyEvent', { type, key: k.key, code: k.code, windowsVirtualKeyCode: k.vk, nativeVirtualKeyCode: k.vk }, page);
const scaleUp = { key: 'ArrowUp', code: 'ArrowUp', vk: 38 };

/** One tap of a key, as a player's: down, held for a moment, up. */
async function tap(k, holdMs = 80) {
  await key('keyDown', k);
  await pause(holdMs);
  await key('keyUp', k);
}

/** The pixel of a decoded screenshot. */
const pixel = (image, x, y) => { const at = ((y * image.width) + x) * 4; return [image.data[at], image.data[at + 1], image.data[at + 2]]; };

/** How different two pixels are: the largest difference of a channel. */
const apart = (a, b) => Math.max(Math.abs(a[0] - b[0]), Math.abs(a[1] - b[1]), Math.abs(a[2] - b[2]));

/** The share of the pixels of a rectangle of the screenshot that are not within 12 of `reference`, and how many distinct colours it holds. */
function describeRegion(image, x0, y0, x1, y1, reference) {
  let different = 0;
  let total = 0;
  let bright = 0;
  const colours = new Set();
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      const p = pixel(image, x, y);
      total++;
      if (apart(p, reference) > 12) different++;
      if (Math.max(p[0], p[1], p[2]) > 200) bright++;
      colours.add((p[0] << 16) | (p[1] << 8) | p[2]);
    }
  }
  return { different: different / total, colours: colours.size, bright };
}

let booted = false;
let last = null;
let adapter = 'unknown';
if (page) {
  await run('The_published_Launcher_boots_the_Game_in_the_requested_placement', async () => {
    await until('the page to boot the Launcher', () => evaluate("typeof __stress3d === 'undefined' ? { booted: false, error: null } : { booted: __stress3d.state.booted, error: __stress3d.state.bootError }"), (s) => s.booted || s.error !== null, 600000);
    const state = await evaluate('({ booted: __stress3d.state.booted, error: __stress3d.state.bootError, placement: __stress3d.placement() })');
    if (!state.booted) throw new Error(`the Launcher did not boot: ${state.error}`);
    if (state.placement !== placement) throw new Error(`the Game ran in the ${state.placement} placement, expected ${placement}`);
    booted = true;
    adapter = await evaluate("navigator.gpu.requestAdapter().then((a) => a ? (a.info?.description || a.info?.device || a.info?.architecture || a.info?.vendor || 'a WebGPU adapter') : 'none').catch(() => 'unknown')");
  });

  if (booted) {
    await run('The_Game_draws_its_world_and_its_counter_to_the_canvas_every_Frame', async () => {
      const first = await untilTitle('the first report of the Game', (t) => t.width > 0, 600000);
      const later = await untilTitle('some more Frames', (t) => t.frame >= first.frame + 60, 600000);
      last = later;
      if (later.width !== canvasWidth || later.height !== canvasHeight) throw new Error(`the backbuffer is ${later.width}x${later.height}, expected ${canvasWidth}x${canvasHeight}`);
      if (later.scale !== 1) throw new Error(`the display scale is ${later.scale}, expected 1`);
      if (later.drawn < 10) throw new Error(`the Screen drew ${later.drawn} Frames: ${later.title}`);
      if (later.level !== 0 || later.instances < 500 || later.characters !== 8) throw new Error(`level ${later.level} drew ${later.instances} instances and ${later.characters} characters, expected the first level's 500 and 8: ${later.title}`);
      if (later.draws < 20) throw new Error(`the Renderers made ${later.draws} draw calls: the lit pass, the shadow pass and the crowd should make more`);
      if (later.errors !== 0) throw new Error(`the Backend heard ${later.errors} error(s) from the browser`);
    });

    await run('A_presented_canvas_frame_shows_the_world_and_the_counter', async () => {
      const bytes = await captureCanvas();
      const file = saveCapture(bytes, 'frame');
      const image = decodePng(bytes);
      if (image.width !== canvasWidth || image.height !== canvasHeight) throw new Error(`the screenshot is ${image.width}x${image.height}`);
      // The sky fills the top right corner of the picture (the camera looks across the arena at the horizon); below it the arena's ground, its props and its crowd.
      const sky = pixel(image, canvasWidth - 20, 12);
      const world = describeRegion(image, 0, Math.floor(canvasHeight * 0.45), canvasWidth, canvasHeight, sky);
      if (world.different < 0.8 || world.colours < 30) throw new Error(`the lower picture is ${Math.round(world.different * 100)}% unlike the sky in ${world.colours} colours: the world is not drawn (${file})`);
      // The counter is a dark panel in the top left corner holding light, unsmoothed pixel text: it is not the sky's colour, it has at least the panel's and the text's colour, and the text puts bright pixels on it.
      const counter = describeRegion(image, 8, 8, 150, 60, sky);
      if (counter.different < 0.5 || counter.colours < 2 || counter.bright < 40) throw new Error(`the counter's corner is ${Math.round(counter.different * 100)}% unlike the sky in ${counter.colours} colours with ${counter.bright} bright pixels: the counter is not drawn (${file})`);
    });

    await run('The_Game_runs_its_rules_and_its_tick_advances', async () => {
      const first = await readTitle();
      const later = await untilTitle('the tick to run', (t) => t.frame >= first.frame + 60 && t.tick > first.tick + 20, 600000);
      if (!(later.tick > 20)) throw new Error(`the Game's tick did not advance: ${later.title}`);
    });

    await run('The_published_build_replays_the_committed_Recording_with_matching_World_hash_checkpoints', async () => {
      const t = await readTitle();
      if (t.replay !== 'ok') throw new Error(`the replay of the embedded Recording did not match: ${t.replayCheckpoints} of ${t.replayFrames} checkpoints, ${t.replay}`);
      if (t.replayFrames < 100 || t.replayCheckpoints !== t.replayFrames) throw new Error(`the replay verified ${t.replayCheckpoints} checkpoints of ${t.replayFrames} Frames`);
    });

    await run('A_key_steps_the_scale_up_and_the_counter_follows', async () => {
      await evaluate("document.getElementById('game').focus()");
      const before = await readTitle();
      await tap(scaleUp);
      const t = await untilTitle('the Game to step up a level', (s) => s.level === before.level + 1 && s.drawn > before.drawn, 600000);
      if (t.instances <= before.instances) throw new Error(`level ${t.level} drew ${t.instances} instances, no more than level ${before.level}'s ${before.instances}: ${t.title}`);
      if (t.errors !== 0) throw new Error(`the Backend heard ${t.errors} error(s) from the browser`);
      last = t;
      saveCapture(await captureCanvas(), 'stepped');
    });

    await run('The_run_put_no_console_error_out', async () => {
      if (consoleErrors.length > 0) throw new Error(`${consoleErrors.length} console error(s): ${brief(consoleErrors)}`);
    });
  }

  const memory = booted ? await evaluate('__stress3d.linearMemoryBytes()').catch(() => 0) : 0;
  emit({ event: 'browser-run', placement, adapter, linearMemoryBytes: memory, title: booted ? await evaluate('document.title').catch(() => '') : '', frameMs: last?.ms ?? 0, blockTextures: last?.blockTextures ?? false });
  if (failed > 0) for (const line of consoleLines.slice(-30)) process.stderr.write(`[console] ${line}\n`);
  await evaluate('__stress3d.state.shim?.stop?.()').catch(() => {});
}

emit({ event: 'run-end', total: TOTAL, passed: results.length, failed, skipped: 0, ok: failed === 0 && results.length === TOTAL });
clearTimeout(timeout);
finished();
await done;

closing = true;
try { cdp?.close(); } catch { /* the browser is going away */ }
if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(browser.pid), '/T', '/F'], { stdio: 'ignore' });
else browser.kill('SIGKILL');
server.close();
await new Promise((r) => setTimeout(r, 300));
try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* the profile is a temp dir */ }
process.exit(failed === 0 && results.length === TOTAL ? 0 : 1);
