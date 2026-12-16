// Runs a published browser Launcher in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) the way a player's browser would meet it.
// Usage: node main.mjs <publish-dir>/wwwroot [--allocate-mib N] [--placement worker|same-thread]
// Copied from tests/DotNetGE.Launcher.Browser.Smoke/main.mjs for the sample game (driver.mjs here instead of smoke.mjs).
// This process is a plain static host for <publish-dir>/wwwroot (no cross-origin isolation headers, no server logic: ADR 0006 needs none) and, under /driver/, the
// driver page of this directory. It prints every line the page posts and exits with the exit code the page posts last.
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, normalize, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '..', '..', '..');
const [root, ...rest] = process.argv.slice(2);
if (!root) {
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--allocate-mib N] [--placement worker|same-thread]');
  process.exit(2);
}

let placement = 'worker';
const appArgs = [];
for (let i = 0; i < rest.length; i++) {
  if (rest[i] === '--placement') placement = rest[++i];
  else if (rest[i] === '--allocate-mib') appArgs.push('--allocate-mib', rest[++i]);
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

let exitCode = 1;
let finished;
const done = new Promise((r) => { finished = r; });

/** Serves `dir` at `prefix`; returns true when it answered. */
function serveFile(response, dir, relative) {
  const file = normalize(join(dir, decodeURIComponent(relative)));
  if (!file.startsWith(dir + sep) || !existsSync(file)) return false;
  response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' }).end(readFileSync(file));
  return true;
}

const server = createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1');
  if (request.method === 'POST') {
    const chunks = [];
    request.on('data', (c) => chunks.push(c));
    request.on('end', () => {
      const body = Buffer.concat(chunks).toString('utf8');
      if (url.pathname === '/log') process.stdout.write(body.endsWith('\n') ? body : body + '\n');
      else if (url.pathname === '/done') { exitCode = Number(body); finished(); }
      response.writeHead(204).end();
    });
    return;
  }
  if (url.pathname.startsWith('/driver/') && serveFile(response, here, url.pathname.slice('/driver/'.length))) return;
  const relative = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
  if (!serveFile(response, resolve(root), relative)) response.writeHead(404).end('not found');
});

await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'crate-dash-browser-'));
const target = `http://127.0.0.1:${port}/driver/driver.html?placement=${placement}&args=${encodeURIComponent(JSON.stringify(appArgs))}`;
// No --disable-gpu: WebGPU needs the GPU process, and on a machine with no GPU (CI) SwiftShader, Chromium's software Vulkan, is the adapter (ADR 0027).
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions',
  '--enable-unsafe-webgpu', '--enable-features=Vulkan', '--use-angle=swiftshader', '--use-webgpu-adapter=swiftshader', '--ignore-gpu-blocklist',
  '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
  `--user-data-dir=${profile}`, '--window-size=1280,720', target,
], { stdio: ['ignore', 'ignore', 'pipe'] });
browser.stderr.on('data', () => {});
let closing = false;
browser.on('exit', (code) => { if (!closing && code !== 0) { console.error(`browser exited with code ${code}`); } finished(); });

const timeout = setTimeout(() => { console.error('timed out waiting for the page'); exitCode = 1; finished(); }, Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 240000));
await done;
clearTimeout(timeout);

closing = true;
if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(browser.pid), '/T', '/F'], { stdio: 'ignore' });
else browser.kill('SIGKILL');
server.close();
await new Promise((r) => setTimeout(r, 300));
try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* the profile is a temp dir */ }
process.exit(exitCode);
