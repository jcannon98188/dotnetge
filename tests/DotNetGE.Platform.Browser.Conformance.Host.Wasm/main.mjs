// Runs the published Mono WASM browser-layer host in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) and relays its NDJSON.
// Usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread] [--shim] [--expect-count N] [--capability TAG] [--case NAME] [--list]
//   default      the Platform Layer Conformance Suite on the browser layer, in a Web Worker or (--placement same-thread) on the page's thread
//   --shim       the Shim and Worker Host Cases (JavaScript), which also start the echo Game in both placements
// This process serves the publish directory (as /fw), the JavaScript sources of src/Platform.Browser (as /js) and this directory (as /t) on a
// loopback port, opens the page in the browser, prints every line the page posts and exits with the exit code it posts last.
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
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--placement worker|same-thread] [--shim] [case flags]');
  process.exit(2);
}

let placement = 'worker';
let mode = 'conformance';
const caseArgs = [];
for (let i = 0; i < rest.length; i++) {
  if (rest[i] === '--placement') placement = rest[++i];
  else if (rest[i] === '--shim') mode = 'shim';
  else caseArgs.push(rest[i]);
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
const mounts = [
  ['/fw/', resolve(root)],
  ['/js/', join(repo, 'src', 'Platform.Browser', 'js')],
  ['/t/', here],
  ['/gpu/', join(repo, 'src', 'Rhi.WebGpu', 'js')],
  ['/audio/', join(repo, 'src', 'Audio.Browser', 'js')],
  ['/v/', join(repo, 'tests', 'DotNetGE.Platform.Browser.Cases')],
];

let exitCode = 1;
let finished;
const done = new Promise((r) => { finished = r; });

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
const port = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'dotnetge-chromium-'));
const target = `http://127.0.0.1:${port}/?mode=${mode}&placement=${placement}&args=${encodeURIComponent(JSON.stringify(caseArgs))}`;
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--disable-gpu', '--no-first-run', '--no-default-browser-check', '--disable-extensions',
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
