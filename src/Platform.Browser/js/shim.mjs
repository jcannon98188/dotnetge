// The Shim (ADR 0006, ADR 0021): the half of the browser Platform Layer that lives on the page's main thread. It starts the Worker Host (or, when a worker
// cannot be had, runs the very same host on this thread), does the versioned handshake, posts every DOM input event to the host at the moment it
// happens, keeps the host told about the canvas size, the device pixel ratio and the page's visibility, applies the commands that come back (the window title)
// and shows a plain screen when the Game cannot start. With `graphics` it hands the canvas to the Worker Host, which presents the Game's Frames to it (ADR 0021): the
// canvas then belongs to the host, which sizes it from the Surface the Game is told. With `audio` it runs the audio engine here, because WebAudio is DOM-only (ADR 0025).
import { INTERFACE_VERSION, InputKind, PROTOCOL_VERSION, encodeInput, encodeResume, encodeSuspend, encodeSurface } from './protocol.mjs';
import { logicalKeyOf, scancodeOf, typesText } from './keymap.mjs';

const ticksOf = (event) => Math.round((event.timeStamp ?? performance.now()) * 10000);

const reasons = {
  'no-gpu-api': 'This browser has no WebGPU.',
  'no-suitable-adapter': 'No graphics adapter was found.',
  'feature-missing': 'This device lacks a graphics feature the game needs.',
  'limit-too-low': 'This device is below a graphics limit the game needs.',
  'device-lost': 'The graphics device was lost.',
  'version-mismatch': 'The page and the game were built for different versions of the engine. Reload the page; if it persists, the site is serving a mixed deployment.',
  'boot-failed': 'The game could not start.',
};

/** Shows a Start-up Failure (ADR 0022) as a plain page element in `root`: the Reason Code, one sentence about it and the detail. */
export function presentFailure(root, { reasonCode, detail }) {
  const doc = root.ownerDocument;
  const screen = doc.createElement('section');
  screen.setAttribute('role', 'alert');
  screen.setAttribute('data-dotnetge-failure', reasonCode);
  const heading = doc.createElement('h1');
  heading.textContent = 'This game cannot start';
  const summary = doc.createElement('p');
  summary.textContent = reasons[reasonCode] ?? 'The game cannot start.';
  const code = doc.createElement('p');
  code.textContent = `Reason: ${reasonCode}`;
  const text = doc.createElement('pre');
  text.textContent = detail ?? '';
  screen.append(heading, summary, code, text);
  root.replaceChildren(screen);
  return screen;
}

/**
 * Starts the browser layer's page half.
 * @param {object} o
 * @param {HTMLCanvasElement} o.canvas   The Surface. Its pixel size is kept equal to its layout size times the device pixel ratio.
 * @param {string} o.runtimeUrl          The URL of dotnet.js of the published application.
 * @param {string[]} [o.appArgs]         Arguments for the application's Main.
 * @param {'auto'|'worker'|'same-thread'} [o.placement]  `auto` tries a Web Worker and falls back to this thread when the worker cannot start.
 * @param {string|URL} [o.workerUrl]     The Worker Host's worker script (default: worker.mjs beside this file).
 * @param {string|URL} [o.hostUrl]       The Worker Host module for the same-thread placement (default: worker-host.mjs beside this file).
 * @param {'indexeddb'|'memory'} [o.storage]
 * @param {string} [o.storageName]       The IndexedDB database name.
 * @param {HTMLElement} [o.failureRoot]  Where a Start-up Failure is shown (default: the canvas's parent).
 * @param {boolean} [o.graphics]         Hand the canvas to the Worker Host, which takes a GPUDevice and presents to it. The canvas then needs a CSS size of its own (its pixel size follows the Surface).
 * @param {boolean} [o.audio]            Run the audio engine on this page and give the Worker Host a port to it.
 * @param {string|URL} [o.webgpuModuleUrl]  The WebGPU package's worker-extension.mjs (default: ../dotnetge-webgpu/ beside this file's folder).
 * @param {string|URL} [o.audioModuleUrl]   The audio package's worker-extension.mjs (default: ../dotnetge-audio/).
 * @param {number} [o.protocolVersion]   The protocol version to announce; only a test changes it.
 * @param {string} [o.bootManifest]      The Launcher's Boot Manifest JSON (ADR 0022); the Worker Host checks it against the GPU adapter before the Game starts.
 * @param {(bytes: number) => void} [o.onMemory]  Called each time the Worker Host announces the size of the runtime's linear memory.
 * @returns {{ready: Promise<void>, placement: () => string, stop: () => void, linearMemoryBytes: () => number, audio: () => object|null}}
 */
export function createShim({
  canvas, runtimeUrl, appArgs = [], placement = 'auto', workerUrl = new URL('./worker.mjs', import.meta.url), hostUrl = new URL('./worker-host.mjs', import.meta.url),
  storage = 'indexeddb', storageName, failureRoot = canvas.parentElement, protocolVersion = PROTOCOL_VERSION, bootManifest, onMemory,
  graphics = false, audio = false, webgpuModuleUrl = new URL('../dotnetge-webgpu/worker-extension.mjs', import.meta.url),
  audioModuleUrl = new URL('../dotnetge-audio/worker-extension.mjs', import.meta.url),
}) {
  const win = canvas.ownerDocument.defaultView;
  const doc = canvas.ownerDocument;
  let actual = null;
  let worker = null;
  let host = null;
  let listening = false;
  let stopped = false;
  let suspended = false;
  let lastSize = '';
  let lastSurface = { width: 0, height: 0 };
  let transferred = false;
  let pageAudio = null;
  let audioApi = null;
  let ratioQuery = null;
  let highWater = 0;
  let settle;
  const ready = new Promise((resolve, reject) => { settle = { resolve, reject }; });
  ready.catch(() => {});

  const surface = () => {
    const rect = canvas.getBoundingClientRect();
    const scale = win.devicePixelRatio || 1;
    const width = Math.max(0, Math.round(rect.width * scale));
    const height = Math.max(0, Math.round(rect.height * scale));
    return { width, height, scale };
  };

  const send = (buffer) => {
    if (stopped) return;
    if (worker) worker.postMessage(buffer, [buffer]);
    else if (host) host.receive(buffer);
  };

  const sendInput = (event, record) => send(encodeInput([{ ticks: ticksOf(event), ...record }]));

  function sendSurface() {
    const s = surface();
    const key = `${s.width}x${s.height}@${s.scale}`;
    if (key === lastSize) return;
    lastSize = key;
    lastSurface = s;
    // A canvas given to the Worker Host is sized by its executor, from this very Surface; any other canvas is sized here.
    if (!graphics) {
      canvas.width = s.width;
      canvas.height = s.height;
    }
    send(encodeSurface(s.width, s.height, s.scale));
  }

  const point = (event) => {
    const rect = canvas.getBoundingClientRect();
    const x = rect.width === 0 ? 0 : Math.round((event.clientX - rect.left) * (lastSurface.width / rect.width));
    const y = rect.height === 0 ? 0 : Math.round((event.clientY - rect.top) * (lastSurface.height / rect.height));
    return [x, y];
  };

  // A page moved to another screen, or zoomed, changes the device pixel ratio without resizing the canvas's layout box, so the ResizeObserver stays quiet. The media query
  // `(resolution: Ndppx)` for the current ratio stops matching exactly when it changes; it is made again for the new ratio each time.
  const onRatioChange = () => { sendSurface(); watchPixelRatio(); };
  function watchPixelRatio() {
    ratioQuery?.removeEventListener('change', onRatioChange);
    ratioQuery = null;
    if (stopped || typeof win.matchMedia !== 'function') return;
    ratioQuery = win.matchMedia(`(resolution: ${win.devicePixelRatio || 1}dppx)`);
    ratioQuery.addEventListener('change', onRatioChange);
  }

  const listeners = [];
  const on = (target, type, handler) => { target.addEventListener(type, handler); listeners.push(() => target.removeEventListener(type, handler)); };

  function listen() {
    if (listening) return;
    listening = true;
    on(win, 'keydown', (e) => {
      const scancode = scancodeOf(e.code);
      sendInput(e, { kind: InputKind.KeyDown, a: scancode, b: logicalKeyOf(e.key, scancode) });
      if (typesText(e) && !e.isComposing) send(encodeInput([{ ticks: ticksOf(e), text: e.key }]));
    });
    on(win, 'keyup', (e) => { const scancode = scancodeOf(e.code); sendInput(e, { kind: InputKind.KeyUp, a: scancode, b: logicalKeyOf(e.key, scancode) }); });
    on(canvas, 'pointermove', (e) => { const [x, y] = point(e); sendInput(e, { kind: InputKind.PointerMove, a: x, b: y }); });
    on(canvas, 'pointerdown', (e) => {
      try { canvas.setPointerCapture(e.pointerId); } catch { /* a synthetic pointer has no capture */ }
      const [x, y] = point(e);
      sendInput(e, { kind: InputKind.PointerDown, a: e.button, b: x, c: y });
    });
    on(canvas, 'pointerup', (e) => { const [x, y] = point(e); sendInput(e, { kind: InputKind.PointerUp, a: e.button, b: x, c: y }); });
    on(win, 'focus', (e) => sendInput(e, { kind: InputKind.FocusGained }));
    on(win, 'blur', (e) => sendInput(e, { kind: InputKind.FocusLost }));
    on(win, 'resize', sendSurface);
    watchPixelRatio();
    listeners.push(() => { ratioQuery?.removeEventListener('change', onRatioChange); ratioQuery = null; });
    if (typeof win.ResizeObserver === 'function') {
      const observer = new win.ResizeObserver(sendSurface);
      observer.observe(canvas);
      listeners.push(() => observer.disconnect());
    }
    const suspend = () => { if (!suspended) { suspended = true; send(encodeSuspend()); } };
    const resume = () => { if (suspended) { suspended = false; send(encodeResume()); } };
    on(doc, 'visibilitychange', () => (doc.hidden ? suspend() : resume()));
    on(win, 'pagehide', suspend);
    on(win, 'pageshow', resume);
    if (doc.hidden) suspend();
  }

  function onHost(message) {
    switch (message?.type) {
      case 'ready':
        if (message.protocol !== protocolVersion) {
          fail({ reasonCode: 'version-mismatch', detail: `Browser protocol: this page speaks version ${protocolVersion}, the host speaks version ${message.protocol}.` });
        } else if (message.interfaceVersion !== INTERFACE_VERSION) {
          fail({ reasonCode: 'version-mismatch', detail: `Platform Layer interface: this page speaks version ${INTERFACE_VERSION}, the host speaks version ${message.interfaceVersion}.` });
        } else {
          listen();
          settle.resolve();
        }
        break;
      case 'failed': fail(message); break;
      case 'title': doc.title = message.text; break;
      case 'memory':
        // Linear memory never shrinks (ADR 0006), so the largest size announced is the number the budget is checked against.
        highWater = Math.max(highWater, message.bytes);
        onMemory?.(message.bytes);
        break;
      case 'quit': canvas.dispatchEvent(new win.CustomEvent('dotnetge-quit')); stop(); break;
      case 'log': (win.console[message.level] ?? win.console.log)(message.text); break;
    }
  }

  function fail(failure) {
    if (stopped) return;
    stop();
    presentFailure(failureRoot, failure);
    const error = new Error(`${failure.reasonCode}: ${failure.detail}`);
    error.reasonCode = failure.reasonCode;
    settle.reject(error);
  }

  function stop() {
    stopped = true;
    for (const remove of listeners.splice(0)) remove();
    if (worker) { worker.terminate(); worker = null; }
    if (host) { host.stop(); host = null; }
    pageAudio?.dispose();
  }

  /**
   * The init message for a Worker Host of the given kind, and what to transfer with it. A canvas can be handed to a worker only once, so a fallback to this thread after the
   * worker has had it puts a fresh canvas element where the old one was.
   */
  function initMessage(kind) {
    const message = {
      type: 'init', protocol: protocolVersion, interfaceVersion: INTERFACE_VERSION, surface: surface(), runtimeUrl, appArgs, storage, storageName,
      ...(bootManifest === undefined ? {} : { bootManifest }),
    };
    const transfer = [];
    if (audio) {
      pageAudio?.dispose();
      pageAudio = audioApi.attachPageAudio({ gestureTarget: doc, onError: (text) => win.console.error(text) });
      message.audio = { port: pageAudio.port, module: String(audioModuleUrl) };
      transfer.push(pageAudio.port);
    }
    if (graphics) {
      if (kind === 'worker') {
        const offscreen = canvas.transferControlToOffscreen();
        transferred = true;
        message.graphics = { canvas: offscreen, module: String(webgpuModuleUrl) };
        transfer.push(offscreen);
      } else {
        if (transferred) {
          const fresh = doc.createElement('canvas');
          for (const { name, value } of canvas.attributes) if (name !== 'width' && name !== 'height') fresh.setAttribute(name, value);
          canvas.replaceWith(fresh);
          canvas = fresh;
          transferred = false;
        }
        message.graphics = { canvas, module: String(webgpuModuleUrl) };
      }
    }
    return { message, transfer };
  }

  async function startSameThread() {
    actual = 'same-thread';
    const { createWorkerHost } = await import(String(hostUrl));
    host = createWorkerHost({ post: (m) => queueMicrotask(() => onHost(m)) });
    host.receive(initMessage('same-thread').message);
  }

  function startWorker() {
    actual = 'worker';
    worker = new Worker(workerUrl, { type: 'module' });
    worker.onmessage = (e) => onHost(e.data);
    worker.onerror = (e) => {
      // A worker that cannot even load is the fallback's cue; one that fails after the handshake began is reported as its failure.
      if (placement === 'auto' && !listening && !stopped) {
        e.preventDefault?.();
        worker.terminate();
        worker = null;
        startSameThread().catch((error) => fail({ reasonCode: 'boot-failed', detail: String(error?.message ?? error) }));
      } else {
        fail({ reasonCode: 'boot-failed', detail: `The Worker Host could not run: ${e.message ?? 'unknown error'}` });
      }
    };
    const { message, transfer } = initMessage('worker');
    worker.postMessage(message, transfer);
  }

  lastSize = '';
  const begin = () => {
    try {
      if (placement === 'same-thread' || typeof Worker === 'undefined') startSameThread().catch((error) => fail({ reasonCode: 'boot-failed', detail: String(error?.message ?? error) }));
      else startWorker();
    } catch (error) {
      if (placement === 'auto') startSameThread().catch((e) => fail({ reasonCode: 'boot-failed', detail: String(e?.message ?? e) }));
      else fail({ reasonCode: 'boot-failed', detail: String(error?.message ?? error) });
    }
  };
  sendSurfaceInitial();
  if (audio) {
    import(String(audioModuleUrl)).then((api) => { audioApi = api; if (!stopped) begin(); }, (error) => fail({ reasonCode: 'boot-failed', detail: `The audio module could not load: ${error?.message ?? error}` }));
  } else {
    begin();
  }

  function sendSurfaceInitial() {
    const s = surface();
    lastSize = `${s.width}x${s.height}@${s.scale}`;
    lastSurface = s;
    if (!graphics) {
      canvas.width = s.width;
      canvas.height = s.height;
    }
  }

  return { ready, placement: () => actual, stop, linearMemoryBytes: () => highWater, audio: () => pageAudio?.host ?? null };
}
