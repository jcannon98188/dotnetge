// A module Web Worker that runs the Mono runtime with the RHI Conformance Suite in it. The page posts `{ runtimeUrl, args, port, control, ring }`; every output
// line goes back as `{ line }` and the exit code as `{ done }`. The Backend's JSImport calls land in the bridge below, which sends each Frame to the executor on the
// page and blocks on the shared buffer when a Case needs the GPU's answer.
import { createWorkerBridge } from '/gpu/gpu-host.mjs';

self.onmessage = async (event) => {
  const { runtimeUrl, args, port, control, ring, features } = event.data;
  try {
    const { dotnet } = await import(runtimeUrl);
    const api = await dotnet.withApplicationArguments(...args).withModuleConfig({ out: (line) => self.postMessage({ line }), err: (line) => self.postMessage({ line: `stderr: ${line}` }) }).create();
    const bridge = createWorkerBridge({ port, control, ring });
    api.setModuleImports('dotnetge-webgpu', {
      reset: () => bridge.reset(),
      execute: (stream, arena) => bridge.execute(stream, arena),
      drain: (destination) => bridge.drain(destination),
      waitIdle: () => bridge.waitIdle(),
      features: () => features.join(','),
    });
    self.postMessage({ done: await api.runMain() });
  } catch (error) {
    self.postMessage({ line: `{"event":"error","message":${JSON.stringify(String(error?.stack ?? error))}}` });
    self.postMessage({ done: 1 });
  }
};
