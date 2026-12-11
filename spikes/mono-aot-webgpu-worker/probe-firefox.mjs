// SPIKE (engine-architecture/19) - throwaway: can an automated Firefox run the worker placement?
import path from 'node:path';
import { firefox } from 'playwright-core';
import { serve } from './serve.mjs';

const { server, port } = await serve(path.resolve(process.argv[2]));
const browser = await firefox.launch({ headless: true, firefoxUserPrefs: { 'dom.webgpu.enabled': true, 'gfx.webgpu.force-enabled': true } });
console.log('firefox', browser.version());
for (const mode of ['worker', 'direct']) {
  const page = await browser.newPage();
  const logs = [];
  page.on('console', (m) => logs.push(`[${m.type()}] ${m.text()}`));
  await page.goto(`http://127.0.0.1:${port}/?mode=${mode}&n=10000`);
  try { await page.waitForFunction(() => window.__spike.ready || window.__spike.error, null, { timeout: 60000 }); } catch { logs.push('TIMEOUT'); }
  const s = await page.evaluate(() => ({ ready: window.__spike.ready, error: window.__spike.error, gpuOnMain: typeof navigator.gpu, info: window.__spike.info?.adapter }));
  console.log(mode, JSON.stringify(s), logs.slice(0, 8).join(' | '));
  await page.close();
}
await browser.close();
server.close();
