// A module Web Worker that runs the conformance suite (or any runner) off the page's thread. The page posts `{ run, runtimeUrl, args }`; every output line
// goes back as `{ line }` and the exit code as `{ done }`.
self.onmessage = async (event) => {
  const { run, runtimeUrl, args } = event.data;
  try {
    const module = await import(run);
    const code = await module[Object.keys(module).find((k) => typeof module[k] === 'function')]({ runtimeUrl, args, log: (line) => self.postMessage({ line }) });
    self.postMessage({ done: code });
  } catch (error) {
    self.postMessage({ line: `{"event":"error","message":${JSON.stringify(String(error?.stack ?? error))}}` });
    self.postMessage({ done: 1 });
  }
};
