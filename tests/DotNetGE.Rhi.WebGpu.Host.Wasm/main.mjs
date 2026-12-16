// Runs the RHI Conformance Suite on the browser WebGPU Backend in headless Chromium (chrome-headless-shell, the pinned Oracle of ADR 0027) and relays its NDJSON.
// Usage: node main.mjs <publish-dir>/wwwroot [--executor] [--expect-count N] [--capability TAG] [--case NAME] [--list]
//   default      the published Mono WASM suite in a Web Worker, with the executor and the GPUDevice on the page's main thread
//   --executor   the JavaScript half's own Cases (executor-cases.mjs), run here under Node against a fake device: no browser, no runtime
// This process serves the publish directory (as /fw), the JavaScript sources of src/Platform.Browser (as /js), of src/Rhi.WebGpu (as /gpu) and this directory
// (as /t) on a loopback port, with the cross-origin isolation headers the shared completion ring needs, opens the page in the browser, prints every line the
// page posts and exits with the exit code it posts last.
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
  console.error('usage: node main.mjs <publish-dir>/wwwroot [--executor] [case flags]');
  process.exit(2);
}

if (rest.includes('--executor')) {
  const { runExecutorCases } = await import('./executor-cases.mjs');
  const code = await runExecutorCases({ log: (line) => console.log(line), args: rest.filter((a) => a !== '--executor') });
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
  ['/js/', join(repo, 'src', 'Platform.Browser', 'js')],
  ['/gpu/', join(repo, 'src', 'Rhi.WebGpu', 'js')],
  ['/t/', here],
];
// A SharedArrayBuffer needs a cross-origin isolated page, and every resource it loads must agree to being embedded.
const isolation = { 'cross-origin-opener-policy': 'same-origin', 'cross-origin-embedder-policy': 'require-corp', 'cross-origin-resource-policy': 'same-origin' };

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
      response.writeHead(204, isolation).end();
    });
    return;
  }
  if (url.pathname === '/' || url.pathname === '/index.html') {
    response.writeHead(200, { 'content-type': 'text/html', ...isolation }).end(readFileSync(join(here, 'index.html')));
    return;
  }
  for (const [prefix, dir] of mounts) {
    if (!url.pathname.startsWith(prefix)) continue;
    const file = normalize(join(dir, decodeURIComponent(url.pathname.slice(prefix.length))));
    if (!file.startsWith(dir + sep) || !existsSync(file)) break;
    response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store', ...isolation }).end(readFileSync(file));
    return;
  }
  response.writeHead(404, isolation).end('not found');
});

await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;
const profile = mkdtempSync(join(tmpdir(), 'dotnetge-chromium-'));
const target = `http://127.0.0.1:${port}/?args=${encodeURIComponent(JSON.stringify(rest))}`;
// No --disable-gpu: WebGPU needs the GPU process, and on a machine with no GPU (CI) SwiftShader, Chromium's software Vulkan, is the adapter.
const browser = spawn(browserPath, [
  '--headless', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--disable-extensions',
  '--enable-unsafe-webgpu', '--enable-features=Vulkan', '--use-angle=swiftshader', '--use-webgpu-adapter=swiftshader', '--ignore-gpu-blocklist',
  ...(process.env.DOTNETGE_BROWSER_STDERR ? ['--enable-logging=stderr', '--v=0'] : []), '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
  `--user-data-dir=${profile}`, '--window-size=1280,720', target,
], { stdio: ['ignore', 'ignore', 'pipe'] });
const stderr = [];
browser.stderr.on('data', (chunk) => { stderr.push(chunk); });
let closing = false;
browser.on('exit', (code) => { if (!closing && code !== 0) { console.error(`browser exited with code ${code}`); } finished(); });

const timeout = setTimeout(() => { console.error('timed out waiting for the page'); exitCode = 1; finished(); }, Number(process.env.DOTNETGE_BROWSER_TIMEOUT_MS ?? 240000));
await done;
clearTimeout(timeout);

closing = true;
if (exitCode !== 0 && process.env.DOTNETGE_BROWSER_STDERR) console.error(Buffer.concat(stderr).toString('utf8').slice(-4000));
if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(browser.pid), '/T', '/F'], { stdio: 'ignore' });
else browser.kill('SIGKILL');
server.close();
await new Promise((r) => setTimeout(r, 300));
try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { /* the profile is a temp dir */ }
process.exit(exitCode);
