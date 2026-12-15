// Extracts the WGSL programs of the WebGPU CTS shader-validation tests together with the verdict each test asserts (ADR 0020).
//
// This is a local, manual tool (it is not run by the build). It needs a checkout of https://github.com/gpuweb/cts at the commit named in
// tests/corpus/wgsl/README.md, its npm dependencies installed, and 'tsx' (npm install tsx). It runs the CTS test bodies against a stub GPU
// object and replaces ShaderValidationTest.expectCompileResult with a recorder, so no GPU, browser or WGSL implementation is involved:
// the expectation is whatever the test source asserts. Test cases are subsampled to PER_TEST (default 12) evenly spaced parameter sets per
// test, programs over 20000 characters are dropped, and SLICE/SLICES split the spec files over parallel processes:
//
//   SLICE=0 SLICES=12 PER_TEST=6 node --import tsx extract-cts.mjs <cts checkout> <out.jsonl> webgpu/shader/validation
//
// Merge the slices with merge-cts.mjs, then sample with sample-cts.mjs.
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const ctsRoot = path.resolve(process.argv[2]);
const outFile = path.resolve(process.argv[3]);
const dirs = process.argv.slice(4);
const src = path.join(ctsRoot, 'src');
const imp = p => import(pathToFileURL(path.join(src, p)).href);

function fake(name = 'fake') {
  const target = function () {};
  return new Proxy(target, {
    get(_, prop) {
      if (prop === 'then') return undefined;
      if (prop === Symbol.toPrimitive) return () => 0;
      if (prop === Symbol.iterator) return function* () {};
      if (prop === 'features') return new Set(['shader-f16', 'subgroups', 'clip-distances', 'texture-compression-bc', 'depth-clip-control', 'timestamp-query', 'indirect-first-instance', 'rg11b10ufloat-renderable', 'bgra8unorm-storage', 'float32-filterable', 'float32-blendable', 'dual-source-blending', 'primitive-index', 'texture-formats-tier1', 'texture-formats-tier2', 'core-features-and-limits']);
      if (prop === 'limits') return new Proxy({}, { get: (_, p) => (typeof p === 'string' ? 4294967295 : undefined) });
      if (prop === 'lost') return new Promise(() => {});
      if (prop === 'isFallbackAdapter') return false;
      return fake(String(prop));
    },
    apply() {
      return fake('result');
    },
    set() {
      return true;
    },
  });
}

const seen = new Map();
const captured = { push(x) { if (typeof x.code !== 'string' || x.code.length > 20000) return; const k = x.code; const prev = seen.get(k); if (!prev) seen.set(k, { id: x.id, expected: x.expected, via: x.via, code: x.code, n: 1 }); else { prev.n++; if (prev.expected !== x.expected) prev.conflict = true; } }, get length() { return seen.size; }, values() { return [...seen.values()]; } };
let current = null;

const device = new Proxy(fake('device'), {
  get(t, prop) {
    if (prop === 'createShaderModule') {
      return desc => {
        captured.push({ id: current, expected: null, via: 'createShaderModule', code: desc.code });
        return { getCompilationInfo: async () => ({ messages: [] }) };
      };
    }
    return Reflect.get(t, prop);
  },
});
const adapter = new Proxy(fake('adapter'), {
  get(t, prop) {
    if (prop === 'requestDevice') return async () => device;
    return Reflect.get(t, prop);
  },
});
const gpu = { requestAdapter: async () => adapter, getPreferredCanvasFormat: () => 'bgra8unorm', wgslLanguageFeatures: new Set() };

globalThis.GPUAdapter = class {};
globalThis.GPUShaderStage = { VERTEX: 1, FRAGMENT: 2, COMPUTE: 4 };
globalThis.GPUBufferUsage = new Proxy({}, { get: () => 1 });
globalThis.GPUTextureUsage = new Proxy({}, { get: () => 1 });
globalThis.GPUColorWrite = new Proxy({}, { get: () => 1 });
globalThis.GPUMapMode = { READ: 1, WRITE: 2 };

const navigatorGpu = await imp('common/util/navigator_gpu.ts');
navigatorGpu.setGPUProvider(() => gpu);

const gt = await imp('webgpu/gpu_test.ts');
const { Fixture } = await imp('common/framework/fixture.ts');
gt.GPUTestSubcaseBatchState.prototype.postInit = async function () {};
gt.GPUTestSubcaseBatchState.prototype.finalize = async function () {};
gt.GPUTest.prototype.init = async function () { await Fixture.prototype.init.call(this); };
Object.defineProperty(gt.GPUTest.prototype, 'device', { get() { return device; }, configurable: true });
Object.defineProperty(gt.GPUTest.prototype, 'adapter', { get() { return adapter; }, configurable: true });
const { ShaderValidationTest } = await imp('webgpu/shader/validation/shader_validation_test.ts');
ShaderValidationTest.prototype.expectCompileResult = function (expected, code) {
  captured.push({ id: current, expected: !!expected, via: 'expectCompileResult', code });
};
ShaderValidationTest.prototype.expectCompileWarning = function (_w, code) {
  captured.push({ id: current, expected: true, via: 'expectCompileWarning', code });
};

const { Logger } = await imp('common/internal/logging/logger.js');
const { TestQuerySingleCase } = await imp('common/internal/query/query.js');

function* walk(dir) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) yield* walk(p);
    else if (e.name.endsWith('.spec.ts')) yield p;
  }
}

const logger = new Logger({ overrideDebugMode: false });
let specs = 0;
let specIndex = -1;
const SLICE = Number(process.env.SLICE ?? 0);
const SLICES = Number(process.env.SLICES ?? 1);
const flushed = new Set();
fs.writeFileSync(outFile, "");
let cases = 0;
let errors = 0;
for (const d of dirs) {
  for (const file of walk(path.join(src, d))) {
    const rel = path.relative(src, file).replace(/\\/g, '/').replace(/\.spec\.ts$/, '');
    specIndex++;
    if (specIndex % SLICES !== SLICE) continue;
    let mod;
    try {
      mod = await import(pathToFileURL(file).href);
    } catch (e) {
      console.error('load failed', rel, String(e).split('\n')[0]);
      errors++;
      continue;
    }
    specs++;
    console.error("spec", rel, "captured", captured.length);
    for (const test of mod.g.iterate()) {
      const testPath = [...test.testPath];
      const all = [];
      for (const rc of test.iterate(null)) {
        all.push(rc);
        if (all.length >= 4000) break;
      }
      const K = Number(process.env.PER_TEST ?? 12);
      const picked = all.length <= K ? all : Array.from({ length: K }, (_, i) => all[Math.floor((i * all.length) / K)]);
      for (const rc of picked) {
        cases++;
        const label = rel + ':' + testPath.join(',') + ':' + JSON.stringify(rc.id.params);
        const [recorder] = logger.record(label);
        current = label;
        try {
          await rc.run(recorder, new TestQuerySingleCase('webgpu', rel.split('/'), testPath, rc.id.params), []);
        } catch (e) {
          errors++;
          if (errors < 10) console.error('case error', label, String(e).split('\n')[0]);
        }
      }
    }
    const fresh = captured.values().filter(v => !flushed.has(v.code));
    for (const v of fresh) flushed.add(v.code);
    fs.appendFileSync(outFile, fresh.map(v => JSON.stringify(v) + String.fromCharCode(10)).join(''));
  }
}
console.error(`specs ${specs} cases ${cases} captured ${captured.length} errors ${errors}`);
process.exit(0);
