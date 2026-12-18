// The page of the 3D stress demo's browser lane: it loads the published Launcher's own boot module (/dotnetge-boot.mjs) the way index.html does, so everything the lane exercises is what a player's
// browser gets, and keeps what the driver (main.mjs, over DevTools) reads: the Shim and how the boot ended. It draws nothing and checks nothing itself.
const query = new URLSearchParams(location.search);
const placement = query.get('placement') ?? 'worker';

const state = { shim: null, booted: false, bootError: null, memory: 0 };

globalThis.__stress3d = {
  state,
  linearMemoryBytes: () => state.shim?.linearMemoryBytes?.() ?? 0,
  placement: () => state.shim?.placement?.() ?? null,
};

addEventListener('error', (e) => { console.error(`page error: ${e.message}`); });
addEventListener('unhandledrejection', (e) => { console.error(`unhandled rejection: ${e.reason?.stack ?? e.reason}`); });

try {
  const { start } = await import('/dotnetge-boot.mjs');
  state.shim = await start({ canvas: document.getElementById('game'), placement, appArgs: [], storage: 'memory', onMemory: (bytes) => { state.memory = bytes; } });
  await state.shim.ready;
  state.booted = true;
} catch (error) {
  state.bootError = `${error?.reasonCode ?? 'error'}: ${error?.message ?? error}`;
}
