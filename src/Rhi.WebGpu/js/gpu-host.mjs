// Where the executor runs and how the Backend reaches it (ADR 0006, ADR 0021). The Backend's `[JSImport]` calls land in an object with four functions:
//   reset()                  starts a fresh executor (empty handle tables) for a new Backend
//   execute(stream, arena)   hands one Frame's Command Stream and upload arena to the executor
//   drain(destination)       copies whole Completion Records into destination and returns the byte count, or minus the size the next record needs
//   waitIdle()               blocks until the executor and the GPU have answered everything sent (false when this placement cannot block)
// Two placements share the executor:
//   same thread   createSameThreadBridge: the Game and the executor are one thread; nothing can block, so pipelines become ready a Frame or more later.
//   split         createWorkerBridge + attachExecutor: the Game is in a Worker that may block on a shared buffer, the executor and the GPU are on the page's main thread.
// The shared buffer holds a control block and a ring of Completion Records (a single writer on the page, a single reader in the Worker).
import { createExecutor } from './executor.mjs';
import { error as errorRecord } from './completions.mjs';

export const RING_BYTES = 1 << 22;
export const CONTROL_WORDS = 4;
const IDLE = 0; // the sequence number of the last message the executor has fully answered
const HEAD = 1; // total bytes the executor has written to the ring (wrapping u32)
const TAIL = 2; // total bytes the Game has read from it (wrapping u32)

/** The buffers the two halves of the split placement share. The ring size must be a power of two (the byte counters wrap at 2^32). */
export function createSharedBuffers(ringBytes = RING_BYTES) {
  return { control: new SharedArrayBuffer(CONTROL_WORDS * 4), ring: new SharedArrayBuffer(ringBytes) };
}

/** A queue of completion bytes the Game drains, shared by the same-thread placement and the tests. */
function createInbox() {
  let chunks = [];
  return {
    push: (record) => chunks.push(record),
    drain(destination) {
      let written = 0;
      while (chunks.length > 0) {
        const next = chunks[0];
        if (next.length > destination.byteLength - written) return written === 0 ? -next.length : written;
        destination.set(next, written);
        written += next.length;
        chunks.shift();
      }
      return written;
    },
  };
}

/** The same-thread placement: execute runs the executor at once; waitIdle cannot block. */
export function createSameThreadBridge({ device, makeExecutor = createExecutor }) {
  let inbox = createInbox();
  let executor = null;
  const bridge = {
    get executor() { return executor; },
    reset() {
      const mine = (inbox = createInbox());
      executor = makeExecutor({ device, post: (record) => { if (inbox === mine) mine.push(record); } });
    },
    execute: (stream, arena) => { executor.execute(stream.slice(), arena.slice()); },
    drain: (destination) => inbox.drain(destination),
    waitIdle: () => false,
  };
  bridge.reset();
  return bridge;
}

/** The Game half of the split placement (runs in a Worker, so it may call Atomics.wait). `port` reaches the page's executor. */
export function createWorkerBridge({ port, control, ring, timeoutMs = 30000 }) {
  const ctl = new Int32Array(control);
  const bytes = new Uint8Array(ring);
  const words = new DataView(ring);
  const capacity = ring.byteLength;
  let sent = 0;
  let tail = 0;
  const send = (message, transfer) => {
    sent++;
    port.postMessage({ seq: sent, ...message }, transfer);
  };
  const bridge = {
    reset() {
      if (sent > 0) {
        bridge.waitIdle();
        tail = Atomics.load(ctl, HEAD) >>> 0; // nothing the old executor said matters to the new Backend
        Atomics.store(ctl, TAIL, tail | 0);
      }
      send({ reset: true });
    },
    execute(stream, arena) {
      const frame = stream.slice();
      const upload = arena.slice();
      send({ stream: frame.buffer, arena: upload.buffer }, [frame.buffer, upload.buffer]);
    },
    drain(destination) {
      const head = Atomics.load(ctl, HEAD) >>> 0;
      let available = (head - tail) >>> 0;
      let written = 0;
      while (available - written >= 4) {
        const at = (tail + written) % capacity;
        const size = (words.getUint32(at, true) >>> 16) * 4;
        if (size > destination.byteLength - written) {
          if (written === 0) return -size;
          break;
        }
        const first = Math.min(size, capacity - at);
        destination.set(bytes.subarray(at, at + first), written);
        if (first < size) destination.set(bytes.subarray(0, size - first), written + first);
        written += size;
      }
      tail = (tail + written) >>> 0;
      Atomics.store(ctl, TAIL, tail | 0);
      return written;
    },
    waitIdle() {
      const deadline = Date.now() + timeoutMs;
      for (;;) {
        const idle = Atomics.load(ctl, IDLE);
        if (idle === sent) return true;
        if (Date.now() > deadline) throw new Error(`Timed out waiting for the GPU: sent ${sent} messages, the executor answered ${idle}.`);
        Atomics.wait(ctl, IDLE, idle, 100);
      }
    },
  };
  return bridge;
}

/**
 * The executor half of the split placement (runs on the page's main thread, which owns the GPU). Each message from the Worker is one Frame stream; Completion
 * Records go into the shared ring, waiting for room when the Worker is behind.
 */
export function attachExecutor({ device, port, control, ring, makeExecutor = createExecutor }) {
  const ctl = new Int32Array(control);
  const bytes = new Uint8Array(ring);
  const capacity = ring.byteLength;
  let head = 0;
  let handled = 0;
  const outbox = [];
  let retry = 0;
  let executor = null;
  let generation = 0;

  const publishIdle = () => {
    if ((executor === null || executor.pending === 0) && outbox.length === 0) {
      Atomics.store(ctl, IDLE, handled);
      Atomics.notify(ctl, IDLE);
    }
  };

  const flush = () => {
    while (outbox.length > 0) {
      const record = outbox[0];
      if (record.length > capacity) {
        outbox[0] = errorRecord(`A ${record.length} byte Completion Record does not fit the ${capacity} byte ring.`);
        continue;
      }
      const free = capacity - ((head - (Atomics.load(ctl, TAIL) >>> 0)) >>> 0);
      if (free < record.length) {
        if (retry === 0) retry = setTimeout(() => { retry = 0; flush(); }, 1);
        return;
      }
      const at = head % capacity;
      const first = Math.min(record.length, capacity - at);
      bytes.set(record.subarray(0, first), at);
      if (first < record.length) bytes.set(record.subarray(first), 0);
      head = (head + record.length) >>> 0;
      Atomics.store(ctl, HEAD, head | 0);
      outbox.shift();
    }
    publishIdle();
  };

  const start = () => {
    const mine = ++generation;
    executor = makeExecutor({ device, post: (record) => { if (generation === mine) { outbox.push(record); flush(); } }, onIdle: publishIdle });
  };
  port.onmessage = (event) => {
    const { seq, stream, arena, reset } = event.data;
    if (reset) start();
    else executor.execute(new Uint8Array(stream), new Uint8Array(arena));
    handled = seq;
    flush();
    publishIdle();
  };
  start();
  return { get executor() { return executor; } };
}
