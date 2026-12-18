// The WebGPU module of the browser Platform Layer's Worker Host (ADR 0006, ADR 0021). The Worker Host imports this beside the executor and calls
// `createWebGpuImports` with the GPUDevice it acquired for the Boot Manifest and the canvas the Shim handed it (an OffscreenCanvas in a Worker, the page's own canvas
// on the same thread). The executor then runs in the Game's thread, so no SharedArrayBuffer and no cross-origin isolation is needed; it owns the canvas context, which
// the Game configures and binds with ConfigureSurface and BindBackbuffer stream records. The result is what `api.setModuleImports('dotnetge-webgpu', ...)` takes.
import { createExecutor } from './executor.mjs';
import { createSameThreadBridge } from './gpu-host.mjs';

/**
 * @param {object} o
 * @param {GPUDevice} o.device
 * @param {HTMLCanvasElement | OffscreenCanvas} o.canvas   The Surface the Frame's backbuffer is presented to.
 * @param {typeof createExecutor} [o.makeExecutor]         Replaceable so a Case can watch what the Game sends.
 */
export function createWebGpuImports({ device, canvas, makeExecutor = createExecutor }) {
  const bridge = createSameThreadBridge({ device, makeExecutor: (options) => makeExecutor({ ...options, canvas }) });
  return {
    reset: () => bridge.reset(),
    execute: (stream, arena) => bridge.execute(stream, arena),
    drain: (destination) => bridge.drain(destination),
    waitIdle: () => bridge.waitIdle(),
    // The Features the device was created with, comma separated: the Backend advertises these (a GPUDevice has only what was asked for and the adapter had, ADR 0040).
    features: () => [...(device.features ?? [])].join(','),
  };
}
