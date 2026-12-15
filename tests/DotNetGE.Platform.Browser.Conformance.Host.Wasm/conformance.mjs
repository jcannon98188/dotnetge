// Runs the Platform Layer Conformance Suite against the browser layer inside the Mono WASM runtime, with the real command-applying host code and memory
// Storage behind it. It runs on whichever thread imports it: the page's own thread (the same-thread fallback) or a Web Worker (the default placement).
import { createMemoryStorage } from '/js/storage.mjs';
import { createHostImports } from '/js/host-imports.mjs';
import { toBytes } from '/js/protocol.mjs';

/**
 * @param {{runtimeUrl: string, args: string[], log: (line: string) => void}} options
 * @returns {Promise<number>} the Case runner's exit code
 */
export async function runConformance({ runtimeUrl, args, log }) {
  const storage = createMemoryStorage();
  const { dotnet } = await import(runtimeUrl);
  const api = await dotnet.withApplicationArguments(...args).withModuleConfig({ out: log, err: (line) => log(`stderr: ${line}`) }).create();
  let exports;
  api.setModuleImports('dotnetge-host', createHostImports({ exports: () => exports, storage, send: () => {} }));
  api.setModuleImports('dotnetge-test', {
    reset: () => storage.clear(),
    storedLength: (area, name) => storage.peek(area, name)?.length ?? -1,
    storedBytes: (area, name) => toBytes(storage.peek(area, name) ?? new Uint8Array(0)),
    failNextWrite: () => storage.failNextWrite(),
  });
  const config = api.getConfig();
  const assembly = 'DotNetGE.Platform.Browser';
  exports = (await api.getAssemblyExports(assembly + '.dll')).DotNetGE.Platform.Browser.BrowserHost;
  void config;
  return await api.runMain();
}
