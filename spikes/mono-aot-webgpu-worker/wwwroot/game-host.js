// SPIKE (engine-architecture/19) - throwaway.
// The "game half" of the Platform Layer: boots .NET, owns WebGPU, runs the Frame loop.
// It talks to the platform half ONLY through `port` messages, so the same module runs in a
// dedicated worker (port = worker global scope) or on the main thread (port = MessageChannel port).
import { dotnet } from './_framework/dotnet.js';

const epoch = () => performance.timeOrigin + performance.now();

const SHADER = /* wgsl */ `
struct Inst { pos: vec2f, rot: f32, scale: f32, color: vec4f };
struct U { aspect: f32, time: f32 };
@group(0) @binding(0) var<storage, read> insts: array<Inst>;
@group(0) @binding(1) var<uniform> u: U;
struct VOut { @builtin(position) p: vec4f, @location(0) c: vec4f };
@vertex fn vs(@builtin(vertex_index) vi: u32, @builtin(instance_index) ii: u32) -> VOut {
  var corners = array<vec2f, 3>(vec2f(0.0, 1.0), vec2f(-0.87, -0.5), vec2f(0.87, -0.5));
  let i = insts[ii];
  let c = corners[vi] * i.scale;
  let s = sin(i.rot); let co = cos(i.rot);
  let r = vec2f(c.x * co - c.y * s, c.x * s + c.y * co);
  var o: VOut;
  o.p = vec4f(i.pos + vec2f(r.x / u.aspect, r.y), 0.0, 1.0);
  o.c = i.color;
  return o;
}
@fragment fn fs(v: VOut) -> @location(0) vec4f { return v.c; }
`;

function pct(a, p) {
  if (!a.length) return null;
  const s = Float64Array.from(a).sort();
  return s[Math.min(s.length - 1, Math.floor(p * s.length))];
}
function summarize(a) {
  if (!a.length) return { n: 0 };
  let sum = 0; for (const v of a) sum += v;
  return { n: a.length, mean: sum / a.length, p50: pct(a, 0.5), p95: pct(a, 0.95), p99: pct(a, 0.99), max: pct(a, 1) };
}

export async function start(canvas, port, init) {
  const send = (m, t) => port.postMessage(m, t ?? []);
  const fail = (stage, e) => send({ type: 'error', stage, text: `${e?.message ?? e}\n${e?.stack ?? ''}` });
  const pending = [];
  let hops = [], intervals = [], jsMs = [], recvToUse = [];
  let frameCount = 0, api, G, heapFn;

  const info = {
    placement: init.placement,
    scope: globalThis.constructor?.name,
    crossOriginIsolated: globalThis.crossOriginIsolated,
    hasSharedArrayBuffer: typeof SharedArrayBuffer !== 'undefined',
    hasRaf: typeof globalThis.requestAnimationFrame === 'function',
    canvasType: canvas.constructor?.name,
  };

  const onInput = (buf) => {
    const recvAt = epoch();
    const f = new Float64Array(buf);
    hops.push(recvAt - f[1]);
    if (f[0] > 0) pending.push({ f, recvAt });
  };
  if (init.deliverRef) init.deliverRef.fn = onInput; // "direct" placement: no message hop at all (baseline)

  port.addEventListener('message', (e) => {
    const m = e.data;
    if (m.type === 'input') {
      onInput(m.buf);
    } else if (m.type === 'reset') {
      hops = []; intervals = []; jsMs = []; recvToUse = []; G?.ResetStats();
      send({ type: 'reset-ack' });
    } else if (m.type === 'dump') {
      try {
        const n = G.LatCount();
        const lat = new Float32Array(heapFn().buffer, G.LatPtr(), n * 2);
        const evToFrame = [], handlerToFrame = [];
        for (let i = 0; i < n; i++) { evToFrame.push(lat[2 * i]); handlerToFrame.push(lat[2 * i + 1]); }
        send({
          type: 'dump', result: {
            info,
            frames: frameCount,
            hopPostMessageMs: summarize(hops),
            rafIntervalMs: summarize(intervals),
            jsFrameMs: summarize(jsMs),
            recvToConsumeMs: summarize(recvToUse),
            eventTimestampToCsFrameMs: summarize(evToFrame),
            mainHandlerToCsFrameMs: summarize(handlerToFrame),
            lockEventsSeenByGame: G.LockEvents(),
            yaw: G.Yaw(),
            computeProbeMs: [G.ComputeProbeMs(1), G.ComputeProbeMs(5), G.ComputeProbeMs(5)],
          }
        });
      } catch (err) { fail('dump', err); }
    }
  });
  port.start?.();

  try {
    // ---- WebGPU ----
    if (!navigator.gpu) throw new Error('navigator.gpu is undefined in this scope');
    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) throw new Error('requestAdapter() returned null');
    const device = await adapter.requestDevice();
    device.lost.then((l) => send({ type: 'log', text: 'DEVICE LOST ' + l.reason + ' ' + l.message }));
    info.adapter = { ...(adapter.info ? { vendor: adapter.info.vendor, architecture: adapter.info.architecture, device: adapter.info.device, description: adapter.info.description } : {}) };
    info.isFallbackAdapter = adapter.isFallbackAdapter;
    canvas.width = init.w; canvas.height = init.h;
    const ctx = canvas.getContext('webgpu');
    const format = navigator.gpu.getPreferredCanvasFormat();
    ctx.configure({ device, format, alphaMode: 'opaque' });
    const module = device.createShaderModule({ code: SHADER });
    const pipeline = device.createRenderPipeline({
      layout: 'auto',
      vertex: { module, entryPoint: 'vs' },
      fragment: { module, entryPoint: 'fs', targets: [{ format }] },
      primitive: { topology: 'triangle-list' },
    });
    const instBuf = device.createBuffer({ size: init.n * 32, usage: GPUBufferUsage.STORAGE | GPUBufferUsage.COPY_DST });
    const uBuf = device.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    const bind = device.createBindGroup({
      layout: pipeline.getBindGroupLayout(0),
      entries: [{ binding: 0, resource: { buffer: instBuf } }, { binding: 1, resource: { buffer: uBuf } }],
    });

    // ---- .NET ----
    api = await dotnet.withDiagnosticTracing(false).create();
    const cfg = api.getConfig();
    info.runtime = {
      mainAssemblyName: cfg.mainAssemblyName,
      buildInfo: api.runtimeBuildInfo,
      assemblyResourceNames: [...(cfg.resources?.coreAssembly ?? []), ...(cfg.resources?.assembly ?? [])].map((a) => a.virtualPath ?? a.name),
      assemblyCount: (cfg.resources?.coreAssembly?.length ?? 0) + (cfg.resources?.assembly?.length ?? 0),
      aotRelatedConfig: { keys: Object.keys(cfg).filter((k) => /aot|interp|jiterp|mono/i.test(k)), jiterpreter: cfg.jiterpreter, interpreterPgo: cfg.interpreterPgo },
      resourceKinds: Object.keys(cfg.resources ?? {}),
    };
    heapFn = () => api.Module?.HEAPU8 ?? api.localHeapViewU8();
    info.heapAccess = api.Module?.HEAPU8 ? 'Module.HEAPU8' : 'localHeapViewU8()';

    let execMs = 0;
    function exec(ptr, len) {
      const t0 = performance.now();
      const u8 = heapFn();
      const dv = new DataView(u8.buffer, ptr, len);
      let off = 0, clear = [0, 0, 0, 1], encoder, pass;
      while (off < len) {
        const op = dv.getUint32(off, true); off += 4;
        if (op === 1) { clear = [dv.getFloat32(off, true), dv.getFloat32(off + 4, true), dv.getFloat32(off + 8, true), dv.getFloat32(off + 12, true)]; off += 16; }
        else if (op === 5) { device.queue.writeBuffer(uBuf, 0, u8, ptr + off, 8); off += 8; }
        else if (op === 2) { const n = dv.getUint32(off, true); off += 4; device.queue.writeBuffer(instBuf, 0, u8, ptr + off, n * 32); off += n * 32; }
        else if (op === 3) {
          const vc = dv.getUint32(off, true), ic = dv.getUint32(off + 4, true); off += 8;
          encoder = device.createCommandEncoder();
          pass = encoder.beginRenderPass({ colorAttachments: [{ view: ctx.getCurrentTexture().createView(), clearValue: clear, loadOp: 'clear', storeOp: 'store' }] });
          pass.setPipeline(pipeline); pass.setBindGroup(0, bind); pass.draw(vc, ic); pass.end();
        }
        else if (op === 4) { if (encoder) device.queue.submit([encoder.finish()]); }
        else throw new Error('bad opcode ' + op);
      }
      execMs += performance.now() - t0;
    }

    api.setModuleImports('host', {
      log: (s) => { console.log('[host]', s); send({ type: 'log', text: s }); },
      report: (frames, csMs, events, lockEvents, yaw) => send({ type: 'stats', frames, csMs, events, lockEvents, yaw }),
    });
    api.setModuleImports('gpu', {
      canvasInfo: (c) => `${c.constructor.name} ${c.width}x${c.height} gpu=${typeof navigator.gpu}`,
      submit: (ptr, len) => { try { exec(ptr, len); } catch (e) { fail('submit', e); } },
    });

    await api.runMain();
    G = (await api.getAssemblyExports(cfg.mainAssemblyName)).Game;
    G.Init(canvas, init.w, init.h, init.n);
    if (init.stall) G.SetStall(init.stall);
    const inPtr = G.InPtr(), inCap = G.InCapBytes();
    send({ type: 'ready', info });

    // ---- Frame loop ----
    const raf = globalThis.requestAnimationFrame.bind(globalThis);
    let last = 0;
    const loop = (ts) => {
      try {
        const t0 = performance.now();
        if (last) intervals.push(ts - last);
        const dt = last ? ts - last : 16.7;
        last = ts;
        const dst = new Float64Array(heapFn().buffer, inPtr, inCap / 8);
        let n = 0;
        const now = epoch();
        for (const { f, recvAt } of pending) {
          const cnt = f[0];
          for (let i = 0; i < cnt && n < (inCap / 8 - 2) / 5; i++, n++) dst.set(f.subarray(2 + i * 5, 7 + i * 5), 2 + n * 5);
          recvToUse.push(now - recvAt);
        }
        pending.length = 0;
        dst[0] = n; dst[1] = now;
        G.Frame(epoch(), n, dt);
        jsMs.push(performance.now() - t0);
        frameCount++;
      } catch (e) { fail('frame', e); return; }
      raf(loop);
    };
    raf(loop);
  } catch (e) {
    fail('start', e);
  }
}
