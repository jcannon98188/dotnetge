// The page of the canvas lane: it loads the published Launcher's own boot module (/dotnetge-boot.mjs) the way index.html does and keeps what the driver (main.mjs, over DevTools) reads: the Shim,
// how the boot ended, and the audio engine's probe. It draws nothing and checks nothing itself, so what the driver sees is what a player's page would show.
const query = new URLSearchParams(location.search);
const placement = query.get('placement') ?? 'worker';

const state = { shim: null, booted: false, bootError: null, memory: 0 };
globalThis.__canvas = {
  state,
  /** The audio engine's view of its output (context state, peak and RMS of the last frames), or null while there is no engine. */
  probe() {
    const host = state.shim?.audio?.() ?? null;
    return host?.probe?.() ?? host?.engine?.probe?.() ?? null;
  },
  linearMemoryBytes: () => state.shim?.linearMemoryBytes?.() ?? 0,
  placement: () => state.shim?.placement?.() ?? null,
};

try {
  const { start } = await import('/dotnetge-boot.mjs');
  state.shim = await start({ canvas: document.getElementById('game'), placement, appArgs: [], storage: 'memory', onMemory: (bytes) => { state.memory = bytes; } });
  await state.shim.ready;
  state.booted = true;
} catch (error) {
  state.bootError = `${error?.reasonCode ?? 'error'}: ${error?.message ?? error}`;
}
