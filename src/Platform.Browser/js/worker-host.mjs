// The Worker Host (ADR 0006, ADR 0021): the JavaScript that sits beside the Mono WASM runtime. It runs in a Web Worker, or on the page's own thread when
// the Shim falls back to the same-thread placement, and it is the same code either way. It answers the Shim's versioned handshake, boots the runtime
// (which starts the Game and tells it the versions it speaks), posts each Shim message to the layer as it arrives, calls the layer's Frame from the
// animation-frame timer, applies the Platform Commands the layer sends back and answers its Storage commands.
import { INTERFACE_VERSION, PROTOCOL_VERSION, ReasonCode, encodeSurface, toBytes } from './protocol.mjs';
import { createHostImports } from './host-imports.mjs';
import { parseBootManifest, requestAdapter } from './boot-manifest.mjs';
import { createIndexedDbStorage, createMemoryStorage } from './storage.mjs';

/** Loads dotnet.js from `runtimeUrl`, starts the application with `args` and returns the layer's exports and a function that runs Main. */
export async function loadDotnetRuntime({ runtimeUrl, args = [], imports, log }) {
  const { dotnet } = await import(runtimeUrl);
  const api = await dotnet.withApplicationArguments(...args).withModuleConfig({ out: (l) => log('info', l), err: (l) => log('error', l) }).create();
  api.setModuleImports('dotnetge-host', imports);
  const exports = (await api.getAssemblyExports('DotNetGE.Platform.Browser.dll')).DotNetGE.Platform.Browser.BrowserHost;
  // The size of the WebAssembly linear memory (ADR 0006's budget): the runtime's heap view is as long as the memory is.
  const memoryBytes = () => api.Module?.HEAPU8?.byteLength ?? 0;
  return { exports, run: () => api.runMain(), memoryBytes };
}

/** The animation-frame timer: `requestAnimationFrame` where the global scope has one, a 16 ms timer where it does not (a worker in some browsers). */
export function defaultScheduler() {
  if (typeof globalThis.requestAnimationFrame === 'function') {
    return { request: (callback) => globalThis.requestAnimationFrame(callback), cancel: (handle) => globalThis.cancelAnimationFrame(handle) };
  }
  return { request: (callback) => setTimeout(() => callback(performance.now()), 16), cancel: (handle) => clearTimeout(handle) };
}

/**
 * @param {object} o
 * @param {(message: object) => void} o.post   Sends a control message to the Shim.
 * @param {typeof loadDotnetRuntime} [o.loadRuntime]   Replaceable so the handshake can be exercised without a runtime.
 * @param {{request: Function, cancel: Function}} [o.scheduler]
 * @param {(init: object) => object} [o.createStorage]  Chooses the Storage from the init message.
 * @param {(manifest: object) => Promise<{adapter?: object, failure?: {reasonCode: string, detail: string}}>} [o.checkGpu]  Compares a Boot Manifest with the adapter (default: `navigator.gpu`).
 */
export function createWorkerHost({ post, loadRuntime = loadDotnetRuntime, scheduler = defaultScheduler(), createStorage = defaultStorage, checkGpu = defaultCheckGpu }) {
  let exports = null;
  let running = false;
  let handle = 0;
  let started = false;
  let readyInfo = null;
  let memoryBytes = () => 0;
  let announcedMemory = -1;

  /** Tells the Shim the size of the runtime's linear memory when it has changed since the last announcement (it only ever grows). */
  const announceMemory = () => {
    const bytes = memoryBytes();
    if (bytes > 0 && bytes !== announcedMemory) {
      announcedMemory = bytes;
      post({ type: 'memory', bytes });
    }
  };

  const failed = (reasonCode, detail) => { running = false; post({ type: 'failed', reasonCode, detail }); };
  const log = (level, text) => post({ type: 'log', level, text });

  function loop(timestamp) {
    if (!running) return;
    try {
      exports.Frame(timestamp);
    } catch (error) {
      failed(ReasonCode.bootFailed, `The Game stopped: ${error?.message ?? error}`);
      return;
    }
    announceMemory();
    if (running) handle = scheduler.request(loop);
  }

  async function init(message) {
    if (started) { failed(ReasonCode.bootFailed, 'A second init message arrived.'); return; }
    started = true;
    if (message.protocol !== PROTOCOL_VERSION) {
      failed(ReasonCode.versionMismatch, `Browser protocol: this build speaks version ${PROTOCOL_VERSION}, found version ${message.protocol}.`);
      return;
    }
    if (message.interfaceVersion !== INTERFACE_VERSION) {
      failed(ReasonCode.versionMismatch, `Platform Layer interface: this build speaks version ${INTERFACE_VERSION}, found version ${message.interfaceVersion}.`);
      return;
    }
    if (message.bootManifest !== undefined) {
      const parsed = parseBootManifest(message.bootManifest);
      const found = parsed.failure ? parsed : await checkGpu(parsed.manifest);
      if (found.failure) { failed(found.failure.reasonCode, found.failure.detail); return; }
    }
    const storage = createStorage(message);
    const imports = createHostImports({
      exports: () => exports,
      storage,
      send: (m) => { if (m.type === 'quit') running = false; post(m); },
      onReady: (interfaceVersion, protocolVersion) => { readyInfo = { interfaceVersion, protocolVersion }; },
      onFail: (reasonCode, detail) => failed(reasonCode, detail),
    });
    try {
      const runtime = await loadRuntime({ runtimeUrl: message.runtimeUrl, args: message.appArgs ?? [], imports, log });
      exports = runtime.exports;
      memoryBytes = runtime.memoryBytes ?? memoryBytes;
      await runtime.run();
    } catch (error) {
      failed(ReasonCode.bootFailed, `The runtime did not start: ${error?.message ?? error}`);
      return;
    }
    if (readyInfo === null) { failed(ReasonCode.bootFailed, 'The runtime started but no Game announced itself.'); return; }
    if (exports.ProtocolVersion() !== PROTOCOL_VERSION || readyInfo.protocolVersion !== PROTOCOL_VERSION) {
      failed(ReasonCode.versionMismatch, `Browser protocol: this host speaks version ${PROTOCOL_VERSION}, the runtime speaks version ${exports.ProtocolVersion()}.`);
      return;
    }
    if (exports.InterfaceVersion() !== INTERFACE_VERSION || readyInfo.interfaceVersion !== INTERFACE_VERSION) {
      failed(ReasonCode.versionMismatch, `Platform Layer interface: this host speaks version ${INTERFACE_VERSION}, the runtime speaks version ${exports.InterfaceVersion()}.`);
      return;
    }
    const surface = message.surface ?? { width: 0, height: 0, scale: 1 };
    exports.Post(new Uint8Array(encodeSurface(surface.width, surface.height, surface.scale)));
    running = true;
    post({ type: 'ready', protocol: PROTOCOL_VERSION, interfaceVersion: INTERFACE_VERSION });
    announceMemory();
    handle = scheduler.request(loop);
  }

  return {
    /** Takes one message from the Shim: the init object, or a binary message to post to the layer. */
    receive(message) {
      if (message instanceof ArrayBuffer || ArrayBuffer.isView(message)) {
        if (exports === null || !running && readyInfo === null) return;
        const bytes = toBytes(message);
        if (!exports.Post(bytes)) log('warn', 'The layer refused a message from the Shim.');
        return;
      }
      if (message?.type === 'init') return init(message);
      log('warn', `Ignored a message of unknown type '${message?.type}'.`);
    },
    /** Stops the frame loop. */
    stop() { running = false; if (handle) scheduler.cancel(handle); },
    get running() { return running; },
  };
}

/** ADR 0022: the Boot Manifest is checked against the adapter before the page asks for a device. */
function defaultCheckGpu(manifest) {
  return requestAdapter(globalThis.navigator?.gpu, manifest);
}

function defaultStorage(init) {
  if (init.storage === 'memory' || typeof indexedDB === 'undefined') return createMemoryStorage();
  return createIndexedDbStorage(init.storageName ?? 'dotnetge');
}
