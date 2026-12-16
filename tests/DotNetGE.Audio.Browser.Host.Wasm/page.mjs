// The page the driver (main.mjs) opens in headless Chromium. Query: `args=<json array of Case flags>`. The page owns the AudioContext, which the browser starts
// suspended until a user gesture: it attaches the engine to it on this thread, starts a Worker that runs the Mono runtime with the Cases, and joins them with a message
// port. Every output line is POSTed to the driver, and the exit code last. The Cases' requests of the page (`call` in worker.mjs) are answered here:
//   state      the context's state and time, and the probe of the engine's output
//   gesture    asks the driver for a trusted click, the one kind of input a browser counts as a user gesture
//   render     plays a scene on an OfflineAudioContext with the same engine and returns the samples (the reference of the equivalence Cases)
import { attachEngine, createPageContext } from '/aud/audio-host.mjs';
import { createAudioEngine } from '/aud/audio-engine.mjs';

const query = new URLSearchParams(location.search);
const args = JSON.parse(query.get('args') ?? '[]');
const runtimeUrl = '/fw/_framework/dotnet.js';

let chain = Promise.resolve();
const post = (path, body) => { chain = chain.then(() => fetch(path, { method: 'POST', body }).catch(() => {})); return chain; };
const log = (line) => post('/log', String(line));
const finish = async (code) => { await post('/done', String(code)); };
const fail = (message) => log(`{"event":"error","message":${JSON.stringify(message)}}`);

addEventListener('error', (e) => { fail('page error: ' + e.message); });
addEventListener('unhandledrejection', (e) => { fail('unhandled rejection: ' + (e.reason?.stack ?? e.reason)); });

const toBase64 = (bytes) => {
  let text = '';
  for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(text);
};
const fromBase64 = (text) => Uint8Array.from(atob(text), (c) => c.charCodeAt(0));

try {
  const context = createPageContext();
  const errors = [];
  const { port1, port2 } = new MessageChannel();
  const host = attachEngine({ context, gestureTarget: document, port: port1, onError: (message) => { errors.push(message); fail('engine error: ' + message); } });

  const handlers = {
    state: () => JSON.stringify({ state: context.state, time: context.currentTime, sampleRate: context.sampleRate, probe: host.engine?.probe() ?? null, errors }),
    gesture: async () => { await fetch('/gesture', { method: 'POST' }); return 'ok'; },
    render: async (argument) => {
      const { channels, frames, messages } = JSON.parse(argument);
      const offline = new OfflineAudioContext(channels, frames, 48000);
      const engine = createAudioEngine({ context: offline, channels, post: () => {}, onError: (message) => errors.push('offline: ' + message) });
      for (const message of messages) engine.receive(fromBase64(message));
      const rendered = await offline.startRendering();
      engine.dispose();
      const output = new Float32Array(frames * channels);
      for (let c = 0; c < channels; c++) {
        const data = rendered.getChannelData(c);
        for (let i = 0; i < frames; i++) output[i * channels + c] = data[i];
      }
      return toBase64(new Uint8Array(output.buffer));
    },
  };

  const worker = new Worker('/t/worker.mjs', { type: 'module' });
  worker.onmessage = async (e) => {
    if ('line' in e.data) { log(e.data.line); return; }
    if ('done' in e.data) { finish(e.data.done); return; }
    const { id, name, argument } = e.data.request;
    try {
      worker.postMessage({ id, result: await handlers[name](argument) });
    } catch (error) {
      worker.postMessage({ id, error: String(error?.stack ?? error) });
    }
  };
  worker.onerror = (e) => { fail('worker error: ' + e.message); finish(1); };
  worker.postMessage({ runtimeUrl, args, port: port2 }, [port2]);
  await log(`{"event":"info","message":${JSON.stringify(`audio context: ${context.state}, ${context.sampleRate} Hz`)}}`);
} catch (error) {
  await fail(String(error?.stack ?? error));
  await finish(1);
}
