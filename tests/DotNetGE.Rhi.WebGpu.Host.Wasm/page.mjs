// The page the driver (main.mjs) opens in headless Chromium. Query: `args=<json array of Case flags>`. The page owns the GPUDevice: it acquires one against the
// Boot Manifest (ADR 0022), starts the executor on this thread and a Worker that runs the Mono runtime, and joins them with a message port and a shared
// completion ring. Every output line is POSTed to the driver, and the exit code last.
import { acquireDevice } from '/js/boot-manifest.mjs';
import { attachExecutor, createSharedBuffers } from '/gpu/gpu-host.mjs';

const query = new URLSearchParams(location.search);
const args = JSON.parse(query.get('args') ?? '[]');
const runtimeUrl = '/fw/_framework/dotnet.js';

let chain = Promise.resolve();
const post = (path, body) => { chain = chain.then(() => fetch(path, { method: 'POST', body }).catch(() => {})); return chain; };
const log = (line) => post('/log', String(line));
const finish = async (code) => { await post('/done', String(code)); };
const fail = (message) => log(`{"event":"error","message":${JSON.stringify(message)}}`);

addEventListener('error', (e) => { fail('page error: ' + e.message); });
addEventListener('unhandledrejection', (e) => { fail('unhandled rejection: ' + (e.reason?.stack ?? e.reason)); });

// What the Backend asks of the adapter (ADR 0022 lets a build ask for more than the WebGPU defaults). The RHI Baseline promises 8 color attachments, and
// WebGPU counts an RGBA8 target as 8 bytes of its per-sample budget, so eight of them need 64 where the default limit is 32.
// texture-compression-bc is optional: the BC Cases run where the adapter has it and are skipped where it does not (the Backend advertises what the device was created with, ADR 0037).
const bootManifest = { requiredFeatures: [], optionalFeatures: ['texture-compression-bc'], minimumLimits: { maxColorAttachmentBytesPerSample: 64 } };

try {
  if (!crossOriginIsolated) throw new Error('The page is not cross-origin isolated, so a SharedArrayBuffer is unavailable.');
  const acquired = await acquireDevice(navigator.gpu, bootManifest, { onLost: (reasonCode, detail) => fail(`${reasonCode}: ${detail}`) });
  if (acquired.failure) {
    await fail(`${acquired.failure.reasonCode}: ${acquired.failure.detail}`);
    await finish(1);
  } else {
    const { device, adapter } = acquired;
    device.addEventListener?.('uncapturederror', (e) => { fail('uncaptured GPU error: ' + e.error?.message); });
    await log(`{"event":"info","message":${JSON.stringify('adapter: ' + JSON.stringify(adapter.info ? { vendor: adapter.info.vendor, architecture: adapter.info.architecture, description: adapter.info.description, device: adapter.info.device } : {}))}}`);
    const { control, ring } = createSharedBuffers();
    const { port1, port2 } = new MessageChannel();
    attachExecutor({ device, port: port1, control, ring });
    const worker = new Worker('/t/worker.mjs', { type: 'module' });
    worker.onmessage = (e) => { if ('line' in e.data) log(e.data.line); else finish(e.data.done); };
    worker.onerror = (e) => { fail('worker error: ' + e.message); finish(1); };
    worker.postMessage({ runtimeUrl, args, port: port2, control, ring, features: [...device.features] }, [port2]);
  }
} catch (error) {
  await fail(String(error?.stack ?? error));
  await finish(1);
}
