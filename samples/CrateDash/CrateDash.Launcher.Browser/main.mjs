// Runs the published browser Launcher of Crate Dash in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) the way a player's browser would meet it, and checks what a player would see
// and hear (ADR 0006, ADR 0021, ADR 0025, ADR 0029; engine-v1-build/59): the Game draws its world, its HUD and its sparks to the page's canvas, a click on the HUD's button restarts the round, the page's
// Audio Lock holds the cues until a click and the jump and collect cues are then heard, and the Launcher has replayed its embedded Recording with every World-hash checkpoint matching.
// Usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread]
// This process is a plain static host for <publish-dir>/wwwroot (no cross-origin isolation headers, no server logic: ADR 0006 needs none) and, under /driver/, the page of this directory; it drives the page
// over the DevTools protocol (screenshots of the canvas, a real click, real keys) and prints the Case events as NDJSON: run-start, one case event each, a browser-run event with the measurements the lane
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
const profile = mkdtempSync(join(tmpdir(), 'crate-dash-browser-'));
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
    emit({ event: 'case', name: `CrateDash.Launcher.Browser.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
    return true;
  } catch (error) {
    failed++;
    emit({ event: 'case', name: `CrateDash.Launcher.Browser.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.message ?? error) });
    return false;
  }
}

const timeoutAfter = Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 600000);
const timeout = setTimeout(() => { console.error('timed out waiting for the page'); emit({ event: 'error', message: 'timed out waiting for the page' }); failed++; finished(); }, timeoutAfter);

const TOTAL = 10;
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
      consoleLines.push(`${entry.level}: ${entry.text}`);
      if (entry.level === 'error') consoleErrors.push(`${entry.source}: ${entry.text}`);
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

const titleFacts = /^crate-dash:frame:(\d+):tick:(\d+);bb=(\d+)x(\d+);scale=([\d.]+);draw=(\d+)\/(\d+)\/(\d+);bursts=(\d+);sparks=(\d+);hero=(\d+)\/(\d+)\/(\d+)\/(\d+);cues=(\d+)\/(\d+)\/(\d+);replay=(\d+)\/(\d+)\/(\w+);errors=(\d+)$/;

/** What the Game says about itself in the window title (Program.Facts), or null before its first report. */
const readTitle = async () => {
  const title = await evaluate('document.title');
  const m = titleFacts.exec(title ?? '');
  if (!m) return null;
  const n = m.slice(1).map(Number);
  return {
    title, frame: n[0], tick: n[1], width: n[2], height: n[3], scale: n[4], sprites: n[5], sparkDraws: n[6], gui: n[7], bursts: n[8], sparkFrames: n[9],
    collected: n[10], jumps: n[11], restarts: n[12], over: n[13], collectCues: n[14], jumpCues: n[15], endCues: n[16],
    replayFrames: n[17], replayCheckpoints: n[18], replay: m[20], errors: n[20],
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
  const file = join(directory, `crate-dash-${placement}-${name}.png`);
  writeFileSync(file, bytes);
  return file;
}

/** A real click: DevTools input is delivered as the user's, so the page gains the user activation an AudioContext waits for. */
async function click(x, y) {
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
    await cdp.send('Input.dispatchMouseEvent', { type, x, y, button: 'left', buttons: type === 'mousePressed' ? 1 : 0, clickCount: 1 }, page);
  }
}

const keys = { left: { key: 'a', code: 'KeyA', vk: 65 }, right: { key: 'd', code: 'KeyD', vk: 68 }, jump: { key: ' ', code: 'Space', vk: 32 } };
const key = (type, k) => cdp.send('Input.dispatchKeyEvent', { type, key: k.key, code: k.code, windowsVirtualKeyCode: k.vk, nativeVirtualKeyCode: k.vk }, page);

/** One tap of a key, as a player's: down, held for a moment, up. */
async function tap(k, holdMs = 60) {
  await key('keyDown', k);
  await pause(holdMs);
  await key('keyUp', k);
}

const near = (a, b, tolerance) => Math.abs(a - b) <= tolerance;

/** The pixel of a decoded screenshot. */
const pixel = (image, x, y) => { const at = ((y * image.width) + x) * 4; return [image.data[at], image.data[at + 1], image.data[at + 2]]; };

/** The colour the Presenter clears the canvas to: the sky, (63, 124, 188). */
const sky = [63, 124, 188];
const isSky = (p) => near(p[0], sky[0], 10) && near(p[1], sky[1], 10) && near(p[2], sky[2], 10);

/** The share of the pixels of a rectangle of the screenshot that are not sky, and how many distinct colours it holds. */
function describeRegion(image, x0, y0, x1, y1) {
  let notSky = 0;
  let total = 0;
  const colours = new Set();
  for (let y = y0; y < y1; y++) {
    for (let x = x0; x < x1; x++) {
      const p = pixel(image, x, y);
      total++;
      if (!isSky(p)) notSky++;
      colours.add((p[0] << 16) | (p[1] << 8) | p[2]);
    }
  }
  return { notSky: notSky / total, colours: colours.size };
}

let booted = false;
let loudest = { peak: 0, rms: 0 };
if (page) {
  await run('The_published_Launcher_boots_the_Game_in_the_requested_placement', async () => {
    await until('the page to boot the Launcher', () => evaluate("typeof __crateDash === 'undefined' ? { booted: false, error: null } : { booted: __crateDash.state.booted, error: __crateDash.state.bootError }"), (s) => s.booted || s.error !== null, 240000);
    const state = await evaluate('({ booted: __crateDash.state.booted, error: __crateDash.state.bootError, placement: __crateDash.placement() })');
    if (!state.booted) throw new Error(`the Launcher did not boot: ${state.error}`);
    if (state.placement !== placement) throw new Error(`the Game ran in the ${state.placement} placement, expected ${placement}`);
    booted = true;
  });

  if (booted) {
    await run('The_Game_draws_its_world_and_its_HUD_to_the_canvas_every_Frame', async () => {
      const first = await untilTitle('the first report of the Game', (t) => t.width > 0, 240000);
      const later = await untilTitle('ninety more Frames', (t) => t.frame >= first.frame + 90);
      if (later.width !== canvasWidth || later.height !== canvasHeight) throw new Error(`the backbuffer is ${later.width}x${later.height}, expected ${canvasWidth}x${canvasHeight}`);
      if (later.scale !== 1) throw new Error(`the display scale is ${later.scale}, expected 1`);
      if (later.sprites < 20) throw new Error(`the picture holds ${later.sprites} sprites: the arena's walls, the Hero and the crates should make more`);
      if (later.gui < 1) throw new Error(`the HUD drew ${later.gui} commands`);
      if (later.errors !== 0) throw new Error(`the Backend heard ${later.errors} error(s) from the browser`);
    });

    await run('A_presented_canvas_frame_shows_the_sky_the_walls_the_Hero_and_the_HUD', async () => {
      // The Hero has not been asked to move: it stands on the ground at the middle of the arena. The picture is 14 world units tall, so a unit is 360/14 pixels; the camera is centred on x 0 and y 6.
      const bytes = await captureCanvas();
      const file = saveCapture(bytes, 'frame');
      const image = decodePng(bytes);
      if (image.width !== canvasWidth || image.height !== canvasHeight) throw new Error(`the screenshot is ${image.width}x${image.height}`);
      const corner = pixel(image, canvasWidth - 20, 12);
      if (!isSky(corner)) throw new Error(`the top right corner is (${corner.join(', ')}), not the sky (${sky.join(', ')}) (${file})`);
      const ground = describeRegion(image, 30, canvasHeight - 18, canvasWidth - 30, canvasHeight - 6);
      if (ground.notSky < 0.9 || ground.colours < 3) throw new Error(`the ground strip is ${Math.round(ground.notSky * 100)}% walls in ${ground.colours} colours: the bricks are not drawn (${file})`);
      const hero = describeRegion(image, 304, 300, 336, 336);
      if (hero.notSky < 0.25 || hero.colours < 3) throw new Error(`the Hero's place is ${Math.round(hero.notSky * 100)}% drawn in ${hero.colours} colours (${file})`);
      const hud = describeRegion(image, 8, 6, 100, 36);
      if (hud.notSky < 0.5 || hud.colours < 2) throw new Error(`the HUD's strip is ${Math.round(hud.notSky * 100)}% drawn in ${hud.colours} colours: the restart button is not there (${file})`);
      const all = describeRegion(image, 0, 0, canvasWidth, canvasHeight);
      if (all.notSky < 0.1 || all.notSky > 0.6) throw new Error(`${Math.round(all.notSky * 100)}% of the picture is not sky (${file})`);
    });

    await run('The_Game_runs_its_rules_and_the_Hero_clock_advances', async () => {
      const first = await readTitle();
      const later = await untilTitle('the round clock to run', (t) => t.frame >= first.frame + 90 && t.tick > first.tick + 30, 120000);
      if (!(later.tick > 30)) throw new Error(`the Hero's round clock did not advance: ${later.title}`);
    });

    await run('The_published_build_replays_the_committed_Recording_with_matching_World_hash_checkpoints', async () => {
      const t = await readTitle();
      if (t.replay !== 'ok') throw new Error(`the replay of the embedded Recording did not match: ${t.replayCheckpoints} of ${t.replayFrames} checkpoints, ${t.replay}`);
      if (t.replayFrames < 450 || t.replayCheckpoints !== t.replayFrames) throw new Error(`the replay verified ${t.replayCheckpoints} checkpoints of ${t.replayFrames} Frames`);
    });

    await run('The_Audio_Lock_holds_the_cues_until_a_click', async () => {
      const before = await evaluate('__crateDash.probe()');
      if (before === null) throw new Error('the page has no audio engine: the Launcher did not get its audio module');
      if (!before.locked || before.peak !== 0) throw new Error(`the Audio Lock should hold the output until a click: ${JSON.stringify(before)}`);
      const t = await readTitle();
      if (t.restarts !== 0) throw new Error(`the round was restarted before anyone clicked: ${t.title}`);
    });

    await run('A_click_on_the_HUDs_restart_button_restarts_the_round_and_lifts_the_Audio_Lock', async () => {
      // The button is at the HUD's top left (the Recording's bot clicks it at 50, 20); a real click, so the page gains the user activation the audio waits for.
      await evaluate('__crateDash.takeHeard()');
      await click(50, 20);
      const t = await untilTitle('the restart to reach the Game', (s) => s.restarts >= 1, 30000);
      if (t.over !== 0) throw new Error(`the round is over after a restart: ${t.title}`);
      const running = await until('the audio output to run', () => evaluate('__crateDash.probe()'), (p) => p !== null && p.state === 'running' && !p.locked, 60000);
      if (running.state !== 'running') throw new Error(`the audio output is ${running.state}`);
    });

    await run('A_jump_is_heard_through_the_page_audio_output', async () => {
      await evaluate('__crateDash.takeHeard()');
      const before = await readTitle();
      await click(canvasWidth / 2, canvasHeight / 2);
      await tap(keys.jump, 80);
      const t = await untilTitle('the Hero to jump', (s) => s.jumps > before.jumps && s.jumpCues > before.jumpCues, 30000);
      const heard = await until('the jump cue to reach the output', () => evaluate('__crateDash.takeHeard()'), (h) => h.peak > 0.02, 30000).catch(() => null);
      if (heard === null) throw new Error(`the jump cue played (${t.jumpCues} time(s)) but no sample above silence reached the output: ${JSON.stringify(await evaluate('__crateDash.probe()'))}`);
      if (heard.peak > 1) throw new Error(`the output clipped: ${JSON.stringify(heard)}`);
      loudest = heard;
    });

    await run('The_Hero_collects_crates_and_the_sparks_of_the_burst_are_drawn_and_the_cue_heard', async () => {
      // A player's play: run left and right across the arena and jump, until a crate has been caught. Crates fall at seeded positions and lie about for eight seconds.
      await evaluate('__crateDash.takeHeard()');
      const start = performance.now();
      let last = await readTitle();
      let heardCollect = false;
      let direction = 1;
      let turnedAt = 0;
      let taps = 0;
      while (performance.now() - start < 120000) {
        const now = performance.now() - start;
        if (now - turnedAt > 900) {
          await key('keyUp', direction > 0 ? keys.right : keys.left);
          direction = -direction;
          turnedAt = now;
          await key('keyDown', direction > 0 ? keys.right : keys.left);
        }
        if (taps++ % 5 === 0) await tap(keys.jump, 60);
        await pause(100);
        last = await readTitle() ?? last;
        const heard = await evaluate('__crateDash.takeHeard()');
        if (last.collectCues >= 1 && heard.peak > 0.02) heardCollect = true;
        if (last.collected > 0 && last.bursts >= 1 && last.sparkFrames > 0 && heardCollect) break;
      }
      await key('keyUp', direction > 0 ? keys.right : keys.left);
      if (last.collected <= 0) throw new Error(`the Hero collected no crate in the time: ${last.title}`);
      if (last.bursts < 1) throw new Error(`no burst of sparks was set off: ${last.title}`);
      if (last.sparkFrames < 1) throw new Error(`no Frame drew sparks: ${last.title}`);
      if (!heardCollect) throw new Error(`the collect cue (${last.collectCues} played) was not heard at the output: ${last.title}`);
      if (last.errors !== 0) throw new Error(`the Backend heard ${last.errors} error(s) from the browser`);
      saveCapture(await captureCanvas(), 'played');
    });

    await run('The_run_put_no_console_error_out', async () => {
      if (consoleErrors.length > 0) throw new Error(`${consoleErrors.length} console error(s): ${brief(consoleErrors)}`);
    });
  }

  const memory = booted ? await evaluate('__crateDash.linearMemoryBytes()').catch(() => 0) : 0;
  emit({ event: 'browser-run', placement, linearMemoryBytes: memory, title: booted ? await evaluate('document.title').catch(() => '') : '', loudestPeak: loudest.peak });
  if (failed > 0) for (const line of consoleLines.slice(-30)) process.stderr.write(`[console] ${line}\n`);
  await evaluate('__crateDash.state.shim?.stop?.()').catch(() => {});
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
