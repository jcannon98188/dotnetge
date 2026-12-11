// SPIKE (engine-architecture/19) - throwaway Playwright driver.
// usage: node run-spike.mjs <wwwroot dir> <label> [--headed] [--n=10000] [--configs=worker:raf,worker:event,channel:raf,direct:raf]
import path from 'node:path';
import fs from 'node:fs';
import { chromium } from 'playwright-core';
import { PNG } from 'pngjs';
import { serve } from './serve.mjs';

const arg = (name, def) => (process.argv.find((a) => a.startsWith(`--${name}=`)) ?? `--${name}=${def}`).split('=').slice(1).join('=');
const dir = path.resolve(process.argv[2]);
const label = process.argv[3] ?? 'run';
const headed = process.argv.includes('--headed');
const n = arg('n', '10000');
const configs = arg('configs', 'worker:raf,worker:event,channel:raf,direct:raf').split(',').map((c) => c.split(':'));
const { server, port } = await serve(dir);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const browser = await chromium.launch({
  channel: 'msedge',
  headless: !headed,
  args: ['--enable-unsafe-webgpu', '--ignore-gpu-blocklist', '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows'],
});
fs.mkdirSync('results', { recursive: true });
const all = { label, browser: browser.version(), headed, n: Number(n), runs: {}, pointerLock: {} };

async function open(mode, flush, extra = "") {
  const ctx = await browser.newContext({ viewport: { width: 900, height: 760 } });
  const page = await ctx.newPage();
  const logs = [];
  page.on('console', (m) => logs.push(`[${m.type()}] ${m.text()}`));
  page.on('pageerror', (e) => logs.push('[pageerror] ' + e.message));
  page.on('response', (r) => { if (r.status() >= 400) logs.push(`[http ${r.status()}] ${r.url()}`); });
  const t0 = Date.now();
  await page.goto(`http://127.0.0.1:${port}/?mode=${mode}&flush=${flush}&n=${n}${extra ? "&" + extra : ""}`);
  let ok = true;
  try { await page.waitForFunction(() => window.__spike.ready || window.__spike.error, null, { timeout: 180000 }); } catch { ok = false; }
  const bootMs = Date.now() - t0;
  const state = await page.evaluate(() => ({ ready: window.__spike.ready, error: window.__spike.error, info: window.__spike.info }));
  return { ctx, page, logs, bootMs, ok, ...state };
}

for (const [mode, flush, extra] of configs) {
  const key = [mode, flush, extra].filter(Boolean).join(":");
  const { ctx, page, logs, bootMs, ready, error, info } = await open(mode, flush, extra);
  const run = { key, bootMs, ready, error, info };
  if (!ready) { run.consoleLogs = logs; all.runs[key] = run; await ctx.close(); continue; }

  await sleep(2000);
  const box = await page.locator('#c').boundingBox();
  const at = (fx, fy) => [box.x + box.width * fx, box.y + box.height * fy];

  // A frame really reached the screen: screenshot the (possibly transferred) canvas and count non-background pixels.
  const shot = PNG.sync.read(await page.screenshot({ clip: box }));
  let lit = 0;
  for (let i = 0; i < shot.data.length; i += 4)
    if (Math.abs(shot.data[i] - 13) + Math.abs(shot.data[i + 1] - 18) + Math.abs(shot.data[i + 2] - 31) > 40) lit++;
  run.pixelCheck = { litFraction: +(lit / (shot.width * shot.height)).toFixed(4) };
  fs.writeFileSync(`results/${label}-${mode}-${flush}.png`, PNG.sync.write(shot));

  await page.evaluate(() => { window.__spike.resetMain(); window.__spike.reset(); });
  await page.waitForFunction(() => window.__spike.resetAck, null, { timeout: 5000 });
  const T = 9000;
  const start = Date.now();
  let k = 0;
  while (Date.now() - start < T) {
    const f = (k++ % 200) / 200;
    const [x, y] = at(0.1 + 0.8 * f, 0.5 + 0.3 * Math.sin(f * 20));
    await page.mouse.move(x, y);
    await sleep(Math.random() * 24); // random phase: a closed-loop driver would otherwise lock to the frame
  }
  run.mouseEventsSent = k;
  await sleep(300);
  await page.evaluate(() => window.__spike.requestDump());
  await page.waitForFunction(() => window.__spike.dump, null, { timeout: 15000 });
  const d = await page.evaluate(() => window.__spike.dump);
  delete d.info;
  run.dump = d;
  run.mainRaf = await page.evaluate(() => { const a = window.__spike.mainIntervals.slice().sort((x, y) => x - y); const n = a.length; return { n, p50: a[Math.floor(n * 0.5)], p99: a[Math.floor(n * 0.99)], max: a[n - 1], over50ms: a.filter((v) => v > 50).length, over100ms: a.filter((v) => v > 100).length }; });
  run.finalStats = await page.evaluate(() => window.__spike.stats);
  run.consoleLogs = logs.slice(0, 60);
  all.runs[key] = run;
  await ctx.close();
}

// Pointer lock, on a fresh page per placement: exactly one click, then movement.
for (const mode of ['worker', 'direct']) {
  const { ctx, page, ready, error } = await open(mode, 'raf');
  if (!ready) { all.pointerLock[mode] = { error }; await ctx.close(); continue; }
  await sleep(1000);
  const box = await page.locator('#c').boundingBox();
  const before = await page.evaluate(() => ({ lockEl: document.pointerLockElement === document.getElementById('c') }));
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  await sleep(400);
  const afterClick = await page.evaluate(() => ({ ...window.__spike.pointerLock, lockEl: document.pointerLockElement === document.getElementById('c') }));
  await page.evaluate(() => window.__spike.reset());
  await sleep(200);
  for (let i = 0; i < 40; i++) { await page.mouse.move(box.x + 200 + i * 6, box.y + 200 + i * 2); await sleep(20); }
  await sleep(400);
  const afterMoves = await page.evaluate(() => ({ ...window.__spike.pointerLock }));
  await page.evaluate(() => window.__spike.requestDump());
  await page.waitForFunction(() => window.__spike.dump, null, { timeout: 15000 });
  const d = await page.evaluate(() => window.__spike.dump);
  // Escape should release it.
  await page.keyboard.press('Escape'); await sleep(300);
  const afterEsc = await page.evaluate(() => ({ locked: document.pointerLockElement === document.getElementById('c') }));
  all.pointerLock[mode] = { before, afterClick, afterMoves, gameSawLockedDeltas: d.lockEventsSeenByGame, gameYaw: d.yaw, afterEsc };
  await ctx.close();
}

fs.writeFileSync(`results/${label}.json`, JSON.stringify(all, null, 2));
console.log(`wrote results/${label}.json`);
await browser.close();
server.close();
