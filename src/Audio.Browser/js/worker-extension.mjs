// The audio module of the browser Platform Layer (ADR 0006, ADR 0025). WebAudio is DOM-only, so the engine and its AudioContext live on the page's main thread
// whichever thread the Game runs on: the Shim calls `attachPageAudio` there, and the Worker Host calls `createAudioImports` with the port it was handed, which is
// what `api.setModuleImports('dotnetge-audio', ...)` takes. Calls become messages and completions come back as messages (see audio-host.mjs), so no
// SharedArrayBuffer and no cross-origin isolation is needed.
import { attachEngine, createPageContext, createWorkerBridge, moduleImports } from './audio-host.mjs';

/**
 * The page half. Makes the AudioContext (the browser keeps it suspended until a user gesture, the Audio Lock of ADR 0033), attaches the engine to one end of a
 * message channel and watches `gestureTarget` for the click, key or touch that lifts the lock. Returns the other end for the Worker Host, the engine host and `dispose`.
 * @param {object} o
 * @param {EventTarget} o.gestureTarget
 * @param {(message: string) => void} [o.onError]   The browser's own problems with the audio (they are not the Game's).
 * @param {typeof AudioContext} [o.AudioContextClass]
 */
export function attachPageAudio({ gestureTarget, onError, AudioContextClass }) {
  const context = createPageContext(AudioContextClass);
  const { port1, port2 } = new MessageChannel();
  const host = attachEngine({ context, gestureTarget, port: port1, onError });
  return {
    port: port2,
    host,
    context,
    dispose() {
      host.dispose();
      port1.close();
      context.close?.().catch?.(() => {});
    },
  };
}

/** The Game's half: the functions the Backend's `[JSImport]` calls name, over the port the page gave. */
export function createAudioImports({ port }) {
  return moduleImports(createWorkerBridge({ port }));
}
