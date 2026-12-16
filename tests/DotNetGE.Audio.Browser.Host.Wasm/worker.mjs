// A module Web Worker that runs the Mono runtime with the WebAudio Backend's Cases in it. The page posts `{ runtimeUrl, args, port }`; every output line goes back as
// `{ line }` and the exit code as `{ done }`. The Backend's JSImport calls land in the bridge below, which sends each message to the engine on the page's main thread
// and holds the completions it answers with. The Cases also ask the page for things only it can do (a user gesture, a probe of the output, an offline render) through
// `dotnetge-audio-test.call`, which posts a request and resolves with the page's reply.
import { createWorkerBridge, moduleImports } from '/aud/audio-host.mjs';

self.onmessage = async (event) => {
  const { runtimeUrl, args, port } = event.data;
  try {
    const { dotnet } = await import(runtimeUrl);
    const api = await dotnet.withApplicationArguments(...args).withModuleConfig({ out: (line) => self.postMessage({ line }), err: (line) => self.postMessage({ line: `stderr: ${line}` }) }).create();

    const bridge = createWorkerBridge({ port });
    const pending = new Map();
    let next = 0;
    // The bridge owns the port's onmessage for completions; requests and their replies travel on the worker's own channel to the page.
    self.onmessage = (reply) => {
      const { id, result, error } = reply.data;
      const request = pending.get(id);
      pending.delete(id);
      if (error) request?.reject(new Error(error));
      else request?.resolve(result);
    };
    api.setModuleImports('dotnetge-audio', moduleImports(bridge));
    api.setModuleImports('dotnetge-audio-test', {
      call: (name, argument) => new Promise((resolve, reject) => {
        const id = next++;
        pending.set(id, { resolve, reject });
        self.postMessage({ request: { id, name, argument } });
      }),
    });
    self.postMessage({ done: await api.runMain() });
  } catch (error) {
    self.postMessage({ line: `{"event":"error","message":${JSON.stringify(String(error?.stack ?? error))}}` });
    self.postMessage({ done: 1 });
  }
};
