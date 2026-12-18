// Runs the published browser Launcher of the 2D stress demo in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) the way a player's browser would meet it, and checks what a player would see
// (ADR 0006, ADR 0021, ADR 0045; showcase-demos/13): the Game draws its swarm, its Particles and its on-screen counter to the page's canvas, and the counter climbs the ladder as the Game runs.
// Usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread]
// This process is a plain static host for <publish-dir>/wwwroot (no cross-origin isolation headers, no server logic: ADR 0006 needs none) and, under /driver/, the page of this directory; it drives the page
// over the DevTools protocol (screenshots of the canvas) and prints the Case events as NDJSON: run-start, one case event each, a browser-run event with the measurements the lane
// checks against its budget, and run-end. It exits 0 when every Case passed. The screenshots are kept in artifacts/browser, for a person to look at.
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
const profile = mkdtempSync(join(tmpdir(), 'stress-2d-browser-'));
// No --disable-gpu: WebGPU needs the GPU process, and on a machine with no GPU (CI) SwiftShader, Chromium's software Vulkan, is the adapter (ADR 0027). The autoplay policy is set explicitly so the page's
// AudioContext stays suspended until a real click whatever the browser's default is.
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--autoplay-policy=document-user-activation-required',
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
    emit({ event: 'case', name: `Stress2D.Launcher.Browser.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
    return true;
  } catch (error) {
    failed++;
    emit({ event: 'case', name: `Stress2D.Launcher.Browser.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.message ?? error) });
    return false;
  }
}

const timeoutAfter = Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 600000);
const timeout = setTimeout(() => { console.error('timed out waiting for the page'); emit({ event: 'error', message: 'timed out waiting for the page' }); failed++; finished(); }, timeoutAfter);

const TOTAL = 6;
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
      const where = entry.url ? ` (${entry.url})` : '';
      consoleLines.push(`${entry.level}: ${entry.text}${where}`);
      // The boot module asks the host whether the application carries the optional WebAudio module (a HEAD request) and a silent demo carries none, so the host answers 404 and the browser logs it:
      // that probe is the only network error this page may have, and any other one is a failure.
      const optionalProbe = entry.url?.endsWith('/dotnetge-audio/worker-extension.mjs') === true && entry.text.includes('404');
      if (entry.level === 'error' && !optionalProbe) consoleErrors.push(`${entry.source}: ${entry.text}${where}`);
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

const until = async (what, read, accept, ms = 120000) => {
  const start = performance.now();
  let last;
  while (performance.now() - start < ms) {
    last = await read();
    if (accept(last)) return last;
    await pause(50);
  }
  throw new Error(`timed out waiting for ${what}; the last value was ${JSON.stringify(last)}${consoleErrors.length ? `; console errors: ${brief(consoleErrors)}` : ''}`);
};

const titleFacts = /^stress-2d:frame:(\d+);step=(\d+)\/(\d+);load=(\d+)\/(\d+)\/(\d+);bb=(\d+)x(\d+);scale=([\d.]+);draw=(\d+)\/(\d+)\/(\d+);ms=([\d.]+);over=(\d);done=(\d);errors=(\d+)$/;

/** What the Game says about itself in the window title (Program.Facts), or null before its first report. */
const readTitle = async () => {
  const title = await evaluate('document.title');
  const m = titleFacts.exec(title ?? '');
  if (!m) return null;
  const n = m.slice(1).map(Number);
  return {
    title, frame: n[0], step: n[1], steps: n[2], sprites: n[3], particles: n[4], bodies: n[5], width: n[6], height: n[7], scale: n[8],
    drawnSprites: n[9], drawnParticles: n[10], glyphs: n[11], ms: n[12], over: n[13], done: n[14], errors: n[15],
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
  const file = join(directory, `stress-2d-${placement}-${name}.png`);
  writeFileSync(file, bytes);
  return file;
}

const near = (a, b, tolerance) => Math.abs(a - b) <= tolerance;

/** The pixel of a decoded screenshot. */
const pixel = (image, x, y) => { const at = ((y * image.width) + x) * 4; return [image.data[at], image.data[at + 1], image.data[at + 2]]; };

/** The colour the Presenter clears the canvas to: the sky, linear (0.02, 0.02, 0.06) written to a surface that does not encode, so given encoded: about (39, 39, 69). */
const sky = [39, 39, 69];
const isSky = (p) => near(p[0], sky[0], 12) && near(p[1], sky[1], 12) && near(p[2], sky[2], 14);

/** The share of the pixels of a rectangle of the screenshot that are not sky, how many distinct colours it holds and how many pixels are near white (the counter's ink). */
function describeRegion(image, x0, y0, x1, y1) {
  let notSky = 0;
  let total = 0;
  let ink = 0;
  const colours = new Set();
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      const p = pixel(image, x, y);
      total++;
      if (!isSky(p)) notSky++;
      if (p[0] > 170 && p[1] > 170 && p[2] > 150) ink++;
      colours.add((p[0] << 16) | (p[1] << 8) | p[2]);
    }
  }
  return { notSky: notSky / total, colours: colours.size, ink };
}

let booted = false;
let last = null;
if (page) {
  await run('The_published_Launcher_boots_the_Game_in_the_requested_placement', async () => {
    await until('the page to boot the Launcher', () => evaluate("typeof __stress2d === 'undefined' ? { booted: false, error: null } : { booted: __stress2d.state.booted, error: __stress2d.state.bootError }"), (s) => s.booted || s.error !== null, 240000);
    const state = await evaluate('({ booted: __stress2d.state.booted, error: __stress2d.state.bootError, placement: __stress2d.placement() })');
    if (!state.booted) throw new Error(`the Launcher did not boot: ${state.error}`);
    if (state.placement !== placement) throw new Error(`the Game ran in the ${state.placement} placement, expected ${placement}`);
    booted = true;
  });

  if (booted) {
    await run('The_Game_draws_its_swarm_its_Particles_and_its_counter_to_the_canvas_every_Frame', async () => {
      const first = await untilTitle('the first report of the Game', (t) => t.width > 0, 240000);
      const later = await untilTitle('ninety more Frames', (t) => t.frame >= first.frame + 90);
      if (later.width !== canvasWidth || later.height !== canvasHeight) throw new Error(`the backbuffer is ${later.width}x${later.height}, expected ${canvasWidth}x${canvasHeight}`);
      if (later.scale !== 1) throw new Error(`the display scale is ${later.scale}, expected 1`);
      if (later.drawnSprites < 1000) throw new Error(`the picture holds ${later.drawnSprites} sprites: the first step's swarm alone is 2,000`);
      if (later.drawnParticles < 1) throw new Error(`the Particles drew ${later.drawnParticles} times: the first step runs an Emitter`);
      if (later.glyphs < 60) throw new Error(`the counter drew ${later.glyphs} glyphs: its four lines are longer than that`);
      if (later.errors !== 0) throw new Error(`the Backend heard ${later.errors} error(s) from the browser`);
      last = later;
    });

    await run('A_presented_canvas_frame_shows_the_sky_the_swarm_and_the_counter', async () => {
      // The picture is 18 world units tall on a 360 pixel canvas, 20 pixels to a unit; the counter's backing is the top left, the swarm fills the arena.
      const bytes = await captureCanvas();
      const file = saveCapture(bytes, 'frame');
      const image = decodePng(bytes);
      if (image.width !== canvasWidth || image.height !== canvasHeight) throw new Error(`the screenshot is ${image.width}x${image.height}`);
      const arena = describeRegion(image, 380, 40, canvasWidth, canvasHeight);
      if (arena.notSky < 0.04 || arena.notSky > 0.95 || arena.colours < 4) throw new Error(`the arena is ${Math.round(arena.notSky * 100)}% drawn in ${arena.colours} colours: the swarm is not drawn (${file})`);
      const counter = describeRegion(image, 8, 4, 372, 56);
      if (counter.ink < 80 || counter.colours < 3) throw new Error(`the counter's strip holds ${counter.ink} pixels of text in ${counter.colours} colours: the counter is not drawn (${file})`);
      const all = describeRegion(image, 0, 0, canvasWidth, canvasHeight);
      if (all.notSky < 0.05) throw new Error(`${Math.round(all.notSky * 100)}% of the picture is not sky (${file})`);
    });

    await run('The_counter_climbs_the_ladder_as_the_Game_runs', async () => {
      // A step lasts six seconds of the Game's clock; the Game catches up after a slow Frame, so even a software renderer's slow Frames get there.
      const first = await readTitle();
      const later = await untilTitle('the ladder to climb a step', (t) => t.step > first.step && t.sprites > first.sprites, 180000);
      if (later.sprites <= first.sprites || later.particles < first.particles) throw new Error(`the load did not climb: ${first.title} then ${later.title}`);
      last = later;
    });

    await run('The_frame_time_is_reported_against_the_budget', async () => {
      const t = await untilTitle('the frame time', (s) => s.ms > 0, 60000);
      if (t.over !== 0 && t.over !== 1) throw new Error(`the frame is neither over nor under the budget: ${t.title}`);
      last = t;
    });

    await run('The_run_put_no_console_error_out', async () => {
      if (consoleErrors.length > 0) throw new Error(`${consoleErrors.length} console error(s): ${brief(consoleErrors)}`);
    });
  }

  const memory = booted ? await evaluate('__stress2d.linearMemoryBytes()').catch(() => 0) : 0;
  emit({ event: 'browser-run', placement, linearMemoryBytes: memory, title: booted ? await evaluate('document.title').catch(() => '') : '', frameMs: last?.ms ?? 0, step: last?.step ?? 0, sprites: last?.sprites ?? 0 });
  if (failed > 0) for (const line of consoleLines.slice(-30)) process.stderr.write(`[console] ${line}\n`);
  await evaluate('__stress2d.state.shim?.stop?.()').catch(() => {});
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
