// Where the engine runs and how the Backend reaches it (ADR 0006, ADR 0025). The Backend's `[JSImport]` calls land in an object with four functions:
//   open(channels)    starts a fresh engine for a new Backend (the one before is disposed) and queues the Audio Lock state it finds as the first completion
//   send(message)     hands the engine one message of audio-protocol.mjs
//   drain(dest)       copies whole completion records into dest and returns the byte count, zero when there are none
//   close()           disposes the engine
// Two placements share the engine, which must be on the thread that owns the AudioContext (the page's main thread, because WebAudio is DOM-only):
//   same thread   createSameThreadBridge: the Game and the engine are one thread; every call is a plain function call.
//   split         createWorkerBridge + attachEngine: the Game is in a Worker, and each call becomes a message to the page; completions come back as messages the
//                 Worker's event loop delivers, so a Game that waits for one must yield to its event loop (an async step or a timer), not block.
import { COMPLETION_SIZE } from './audio-protocol.mjs';
import { createAudioEngine, watchGestures } from './audio-engine.mjs';

/** The AudioContext of a page: the mix rate, and suspended by the browser until a user gesture. */
export function createPageContext(AudioContextClass = globalThis.AudioContext) {
  return new AudioContextClass({ sampleRate: 48000, latencyHint: 'interactive' });
}

/** A queue of completion records the Game drains, shared by both placements. */
export function createInbox() {
  const records = [];
  return {
    push: (record) => records.push(record),
    get length() { return records.length; },
    drain(destination) {
      let written = 0;
      while (records.length > 0 && destination.byteLength - written >= COMPLETION_SIZE) {
        destination.set(records.shift(), written);
        written += COMPLETION_SIZE;
      }
      return written;
    },
  };
}

/**
 * The engine's side of both placements: one engine at a time on one context, and the gesture watch that lifts the Audio Lock. It makes the engine for `open`,
 * hands it `receive`, and says where its completions go. `onError` receives the browser's own problems (they are not the Game's).
 */
export function createEngineHost({ context, gestureTarget, post, onError = () => {}, makeEngine = createAudioEngine }) {
  let engine = null;
  let stopWatching = null;
  const unlock = () => (engine ? engine.unlock() : context.state === 'running' ? Promise.resolve() : context.resume().catch(() => {}));
  if (gestureTarget) stopWatching = watchGestures({ target: gestureTarget, unlock, isUnlocked: () => context.state === 'running' });
  return {
    get engine() { return engine; },
    context,
    open(channels) {
      engine?.dispose();
      engine = makeEngine({ context, channels, post, onError });
    },
    receive(bytes) {
      if (!engine) { onError('A message arrived before the engine was opened.'); return; }
      engine.receive(bytes);
    },
    close() {
      engine?.dispose();
      engine = null;
    },
    dispose() {
      this.close();
      stopWatching?.();
    },
  };
}

/** The same-thread placement. */
export function createSameThreadBridge({ context, gestureTarget, onError, makeEngine }) {
  const inbox = createInbox();
  const host = createEngineHost({ context, gestureTarget, onError, makeEngine, post: (record) => inbox.push(record) });
  return {
    host,
    open: (channels) => host.open(channels),
    send: (message) => host.receive(message.slice()),
    drain: (destination) => inbox.drain(destination),
    close: () => host.close(),
  };
}

/** The Game half of the split placement (runs in a Worker). `port` reaches the page's engine. */
export function createWorkerBridge({ port }) {
  const inbox = createInbox();
  port.onmessage = (event) => {
    if (event.data?.completion) inbox.push(new Uint8Array(event.data.completion));
  };
  return {
    inbox,
    open: (channels) => port.postMessage({ open: channels }),
    send: (message) => {
      const copy = message.slice();
      port.postMessage({ message: copy.buffer }, [copy.buffer]);
    },
    drain: (destination) => inbox.drain(destination),
    close: () => port.postMessage({ close: true }),
  };
}

/** The page half of the split placement: messages from the Worker drive the engine, whose completions go back through the port. */
export function attachEngine({ context, gestureTarget, port, onError, makeEngine }) {
  const host = createEngineHost({
    context, gestureTarget, onError, makeEngine,
    post: (record) => port.postMessage({ completion: record.buffer }, [record.buffer]),
  });
  port.onmessage = (event) => {
    const data = event.data;
    if (data.open !== undefined) host.open(data.open);
    else if (data.message) host.receive(new Uint8Array(data.message));
    else if (data.close) host.close();
  };
  return host;
}

/** The functions the Backend's JSImport calls name, for a bridge: `api.setModuleImports('dotnetge-audio', moduleImports(bridge))`. */
export function moduleImports(bridge) {
  return {
    open: (channels) => bridge.open(channels),
    send: (message) => bridge.send(message),
    drain: (destination) => bridge.drain(destination),
    close: () => bridge.close(),
  };
}
