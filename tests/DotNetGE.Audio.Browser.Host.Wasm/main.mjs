// Runs the WebAudio Backend's Cases in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) and relays their NDJSON.
// Usage: node main.mjs <publish-dir>/wwwroot [--engine] [--expect-count N] [--case NAME] [--list]
//   default    the published Mono WASM Cases in a Web Worker, with the engine and the AudioContext on the page's main thread
//   --engine   the JavaScript half's own Cases (engine-cases.mjs), run here under Node against a fake AudioContext: no browser, no runtime
// This process serves the publish directory (as /fw), the JavaScript sources of src/Audio.Browser (as /aud) and this directory (as /t) on a loopback port, opens the
// page in the browser, prints every line the page posts and exits with the exit code it posts last. A user gesture cannot be faked from script (a browser counts only
// real input), so when the page asks for one (POST /gesture) this process sends a click through the DevTools protocol, which the browser treats as the user's.
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, normalize, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '..', '..');
const [root, ...rest] = process.argv.slice(2);
if (!root) {
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--engine] [case flags]');
  process.exit(2);
}

if (rest.includes('--engine')) {
  const { runEngineCases } = await import('./engine-cases.mjs');
  const code = await runEngineCases({ log: (line) => console.log(line), args: rest.filter((a) => a !== '--engine') });
  process.exit(code);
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
const mounts = [
  ['/fw/', resolve(root)],
  ['/aud/', join(repo, 'src', 'Audio.Browser', 'js')],
  ['/t/', here],
];

let exitCode = 1;
let finished;
const done = new Promise((r) => { finished = r; });
let cdp = null;

/** One DevTools protocol connection to the browser, enough to find the page and click on it. */
async function connectDevTools(url) {
  const socket = new WebSocket(url);
  await new Promise((resolveOpen, rejectOpen) => { socket.onopen = resolveOpen; socket.onerror = () => rejectOpen(new Error('DevTools connection failed')); });
  let next = 0;
  const waiting = new Map();
  socket.onmessage = (event) => {
    const message = JSON.parse(event.data);
    const entry = waiting.get(message.id);
    if (!entry) return;
    waiting.delete(message.id);
    if (message.error) entry.reject(new Error(message.error.message)); else entry.resolve(message.result);
  };
  const send = (method, params = {}, sessionId) => new Promise((res, rej) => {
    const id = ++next;
    waiting.set(id, { resolve: res, reject: rej });
    socket.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
  });
  return { send, close: () => socket.close() };
}

/** A real click at the page: DevTools input is delivered as the user's, so the page gains the user activation an AudioContext waits for. */
async function clickPage(connection, port) {
  const { targetInfos } = await connection.send('Target.getTargets');
  const page = targetInfos.find((t) => t.type === 'page' && t.url.startsWith(`http://127.0.0.1:${port}/`));
  if (!page) throw new Error('the page target was not found');
  const { sessionId } = await connection.send('Target.attachToTarget', { targetId: page.targetId, flatten: true });
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) {
    await connection.send('Input.dispatchMouseEvent', { type, x: 120, y: 80, button: 'left', buttons: type === 'mousePressed' ? 1 : 0, clickCount: 1 }, sessionId);
  }
  await connection.send('Target.detachFromTarget', { sessionId });
}

let listeningPort = 0;
const server = createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1');
  if (request.method === 'POST') {
    const chunks = [];
    request.on('data', (c) => chunks.push(c));
    request.on('end', async () => {
      const body = Buffer.concat(chunks).toString('utf8');
      if (url.pathname === '/log') process.stdout.write(body.endsWith('\n') ? body : body + '\n');
      else if (url.pathname === '/done') { exitCode = Number(body); finished(); }
      else if (url.pathname === '/gesture') {
        try {
          if (!cdp) throw new Error('the DevTools connection is not ready');
          await clickPage(cdp, listeningPort);
        } catch (error) {
          console.error('gesture failed: ' + (error?.stack ?? error));
          response.writeHead(500).end(String(error?.message ?? error));
          return;
        }
      }
      response.writeHead(204).end();
    });
    return;
  }
  if (url.pathname === '/' || url.pathname === '/index.html') {
    response.writeHead(200, { 'content-type': 'text/html' }).end(readFileSync(join(here, 'index.html')));
    return;
  }
  for (const [prefix, dir] of mounts) {
    if (!url.pathname.startsWith(prefix)) continue;
    const file = normalize(join(dir, decodeURIComponent(url.pathname.slice(prefix.length))));
    if (!file.startsWith(dir + sep) || !existsSync(file)) break;
    response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' }).end(readFileSync(file));
    return;
  }
  response.writeHead(404).end('not found');
});

await new Promise((r) => server.listen(0, '127.0.0.1', r));
listeningPort = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'dotnetge-chromium-'));
const target = `http://127.0.0.1:${listeningPort}/?args=${encodeURIComponent(JSON.stringify(rest))}`;
// The autoplay policy is set explicitly: the Cases test the Audio Lock, so the context must stay suspended until a real gesture whatever the browser's default is.
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--autoplay-policy=document-user-activation-required',
  '--remote-debugging-port=0', ...(process.env.DOTNETGE_BROWSER_STDERR ? ['--enable-logging=stderr', '--v=0'] : []),
  '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
  `--user-data-dir=${profile}`, '--window-size=1280,720', 'about:blank',
], { stdio: ['ignore', 'ignore', 'pipe'] });
const stderr = [];
let closing = false;
const devtoolsUrl = new Promise((r) => {
  let seen = '';
  browser.stderr.on('data', (chunk) => {
    stderr.push(chunk);
    seen += chunk.toString('utf8');
    const match = /DevTools listening on (ws:\/\/\S+)/.exec(seen);
    if (match) r(match[1]);
  });
});
browser.on('exit', (code) => { if (!closing && code !== 0) { console.error(`browser exited with code ${code}`); } finished(); });

const timeout = setTimeout(() => { console.error('timed out waiting for the page'); exitCode = 1; finished(); }, Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 240000));
try {
  cdp = await connectDevTools(await Promise.race([devtoolsUrl, new Promise((_, no) => setTimeout(() => no(new Error('the browser did not offer a DevTools port')), 30000))]));
  // The page is opened over the connection, so nothing runs before the driver can click on it.
  await cdp.send('Target.createTarget', { url: target });
} catch (error) {
  console.error(String(error?.stack ?? error));
  exitCode = 1;
  finished();
}
await done;
clearTimeout(timeout);

closing = true;
if (exitCode !== 0 && process.env.DOTNETGE_BROWSER_STDERR) console.error(Buffer.concat(stderr).toString('utf8').slice(-4000));
try { cdp?.close(); } catch { /* the browser is going away */ }
if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(browser.pid), '/T', '/F'], { stdio: 'ignore' });
else browser.kill('SIGKILL');
server.close();
await new Promise((r) => setTimeout(r, 300));
try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* the profile is a temp dir */ }
process.exit(exitCode);
