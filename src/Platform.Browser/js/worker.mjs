// The entry point of the Worker Host's Web Worker: `new Worker(url, { type: 'module' })` from the Shim. Messages from the Shim go straight to the host.
import { createWorkerHost } from './worker-host.mjs';

const host = createWorkerHost({ post: (message) => self.postMessage(message) });
self.onmessage = (event) => { host.receive(event.data); };
