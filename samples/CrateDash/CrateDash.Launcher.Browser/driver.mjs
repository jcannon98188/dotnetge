// The page of the sample game's browser lane: it loads the published Launcher's own boot module (/dotnetge-boot.mjs) the way index.html does, so everything the lane exercises is what a player's
// browser gets, and keeps what the driver (main.mjs, over DevTools) reads: the Shim, how the boot ended, and the audio engine's view of its output. It draws nothing and checks nothing itself.
const query = new URLSearchParams(location.search);
const placement = query.get('placement') ?? 'worker';

const state = { shim: null, booted: false, bootError: null, memory: 0 };

/** The audio engine's view of its output (context state, peak and RMS of the last frames), or null while there is no engine. */
function probe() {
  const host = state.shim?.audio?.() ?? null;
  return host?.probe?.() ?? host?.engine?.probe?.() ?? null;
}

// A cue lasts a tenth of a second and the engine's probe sees only the last 2048 frames (about 43 ms), so the page keeps the loudest it has heard since the driver last asked: a driver that polls over
// DevTools could otherwise look between two cues.
const heard = { peak: 0, rms: 0 };
setInterval(() => {
  const p = probe();
  if (p === null) return;
  heard.peak = Math.max(heard.peak, p.peak);
  heard.rms = Math.max(heard.rms, p.rms);
}, 5);

globalThis.__crateDash = {
  state,
  probe,
  /** The loudest peak and RMS heard since the last call. */
  takeHeard() {
    const result = { peak: heard.peak, rms: heard.rms };
    heard.peak = 0;
    heard.rms = 0;
    return result;
  },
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
