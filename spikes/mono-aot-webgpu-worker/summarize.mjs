// SPIKE (engine-architecture/19) - prints a compact table from results/*.json
import fs from 'node:fs';
const f = (v) => (v == null ? '-' : typeof v === 'number' ? v.toFixed(1) : v);
for (const file of process.argv.slice(2)) {
  const j = JSON.parse(fs.readFileSync(file, 'utf8'));
  console.log(`\n### ${j.label}  (${j.browser}, headed=${j.headed}, n=${j.n})`);
  for (const [key, r] of Object.entries(j.runs)) {
    if (!r.ready) { console.log(key, 'NOT READY', r.error); continue; }
    const d = r.dump;
    console.log(`${key.padEnd(14)} boot=${r.bootMs}ms lit=${r.pixelCheck.litFraction} frames=${d.frames} raf p50=${f(d.rafIntervalMs.p50)} jsFrame mean=${f(d.jsFrameMs.mean)} p95=${f(d.jsFrameMs.p95)} max=${f(d.jsFrameMs.max)} | hop p50=${f(d.hopPostMessageMs.p50)} p95=${f(d.hopPostMessageMs.p95)} | handler->frame p50=${f(d.mainHandlerToCsFrameMs.p50)} p95=${f(d.mainHandlerToCsFrameMs.p95)} max=${f(d.mainHandlerToCsFrameMs.max)} n=${d.mainHandlerToCsFrameMs.n} | mainRaf p50=${f(r.mainRaf?.p50)} max=${f(r.mainRaf?.max)} >50ms=${r.mainRaf?.over50ms} | probe(ms/5it)=${d.computeProbeMs?.slice(1).map(f).join(',')}`);
  }
  console.log('pointerLock', JSON.stringify(j.pointerLock));
  const any = Object.values(j.runs).find((r) => r.ready);
  if (any) {
    console.log('runtime', JSON.stringify({ ...any.info.runtime, assemblyResourceNames: any.info.runtime.assemblyResourceNames }));
    console.log('isolation', any.info.crossOriginIsolated, 'SAB', any.info.hasSharedArrayBuffer, 'adapter', JSON.stringify(any.info.adapter), 'fallback', any.info.isFallbackAdapter);
    console.log('cs logs', any.consoleLogs.filter((l) => l.includes('[cs]') || l.includes('http')).join(' | '));
  }
}
