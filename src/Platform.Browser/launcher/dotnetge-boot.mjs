// The boot module of the browser Launcher (ADR 0006, ADR 0021, ADR 0022), served beside the published application. It reads the Boot Manifest the Launcher's
// build wrote (dotnetge.boot-manifest.json, the generator's BootManifestJson) and starts the Shim, which starts the Worker Host and the Mono runtime.
// The Shim and Worker Host modules are served from ./dotnetge-browser/ and the runtime from ./_framework/, all relative to this file, so the whole
// application can sit at any URL path of a static host.
import { createShim } from './dotnetge-browser/shim.mjs';

const here = new URL('./', import.meta.url);

/**
 * Fetches the Boot Manifest of the published Launcher. Returns its JSON text, or `undefined` when the Launcher has none (a Launcher that links no
 * Backend gets no generated Requirements, so there is nothing to check against the GPU).
 */
export async function loadBootManifest(base = here) {
  const response = await fetch(new URL('dotnetge.boot-manifest.json', base), { cache: 'no-store' });
  if (response.status === 404) return undefined;
  if (!response.ok) throw new Error(`The Boot Manifest could not be fetched: HTTP ${response.status}.`);
  return response.text();
}

/** Whether the published application carries the JavaScript module `path` (relative to the application), which a Launcher gets by linking the package that ships it. */
async function hasModule(path) {
  try {
    return (await fetch(new URL(path, here), { method: 'HEAD', cache: 'no-store' })).ok;
  } catch {
    return false;
  }
}

/**
 * Starts the Game on `canvas`. Takes the options of `createShim` (`appArgs`, `placement`, `storageName`, `onMemory`, ...) and fills in the runtime URL, the
 * Boot Manifest of this application and the browser modules it carries: a Launcher with the WebGPU Backend has its Frames presented to the canvas (`graphics`), and one
 * with the WebAudio Backend is heard (`audio`). Returns the Shim; `shim.ready` settles when the Game runs or rejects with a Start-up Failure that is already on the page.
 */
export async function start({ canvas, ...options }) {
  const bootManifest = await loadBootManifest();
  const [graphics, audio] = await Promise.all([
    bootManifest === undefined ? false : hasModule('dotnetge-webgpu/worker-extension.mjs'),
    hasModule('dotnetge-audio/worker-extension.mjs'),
  ]);
  return createShim({
    runtimeUrl: new URL('_framework/dotnet.js', here).href,
    ...(bootManifest === undefined ? {} : { bootManifest }),
    graphics,
    audio,
    ...options,
    canvas,
  });
}
