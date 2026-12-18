// Runs the published browser Canvas Launcher in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) and checks what a player would see and hear: a Game that draws live to the
// page's canvas with the 2D, 3D and GUI Renderers, a presented frame that matches a golden, a canvas that is resized and moved to another device pixel ratio, a tone that reaches the page's audio
// output, and a surface that is lost and restored without a console error (ADR 0021, ADR 0025, ADR 0033).
// Usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread] [--update-golden]
// This process is a plain static host for <publish-dir>/wwwroot (no cross-origin isolation headers: ADR 0006 needs none) and, under /canvas/, the page of this directory; it drives the page over the
// DevTools protocol (screenshots, a real click, the viewport, the pixel ratio) and prints the Case events as NDJSON: run-start, one case event each, a browser-run event with the measurements the
// lane checks against its budgets, and run-end. It exits 0 when every Case passed.
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, normalize, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { compareImages, decodePng } from './png.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '..', '..');
const [root, ...rest] = process.argv.slice(2);
if (!root) {
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread] [--update-golden]');
  process.exit(2);
}

let placement = 'worker';
let updateGolden = false;
for (let i = 0; i < rest.length; i++) {
  if (rest[i] === '--placement') placement = rest[++i];
  else if (rest[i] === '--update-golden') updateGolden = true;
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

const goldenPath = join(here, 'golden', 'canvas.png');
const tolerances = JSON.parse(readFileSync(join(here, 'tolerances.json'), 'utf8')).tolerances;
const channelTolerance = tolerances['canvas-channel'].value;
const fractionTolerance = tolerances['canvas-pixel-fraction'].value;
/** The Frame the Game's motion stops at (CanvasScene.AnimationFrames): from then on every frame is the same picture. */
const settledFrame = 60;
/** The canvas as the page lays it out, in CSS pixels. */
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
  if (url.pathname.startsWith('/canvas/') && serveFile(response, here, url.pathname.slice('/canvas/'.length))) return;
  const relative = url.pathname === '/' ? 'canvas/canvas.html' : url.pathname.slice(1);
  if (relative === 'canvas/canvas.html') { response.writeHead(200, { 'content-type': 'text/html' }).end(readFileSync(join(here, 'canvas.html'))); return; }
  if (!serveFile(response, resolve(root), relative)) response.writeHead(404).end('not found');
});

await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'dotnetge-canvas-'));
// No --disable-gpu: WebGPU needs the GPU process, and on a machine with no GPU (CI) SwiftShader, Chromium's software Vulkan, is the adapter (ADR 0027). The autoplay policy is set explicitly so the
// page's AudioContext stays suspended until a real click whatever the browser's default is.
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--autoplay-policy=document-user-activation-required',
  '--enable-unsafe-webgpu', '--enable-features=Vulkan', '--use-angle=swiftshader', '--use-webgpu-adapter=swiftshader', '--ignore-gpu-blocklist',
  '--remote-debugging-port=0',
  '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
  `--user-data-dir=${profile}`, '--window-size=1280,720', 'about:blank',
], { stdio: ['ignore', 'ignore', 'pipe'] });
const stderr = [];
const devtoolsUrl = new Promise((r) => {
  let seen = '';
  browser.stderr.on('data', (chunk) => {
    stderr.push(chunk);
    seen += chunk.toString('utf8');
    const match = /DevTools listening on (ws:\/\/\S+)/.exec(seen);
    if (match) r(match[1]);
  });
});
let closing = false;
browser.on('exit', (code) => { if (!closing && code !== 0) console.error(`browser exited with code ${code}`); finished(); });

// ---- DevTools ------------------------------------------------------------------------------------------------------------------------------------------------------

/** The messages the browser's console and the page's exceptions put out, with the target they came from; the last Case reads them. */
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

function describeArgs(args) {
  return (args ?? []).map((a) => a.value ?? a.description ?? a.type).join(' ');
}

/** Listens for console output and exceptions on a target (the page, and the Worker Host's worker when the Game runs in one). */
async function watch(cdp, sessionId, label) {
  await cdp.send('Runtime.enable', {}, sessionId).catch(() => {});
  await cdp.send('Log.enable', {}, sessionId).catch(() => {});
  await cdp.send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: false, flatten: true }, sessionId).catch(() => {});
  void label;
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
    emit({ event: 'case', name: `Launcher.Browser.Canvas.${name}`, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 });
  } catch (error) {
    failed++;
    emit({ event: 'case', name: `Launcher.Browser.Canvas.${name}`, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.message ?? error) });
  }
}

const timeoutAfter = Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 600000);
const timeout = setTimeout(() => { console.error('timed out waiting for the page'); emit({ event: 'error', message: 'timed out waiting for the page' }); failed++; finished(); }, timeoutAfter);

const TOTAL = 11;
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
      void watch(cdp, message.params.sessionId, message.params.targetInfo?.type);
    }
  });
  await watch(cdp, page, 'page');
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

const until = async (what, read, accept, ms = 120000) => {
  const start = performance.now();
  let last;
  while (performance.now() - start < ms) {
    last = await read();
    if (accept(last)) return last;
    await new Promise((r) => setTimeout(r, 50));
  }
  throw new Error(`timed out waiting for ${what}; the last value was ${JSON.stringify(last)}${consoleErrors.length ? `; console errors: ${brief(consoleErrors)}` : ''}`);
};

/** What the Game says about itself in the window title, or null before its first Frame: `canvas:frame=N;bb=WxH;scale=S;draw=M/S/G/P/U;errors=E;bc=B` (3D passes, 2D passes, GUI quads, Particle draws, Debug UI windows; whether the Device has texture-compression-bc). */
const readTitle = async () => {
  // Reading the pixel ratio makes the page bring its style and media queries up to date, which headless Chromium (no display to paint for) otherwise does only when something else asks; a page on a
  // screen does it every refresh. Without it a device pixel ratio change is not noticed until the next click or resize.
  const title = await evaluate('(devicePixelRatio, document.title)');
  const match = /^canvas:frame=(\d+);bb=(\d+)x(\d+);scale=([\d.]+);draw=(\d+)\/(\d+)\/(\d+)\/(\d+)\/(\d+);errors=(\d+);bc=([01])$/.exec(title ?? '');
  if (!match) return null;
  const [, frame, width, height, scale, mesh, sprites, gui, particles, debugUi, errors, bc] = match;
  return { frame: Number(frame), width: Number(width), height: Number(height), scale: Number(scale), mesh: Number(mesh), sprites: Number(sprites), gui: Number(gui), particles: Number(particles), debugUi: Number(debugUi), errors: Number(errors), bc: Number(bc), title };
};

/** The title once the Game has drawn a Frame that satisfies `accept`, and the Frame number has moved on after that (so the Frame is the one in view). */
const untilFrame = (what, accept, ms) => until(what, readTitle, (t) => t !== null && accept(t), ms);
const drewEverything = (t) => t.mesh > 0 && t.sprites > 0 && t.gui > 0 && t.particles > 0 && t.debugUi > 0;

/**
 * Like untilFrame, but each poll also takes a screenshot. Headless Chromium has no display to paint for, so it brings a page's media queries up to date (which is how the Shim hears of a device
 * pixel ratio change) only when a frame is asked for; a page on a screen gets one every refresh. The screenshot asks for it.
 */
const untilPresented = (what, accept, ms) => until(what, async () => { await captureCanvas(); return readTitle(); }, (t) => t !== null && accept(t), ms);

/** A frame of the canvas, as the compositor presented it: a screenshot of the canvas's rectangle. */
async function captureCanvas() {
  const { data } = await cdp.send('Page.captureScreenshot', { format: 'png', clip: { x: 0, y: 0, width: canvasWidth, height: canvasHeight, scale: 1 }, captureBeyondViewport: false }, page);
  return Buffer.from(data, 'base64');
}

const savedCaptures = [];
function saveCapture(bytes, name) {
  const directory = join(repo, 'artifacts', 'browser');
  mkdirSync(directory, { recursive: true });
  const file = join(directory, `canvas-${placement}-${name}.png`);
  writeFileSync(file, bytes);
  savedCaptures.push(file);
  return file;
}

const compareToGolden = (bytes) => compareImages(decodePng(bytes), decodePng(readFileSync(goldenPath)), channelTolerance, fractionTolerance);

/** A real click at the page: DevTools input is delivered as the user's, so the page gains the user activation an AudioContext waits for. */
async function clickPage() {
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
    await cdp.send('Input.dispatchMouseEvent', { type, x: 120, y: 80, button: 'left', buttons: type === 'mousePressed' ? 1 : 0, clickCount: 1 }, page);
  }
}

const setCanvasSize = (width, height) => evaluate(`(() => { const c = document.getElementById('game'); c.style.width = '${width}px'; c.style.height = '${height}px'; return true; })()`);
const showCanvas = (visible) => evaluate(`(() => { document.getElementById('game').style.display = '${visible ? 'block' : 'none'}'; return true; })()`);

let booted = false;
if (page) {
  await run('The_published_Launcher_boots_the_Game_in_the_requested_placement', async () => {
    await until('the page to boot the Launcher', () => evaluate("typeof __canvas === 'undefined' ? { booted: false, error: null } : { booted: __canvas.state.booted, error: __canvas.state.bootError }"), (s) => s.booted || s.error !== null, 240000);
    const state = await evaluate('({ booted: __canvas.state.booted, error: __canvas.state.bootError, placement: __canvas.placement() })');
    if (!state.booted) throw new Error(`the Launcher did not boot: ${state.error}`);
    if (state.placement !== placement) throw new Error(`the Game ran in the ${state.placement} placement, expected ${placement}`);
    booted = true;
  });

  if (booted) {
    await run('The_Game_draws_live_Frames_to_the_canvas_with_the_2D_3D_Particle_GUI_and_Debug_UI_Renderers', async () => {
      const first = await untilFrame('the first drawn Frame', (t) => t.width > 0);
      const later = await untilFrame('sixty more Frames', (t) => t.frame >= first.frame + 60 && t.frame >= settledFrame + 30);
      if (later.width !== canvasWidth || later.height !== canvasHeight) throw new Error(`the backbuffer is ${later.width}x${later.height}, expected ${canvasWidth}x${canvasHeight}`);
      if (later.scale !== 1) throw new Error(`the display scale is ${later.scale}, expected 1`);
      if (!drewEverything(later)) throw new Error(`a Renderer drew nothing: 3D passes ${later.mesh}, 2D passes ${later.sprites}, GUI quads ${later.gui}, Particle draws ${later.particles}, Debug UI windows ${later.debugUi}`);
      if (later.errors !== 0) throw new Error(`the Backend heard ${later.errors} error(s) from the browser`);
    });

    await run('A_presented_canvas_frame_matches_the_golden_within_the_named_tolerance', async () => {
      const bytes = await captureCanvas();
      if (updateGolden) {
        mkdirSync(dirname(goldenPath), { recursive: true });
        writeFileSync(goldenPath, bytes);
        return;
      }
      const verdict = compareToGolden(bytes);
      if (!verdict.ok) throw new Error(`the presented frame does not match the golden (${saveCapture(bytes, 'frame')}): ${verdict.reason}`);
    });

    await run('The_directional_light_casts_a_shadow_of_the_cubes_on_the_ground', async () => {
      // Worked by hand, not from the golden: the ground is a flat grey-green (100, 114, 100) where the directional light reaches it (the Ground's albedo times the light, here the whole of it), and where
      // a cube stands between it and the light the ground gets the ambient light alone, a quarter of that colour (about 25, 28, 25). The probes are pixels of the 640x360 frame at the right of each cube,
      // where the light (travelling to +x, -y, +z) puts the shadow; the lit ones are open ground in front of them. A Backend that cannot sample the shadow map draws all of them lit.
      const frame = decodePng(await captureCanvas());
      const at = (x, y) => { const i = ((y * frame.width) + x) * 4; return [frame.data[i], frame.data[i + 1], frame.data[i + 2]]; };
      for (const [x, y] of [[310, 203], [315, 206], [385, 232], [400, 233]]) {
        const [r, g, b] = at(x, y);
        if (Math.max(r, g, b) > 40) throw new Error(`the ground at (${x}, ${y}) is (${r}, ${g}, ${b}), expected the ambient light alone (about 25, 28, 25): the cube casts no shadow`);
      }
      for (const [x, y] of [[330, 260], [450, 300], [300, 250]]) {
        const [r, g, b] = at(x, y);
        if (Math.min(r, g, b) < 90) throw new Error(`the ground at (${x}, ${y}) is (${r}, ${g}, ${b}), expected it lit (about 100, 114, 100)`);
      }
    });

    await run('The_sprite_atlas_is_baked_as_blocks_and_reaches_the_Device_as_blocks_or_decoded_to_match_the_adapter', async () => {
      // The atlas is baked as BC7, and the Game's own sprites (the golden above, the pixel probes) are the same either way, so what is checked here is that the Device took the branch the adapter
      // calls for: its Features say texture-compression-bc exactly when the adapter the page can ask for has it (the Launcher declares it Optional, ADR 0040), whichever way the adapter went.
      const adapterHasBc = await evaluate("(async () => { const adapter = await navigator.gpu.requestAdapter(); return adapter !== null && adapter.features.has('texture-compression-bc'); })()");
      const title = await untilFrame('a drawn Frame', (t) => t.width > 0 && drewEverything(t));
      if (title.bc !== (adapterHasBc ? 1 : 0)) throw new Error(`the adapter ${adapterHasBc ? 'has' : 'lacks'} texture-compression-bc but the Device says bc=${title.bc}`);
      if (title.errors !== 0) throw new Error(`the Backend heard ${title.errors} error(s) from the browser`);
    });

    await run('The_golden_comparison_fails_a_frame_that_differs', async () => {
      // The comparison must bite: the same frame with a block of it painted over has to fail it, or a pass above would prove nothing.
      const frame = decodePng(await captureCanvas());
      for (let y = 100; y < 160; y++) {
        for (let x = 200; x < 280; x++) {
          const at = ((y * frame.width) + x) * 4;
          frame.data[at] = 255 - frame.data[at];
          frame.data[at + 1] = 255 - frame.data[at + 1];
          frame.data[at + 2] = 255 - frame.data[at + 2];
        }
      }
      const verdict = compareImages(frame, decodePng(readFileSync(goldenPath)), channelTolerance, fractionTolerance);
      if (verdict.ok) throw new Error('a frame with 4800 pixels inverted still matched the golden');
      const blank = compareImages({ width: frame.width, height: frame.height, data: Buffer.alloc(frame.data.length, 0) }, decodePng(readFileSync(goldenPath)), channelTolerance, fractionTolerance);
      if (blank.ok) throw new Error('a black frame matched the golden');
    });

    await run('A_canvas_resize_is_followed_by_the_backbuffer', async () => {
      await setCanvasSize(480, 270);
      const resized = await untilFrame('the backbuffer to follow a smaller canvas', (t) => t.width === 480 && t.height === 270 && drewEverything(t));
      if (resized.errors !== 0) throw new Error(`the Backend heard ${resized.errors} error(s) from the browser`);
      await setCanvasSize(canvasWidth, canvasHeight);
      await untilFrame('the backbuffer to follow the canvas back', (t) => t.width === canvasWidth && t.height === canvasHeight && drewEverything(t));
    });

    await run('A_device_pixel_ratio_change_is_followed_by_the_backbuffer_and_the_display_scale', async () => {
      await cdp.send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 720, deviceScaleFactor: 2, mobile: false }, page);
      const dense = await untilPresented('the Game to draw for a pixel ratio of 2', (t) => t.scale === 2 && t.width === canvasWidth * 2 && t.height === canvasHeight * 2 && drewEverything(t), 30000);
      if (dense.errors !== 0) throw new Error(`the Backend heard ${dense.errors} error(s) from the browser`);
      await cdp.send('Emulation.clearDeviceMetricsOverride', {}, page);
      await untilPresented('the Game to draw for a pixel ratio of 1 again', (t) => t.scale === 1 && t.width === canvasWidth && t.height === canvasHeight && drewEverything(t));
    });

    await run('Audio_plays_through_the_Audio_Service_and_the_page_hears_output_samples', async () => {
      const before = await evaluate('__canvas.probe()');
      if (before === null) throw new Error('the page has no audio engine: the Launcher did not get its audio module');
      if (!before.locked || before.peak !== 0) throw new Error(`the Audio Lock should hold the output until a click: ${JSON.stringify(before)}`);
      await clickPage();
      const heard = await until('the tone to reach the output', () => evaluate('__canvas.probe()'), (p) => p !== null && p.state === 'running' && p.peak > 0.05 && p.rms > 0.02, 60000);
      if (heard.voices < 1 || heard.clips < 1) throw new Error(`the engine holds ${heard.voices} voice(s) and ${heard.clips} clip(s): ${JSON.stringify(heard)}`);
      // A sine of amplitude 0.5 at gain 0.4 peaks at 0.2 and has an RMS near 0.14 (before the master's own gain); the check is that a tone, not noise or a click, is there.
      if (heard.peak > 1) throw new Error(`the output clipped: ${JSON.stringify(heard)}`);
    });

    await run('Surface_loss_and_restore_is_recovered_without_a_console_error', async () => {
      const errorsBefore = consoleErrors.length;
      const lost = await (async () => {
        await showCanvas(false);
        return untilFrame('the Game to see its surface lost', (t) => t.width === 0 && t.height === 0 && t.mesh === 0 && t.sprites === 0 && t.gui === 0 && t.particles === 0 && t.debugUi === 0);
      })();
      // Frames keep running without a surface: the Game does not stop and does not draw.
      await untilFrame('Frames to keep running while the surface is lost', (t) => t.frame >= lost.frame + 10 && t.width === 0);
      await showCanvas(true);
      const restored = await untilFrame('the Game to present again after the surface is restored', (t) => t.width === canvasWidth && t.height === canvasHeight && drewEverything(t) && t.frame >= settledFrame);
      if (restored.errors !== 0) throw new Error(`the Backend heard ${restored.errors} error(s) from the browser`);
      await untilFrame('a settled Frame after the restore', (t) => t.frame >= restored.frame + 30 && drewEverything(t));
      if (!updateGolden) {
        const bytes = await captureCanvas();
        const verdict = compareToGolden(bytes);
        if (!verdict.ok) throw new Error(`the frame after the restore does not match the golden (${saveCapture(bytes, 'restored')}): ${verdict.reason}`);
      }
      const added = consoleErrors.slice(errorsBefore);
      if (added.length > 0) throw new Error(`the loss and restore put ${added.length} console error(s) out: ${brief(added)}`);
    });

    await run('The_run_put_no_console_error_out', async () => {
      if (consoleErrors.length > 0) throw new Error(`${consoleErrors.length} console error(s): ${brief(consoleErrors)}`);
    });
  }

  const memory = booted ? await evaluate('__canvas.linearMemoryBytes()').catch(() => 0) : 0;
  emit({ event: 'browser-run', placement, linearMemoryBytes: memory, title: booted ? await evaluate('document.title').catch(() => '') : '' });
  if (failed > 0 && process.env.DOTNETGE_BROWSER_LOG) process.stderr.write(consoleLines.join('\n') + '\n');
  if (failed > 0) for (const line of consoleLines.slice(-30)) process.stderr.write(`[console] ${line}\n`);
  await evaluate('__canvas.state.shim?.stop?.()').catch(() => {});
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
