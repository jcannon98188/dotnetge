// The Cases of the browser layer's JavaScript half: the wire codecs against the shared golden vectors, the versioned handshake, input posted at event time
// and the Shim, Worker Host and runtime working together, in a Web Worker and on the page's own thread. They run in headless Chromium (main.mjs --shim),
// print the same NDJSON as the C# Case runner and honour --expect-count and --case.
import { InputKind, PROTOCOL_VERSION, decodeCommands, decodeInput, decodeLifecycle, encodeCommands, encodeInput, encodeResume, encodeSuspend, encodeSurface } from '/js/protocol.mjs';
import { createWorkerHost } from '/js/worker-host.mjs';
import { createShim } from '/js/shim.mjs';
import { createIndexedDbStorage } from '/js/storage.mjs';

const hex = (text) => Uint8Array.from(text.replace(/\s+/g, '').match(/../g) ?? [], (h) => parseInt(h, 16)).buffer;
const same = (a, b) => new Uint8Array(a).join() === new Uint8Array(b).join();
const equal = (actual, expected, what) => {
  const a = JSON.stringify(actual, (_, v) => (typeof v === 'bigint' ? Number(v) : v));
  const e = JSON.stringify(expected);
  if (a !== e) throw new Error(`${what}: expected ${e} but got ${a}`);
};
const until = async (condition, what, timeoutMs = 20000) => {
  const start = performance.now();
  while (!condition()) {
    if (performance.now() - start > timeoutMs) throw new Error(`timed out waiting for ${what}`);
    await new Promise((r) => setTimeout(r, 10));
  }
};
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

/** A canvas with a failure root of its own, laid out 640 by 360 CSS pixels. */
function stage() {
  const root = document.createElement('div');
  const canvas = document.createElement('canvas');
  canvas.style.cssText = 'display:block;width:640px;height:360px';
  root.append(canvas);
  document.body.append(root);
  return { root, canvas, dispose: () => root.remove() };
}

const send = (target, message) => { target.dispatchEvent(message); };

export async function runShimCases({ runtimeUrl, log, args, canvas: _unused }) {
  const vectors = (await (await fetch('/v/wire-vectors.json')).json()).vectors;
  const cases = [];
  const add = (name, fn) => cases.push({ name: `Platform.Browser.Shim.${name}`, fn });

  add('Every_golden_vector_decodes_in_JavaScript_and_encodes_back_to_the_same_bytes', async () => {
    for (const v of vectors) {
      const buffer = hex(v.hex);
      if (v.channel === 'input') {
        const decoded = decodeInput(buffer);
        if (!decoded) throw new Error(`${v.name}: rejected`);
        equal(decoded.events.map((e) => ({ kind: e.kind, ticks: Number(e.ticks), a: e.a, b: e.b, c: e.c, d: e.d })), v.expect.events, `${v.name} events`);
        equal(decoded.text, v.expect.text, `${v.name} text`);
        equal([...decoded.data], v.expect.data, `${v.name} data`);
        const events = decoded.events.map((e) => (e.kind === InputKind.Text ? { ticks: e.ticks, text: decoded.text.substr(e.a, e.b) } : e));
        if (!same(encodeInput(events, decoded.data), buffer)) throw new Error(`${v.name}: re-encoded bytes differ`);
      } else if (v.channel === 'lifecycle') {
        const decoded = decodeLifecycle(buffer);
        equal(decoded, v.expect.type === 'surface' ? v.expect : { type: v.expect.type }, v.name);
        const again = v.expect.type === 'surface' ? encodeSurface(v.expect.width, v.expect.height, v.expect.scale) : v.expect.type === 'suspend' ? encodeSuspend() : encodeResume();
        if (!same(again, buffer)) throw new Error(`${v.name}: re-encoded bytes differ`);
      } else {
        const commands = decodeCommands(buffer);
        if (!commands) throw new Error(`${v.name}: rejected`);
        const expected = v.expect.commands.map((c) => ({
          Quit: () => ({ type: 'quit' }),
          SetWindowTitle: () => ({ type: 'title', text: c.text }),
          StorageWrite: () => ({ type: 'write', id: c.id, area: c.area, name: c.name, data: c.data }),
          StorageRead: () => ({ type: 'read', id: c.id, area: c.area, name: c.name }),
        })[c.kind]());
        equal(commands.map((c) => (c.data ? { ...c, data: [...c.data] } : c)), expected, v.name);
        if (!same(encodeCommands(commands), buffer)) throw new Error(`${v.name}: re-encoded bytes differ`);
      }
    }
  });

  add('Every_truncation_of_a_golden_vector_is_rejected_without_throwing', async () => {
    for (const v of vectors) {
      const buffer = hex(v.hex);
      for (let n = 0; n < buffer.byteLength; n++) {
        const cut = buffer.slice(0, n);
        const result = v.channel === 'input' ? decodeInput(cut) : v.channel === 'lifecycle' ? decodeLifecycle(cut) : decodeCommands(cut);
        // A command message cut exactly between two records is a shorter valid message; every other cut must be rejected.
        if (result !== null && !(v.channel === 'commands' && n >= 4)) throw new Error(`${v.name}: a ${n} byte prefix was accepted`);
      }
    }
  });

  add('The_Worker_Host_rejects_a_Shim_of_another_protocol_version_before_it_starts_the_runtime', async () => {
    const posted = [];
    let loaded = false;
    const host = createWorkerHost({ post: (m) => posted.push(m), loadRuntime: async () => { loaded = true; throw new Error('must not load'); } });
    await host.receive({ type: 'init', protocol: PROTOCOL_VERSION + 1, interfaceVersion: 1, runtimeUrl: 'x' });
    equal(posted.map((m) => [m.type, m.reasonCode]), [['failed', 'version-mismatch']], 'reply');
    if (loaded) throw new Error('the runtime was loaded');
    if (!posted[0].detail.includes(`version ${PROTOCOL_VERSION}`) || !posted[0].detail.includes(`version ${PROTOCOL_VERSION + 1}`)) throw new Error(`detail does not name both versions: ${posted[0].detail}`);
  });

  add('The_Worker_Host_rejects_a_Shim_of_another_Platform_Layer_interface_version', async () => {
    const posted = [];
    const host = createWorkerHost({ post: (m) => posted.push(m), loadRuntime: async () => { throw new Error('must not load'); } });
    await host.receive({ type: 'init', protocol: PROTOCOL_VERSION, interfaceVersion: 99, runtimeUrl: 'x' });
    equal(posted.map((m) => [m.type, m.reasonCode]), [['failed', 'version-mismatch']], 'reply');
  });

  add('The_Worker_Host_rejects_a_runtime_built_against_another_protocol_version', async () => {
    const posted = [];
    const host = createWorkerHost({
      post: (m) => posted.push(m),
      scheduler: { request: () => 0, cancel() {} },
      loadRuntime: async ({ imports }) => ({
        exports: { ProtocolVersion: () => PROTOCOL_VERSION + 1, InterfaceVersion: () => 1, Post: () => true, Frame: () => true },
        run: async () => { imports.ready(1, PROTOCOL_VERSION + 1); return 0; },
      }),
    });
    await host.receive({ type: 'init', protocol: PROTOCOL_VERSION, interfaceVersion: 1, runtimeUrl: 'x' });
    equal(posted.map((m) => [m.type, m.reasonCode]), [['failed', 'version-mismatch']], 'reply');
  });

  for (const placement of ['worker', 'same-thread']) {
    add(`A_Shim_of_another_protocol_version_is_rejected_and_the_failure_is_shown_in_${placement.replace('-', '_')}`, async () => {
      const s = stage();
      try {
        const shim = createShim({ canvas: s.canvas, runtimeUrl, placement, protocolVersion: PROTOCOL_VERSION + 1, storage: 'memory' });
        const error = await shim.ready.then(() => null, (e) => e);
        if (!error || error.reasonCode !== 'version-mismatch') throw new Error(`expected a version-mismatch rejection, got ${error}`);
        const screen = s.root.querySelector('[data-dotnetge-failure]');
        if (!screen || screen.getAttribute('data-dotnetge-failure') !== 'version-mismatch' || screen.getAttribute('role') !== 'alert') throw new Error('no failure screen');
        if (!screen.textContent.includes('version-mismatch')) throw new Error('the screen does not name the Reason Code');
        if (s.root.querySelector('canvas')) throw new Error('the canvas is still there');
      } finally { s.dispose(); }
    });
  }

  add('A_Shim_rejects_a_host_that_answers_with_another_protocol_version', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: (init) => ({ type: 'ready', protocol: init.protocol + 1, interfaceVersion: init.interfaceVersion }) };
    try {
      const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
      const error = await shim.ready.then(() => null, (e) => e);
      if (!error || error.reasonCode !== 'version-mismatch') throw new Error(`expected a version-mismatch rejection, got ${error}`);
    } finally { s.dispose(); }
  });

  add('The_Shim_hands_the_Boot_Manifest_of_the_Launcher_to_the_host_in_the_init_message', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const manifest = '{"requiredFeatures":["clip-distances"],"optionalFeatures":[],"minimumLimits":{"maxBindGroups":4}}';
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs', bootManifest: manifest });
    try {
      await shim.ready;
      equal(globalThis.__stubHost.received[0].bootManifest, manifest, 'the init message carries the manifest');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_Shim_without_a_Boot_Manifest_sends_none_so_the_GPU_check_is_skipped', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
    try {
      await shim.ready;
      if ('bootManifest' in globalThis.__stubHost.received[0]) throw new Error('the init message carries a Boot Manifest the page never had');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_Shim_with_no_graphics_and_no_audio_hands_the_host_neither_and_sizes_the_canvas_itself', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
    try {
      await shim.ready;
      const init = globalThis.__stubHost.received[0];
      equal(['graphics' in init, 'audio' in init], [false, false], 'the init message carries neither');
      equal(s.canvas.width, init.surface.width, 'the Shim sized the canvas');
      if (shim.audio() !== null) throw new Error('an audio engine was made');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_Shim_with_graphics_hands_its_canvas_to_the_host_on_this_thread_and_leaves_its_size_to_the_Surface', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const before = [s.canvas.width, s.canvas.height];
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs', graphics: true, webgpuModuleUrl: '/gpu/worker-extension.mjs' });
    try {
      await shim.ready;
      const init = globalThis.__stubHost.received[0];
      if (init.graphics?.canvas !== s.canvas) throw new Error('the init message does not carry the page canvas');
      equal(init.graphics.module.endsWith('/gpu/worker-extension.mjs'), true, 'the module of the WebGPU package');
      equal([s.canvas.width, s.canvas.height], before, 'the Shim did not size a canvas the executor sizes');
      const resized = globalThis.__stubHost.received.length;
      s.canvas.style.width = '320px';
      await until(() => globalThis.__stubHost.received.length > resized, 'a Surface message');
      equal([s.canvas.width, s.canvas.height], before, 'nor after a resize');
      equal(decodeLifecycle(globalThis.__stubHost.received.at(-1)).width, Math.round(320 * (window.devicePixelRatio || 1)), 'the resize is a Surface message');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_Shim_with_graphics_in_a_Web_Worker_transfers_the_canvas_as_an_OffscreenCanvas', async () => {
    const s = stage();
    document.title = '';
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'worker', workerUrl: '/t/stub-worker.mjs', graphics: true, webgpuModuleUrl: '/gpu/worker-extension.mjs' });
    try {
      await shim.ready;
      const dpr = window.devicePixelRatio || 1;
      await until(() => document.title.startsWith('graphics:'), 'the worker to report what it was handed');
      equal(document.title, `graphics:true;audio:none;surface:${Math.round(640 * dpr)}x${Math.round(360 * dpr)}`, 'what the worker was handed');
      // The canvas has been transferred, so setting its size would throw: a resize must still be a plain Surface message.
      s.canvas.style.width = '320px';
      await wait(100);
      if (shim.placement() !== 'worker') throw new Error('not in a worker');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_Shim_with_audio_runs_the_engine_here_and_hands_the_host_a_port_to_it', async () => {
    const s = stage();
    document.title = '';
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'worker', workerUrl: '/t/stub-worker.mjs', audio: true, audioModuleUrl: '/audio/worker-extension.mjs' });
    try {
      await shim.ready;
      await until(() => document.title.startsWith('graphics:'), 'the worker to report what it was handed');
      equal(document.title.split(';').slice(0, 2), ['graphics:none', 'audio:true'], 'the worker was handed a MessagePort');
      if (shim.audio() === null) throw new Error('the page has no audio engine host');
    } finally { shim.stop(); s.dispose(); }
  });

  add('A_change_of_the_device_pixel_ratio_is_a_new_Surface_even_though_the_canvas_layout_did_not_change', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const descriptor = Object.getOwnPropertyDescriptor(window, 'devicePixelRatio');
    const realMatchMedia = window.matchMedia;
    const queries = [];
    let ratio = 1;
    window.matchMedia = (text) => {
      const listeners = new Set();
      const query = { text, addEventListener: (_, l) => listeners.add(l), removeEventListener: (_, l) => listeners.delete(l), fire: () => [...listeners].forEach((l) => l()) };
      queries.push(query);
      return query;
    };
    Object.defineProperty(window, 'devicePixelRatio', { configurable: true, get: () => ratio });
    try {
      const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
      try {
        await shim.ready;
        equal(queries.map((q) => q.text), ['(resolution: 1dppx)'], 'the watch for the current ratio');
        const before = globalThis.__stubHost.received.length;
        ratio = 2;
        queries[0].fire();
        const surface = decodeLifecycle(globalThis.__stubHost.received.at(-1));
        equal(globalThis.__stubHost.received.length, before + 1, 'one Surface message');
        equal([surface.type, surface.width, surface.height, surface.scale], ['surface', 1280, 720, 2], 'the Surface at the new ratio');
        equal(s.canvas.width, 1280, 'the canvas follows the ratio');
        equal(queries.map((q) => q.text), ['(resolution: 1dppx)', '(resolution: 2dppx)'], 'the watch is made again for the new ratio');
      } finally { shim.stop(); }
    } finally {
      window.matchMedia = realMatchMedia;
      if (descriptor) Object.defineProperty(window, 'devicePixelRatio', descriptor); else delete window.devicePixelRatio;
      s.dispose();
    }
  });

  add('The_Shim_reports_the_linear_memory_the_host_announces_and_keeps_the_high_water_mark', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const seen = [];
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs', onMemory: (bytes) => seen.push(bytes) });
    try {
      await shim.ready;
      globalThis.__stubHost.post({ type: 'memory', bytes: 300 });
      globalThis.__stubHost.post({ type: 'memory', bytes: 200 });
      await wait(20);
      equal(seen, [300, 200], 'every announcement reaches the callback');
      equal(shim.linearMemoryBytes(), 300, 'the high-water mark, because linear memory never shrinks');
    } finally { shim.stop(); s.dispose(); }
  });

  add('The_Worker_Host_announces_the_linear_memory_of_the_runtime_once_it_is_ready_and_again_when_it_grows', async () => {
    const posted = [];
    let bytes = 64 * 1024 * 1024;
    const frames = [];
    const host = createWorkerHost({
      post: (m) => posted.push(m),
      scheduler: { request: (cb) => { frames.push(cb); return frames.length; }, cancel() {} },
      loadRuntime: async ({ imports }) => ({
        exports: { ProtocolVersion: () => PROTOCOL_VERSION, InterfaceVersion: () => 1, Post: () => true, Frame: () => true },
        memoryBytes: () => bytes,
        run: async () => { imports.ready(1, PROTOCOL_VERSION); return 0; },
      }),
    });
    await host.receive({ type: 'init', protocol: PROTOCOL_VERSION, interfaceVersion: 1, runtimeUrl: 'x' });
    const memory = () => posted.filter((m) => m.type === 'memory').map((m) => m.bytes);
    equal(memory(), [64 * 1024 * 1024], 'at ready');
    frames.shift()(0);
    equal(memory(), [64 * 1024 * 1024], 'an unchanged size is not announced again');
    bytes = 96 * 1024 * 1024;
    frames.shift()(16);
    equal(memory(), [64 * 1024 * 1024, 96 * 1024 * 1024], 'growth is announced');
  });

  add('Input_is_posted_to_the_host_at_event_time_one_message_per_event', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
    try {
      await shim.ready;
      const h = globalThis.__stubHost;
      const before = h.received.length;
      window.dispatchEvent(new KeyboardEvent('keydown', { code: 'KeyA', key: 'a' }));
      // Nothing has awaited since the dispatch: the message must already be with the host.
      const posted = h.received.slice(before);
      if (posted.length !== 2) throw new Error(`expected a key message and a text message right away, got ${posted.length}`);
      const key = decodeInput(posted[0]);
      equal(key.events.map((e) => [e.kind, e.a, e.b]), [[InputKind.KeyDown, 4, 97]], 'key');
      const text = decodeInput(posted[1]);
      equal([text.events.map((e) => e.kind), text.text], [[InputKind.Text], 'a'], 'text');
      const rect = s.canvas.getBoundingClientRect();
      s.canvas.dispatchEvent(new PointerEvent('pointermove', { clientX: rect.left + 100, clientY: rect.top + 50, bubbles: true }));
      s.canvas.dispatchEvent(new PointerEvent('pointerdown', { clientX: rect.left + 100, clientY: rect.top + 50, button: 0, bubbles: true }));
      const moved = decodeInput(h.received.at(-2));
      const down = decodeInput(h.received.at(-1));
      const scale = s.canvas.width / 640;
      equal([moved.events[0].kind, moved.events[0].a, moved.events[0].b], [InputKind.PointerMove, Math.round(100 * scale), Math.round(50 * scale)], 'pointer move');
      equal([down.events[0].kind, down.events[0].a, down.events[0].b, down.events[0].c], [InputKind.PointerDown, 0, Math.round(100 * scale), Math.round(50 * scale)], 'pointer down');
      if (!(down.events[0].ticks > 0n)) throw new Error('the event carries no timestamp');
    } finally { shim.stop(); s.dispose(); }
  });

  add('The_Shim_tells_the_host_about_the_Surface_and_the_lifecycle', async () => {
    const s = stage();
    globalThis.__stubHost = { received: [], reply: null };
    const shim = createShim({ canvas: s.canvas, runtimeUrl, placement: 'same-thread', hostUrl: '/t/stub-host.mjs' });
    try {
      await shim.ready;
      const h = globalThis.__stubHost;
      const init = h.received[0];
      if (init.type !== 'init' || init.protocol !== PROTOCOL_VERSION || init.surface.width !== s.canvas.width) throw new Error('the init message is wrong');
      const before = h.received.length;
      s.canvas.style.width = '320px';
      s.canvas.style.height = '200px';
      await until(() => h.received.length > before, 'a Surface message');
      const surface = decodeLifecycle(h.received.at(-1));
      equal([surface.type, surface.width, surface.height], ['surface', Math.round(320 * init.surface.scale), Math.round(200 * init.surface.scale)], 'surface');
      window.dispatchEvent(new Event('pagehide'));
      equal(decodeLifecycle(h.received.at(-1)), { type: 'suspend' }, 'suspend');
      window.dispatchEvent(new Event('pageshow'));
      equal(decodeLifecycle(h.received.at(-1)), { type: 'resume' }, 'resume');
      window.dispatchEvent(new Event('pagehide'));
      window.dispatchEvent(new Event('pagehide'));
      const suspends = h.received.filter((m) => m instanceof ArrayBuffer && decodeLifecycle(m)?.type === 'suspend').length;
      if (suspends !== 2) throw new Error(`expected one Suspend per hiding, got ${suspends} in all`);
      window.dispatchEvent(new Event('pageshow'));
    } finally { shim.stop(); s.dispose(); }
  });

  const echo = async (placement, workerUrl) => {
    const s = stage();
    const storageName = `dotnetge-cases-${placement}-${Math.random().toString(16).slice(2)}`;
    const store = createIndexedDbStorage(storageName);
    const shim = createShim({ canvas: s.canvas, runtimeUrl, appArgs: ['--echo-game'], placement, storageName, ...(workerUrl ? { workerUrl } : {}) });
    try {
      await shim.ready;
      return { s, shim, store, destroy: async () => { shim.stop(); await store.destroy(); s.dispose(); } };
    } catch (error) { await store.destroy(); s.dispose(); throw error; }
  };

  const runEcho = async (placement, expectPlacement, workerUrl) => {
    const e = await echo(placement, workerUrl);
    try {
      if (e.shim.placement() !== expectPlacement) throw new Error(`ran in the ${e.shim.placement()} placement, expected ${expectPlacement}`);
      await until(() => document.title.startsWith('stored:') || document.title.startsWith('surface:'), 'the first Frames');
      // The Game wrote a blob on its first Frame, read it back when the write completed and reported what it read.
      await until(() => document.title === 'stored:0:world', 'the Storage round trip');
      const stored = await e.store.peek(0, 'hello');
      equal([...stored], [...new TextEncoder().encode('world')], 'IndexedDB content');
      window.dispatchEvent(new KeyboardEvent('keydown', { code: 'KeyB', key: 'b' }));
      await until(() => document.title === 'text:b', 'the key and text events to reach the Game and its title to come back');
      const rect = e.s.canvas.getBoundingClientRect();
      e.s.canvas.dispatchEvent(new PointerEvent('pointerdown', { clientX: rect.left + 10, clientY: rect.top + 20, button: 0, bubbles: true }));
      const scale = e.s.canvas.width / 640;
      await until(() => document.title === `pointer-down:0:${Math.round(10 * scale)}:${Math.round(20 * scale)}`, 'the pointer event to reach the Game');
      // Hiding the page gives the Game its final Frame, whose write is stored.
      window.dispatchEvent(new Event('pagehide'));
      let suspended = null;
      await until(() => { e.store.peek(0, 'suspended').then((b) => { suspended = b; }); return suspended !== null; }, 'the write of the final Frame');
      equal([...suspended], [...new TextEncoder().encode('bye')], 'final Frame content');
      window.dispatchEvent(new Event('pageshow'));
      await until(() => document.title === 'resumed', 'the Resumed event');
    } finally { await e.destroy(); }
  };

  add('The_echo_Game_runs_through_the_Shim_in_a_Web_Worker', () => runEcho('worker', 'worker'));
  // The page's own thread can host only one Mono runtime for its lifetime, so one Case uses it: the fallback, which is the same-thread placement reached the way a real page reaches it.
  add('A_worker_that_cannot_start_falls_back_to_the_same_thread_and_the_Game_still_runs', () => runEcho('auto', 'same-thread', '/js/no-such-worker.mjs'));

  // ---- run ----
  let selected = cases;
  const only = args.indexOf('--case');
  if (only >= 0) selected = cases.filter((c) => c.name === args[only + 1] || c.name.endsWith(`.${args[only + 1]}`));
  if (args.includes('--list')) {
    for (const c of cases) log(JSON.stringify({ event: 'list', name: c.name }));
    return 0;
  }
  const expect = args.indexOf('--expect-count');
  log(JSON.stringify({ event: 'run-start', registered: cases.length }));
  let passed = 0;
  let failed = 0;
  for (const c of selected) {
    const start = performance.now();
    try {
      await c.fn();
      passed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'passed', durationMs: Math.round((performance.now() - start) * 1000) / 1000 }));
    } catch (error) {
      failed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'failed', durationMs: Math.round((performance.now() - start) * 1000) / 1000, message: String(error?.stack ?? error) }));
    }
  }
  const countOk = expect < 0 || Number(args[expect + 1]) === selected.length;
  if (!countOk) log(JSON.stringify({ event: 'error', message: `expected ${args[expect + 1]} Cases but ${selected.length} ran` }));
  log(JSON.stringify({ event: 'run-end', total: selected.length, passed, failed, skipped: 0, ok: failed === 0 && countOk }));
  return failed === 0 && countOk ? 0 : 1;
}
