// A fake AudioContext for the engine's own Cases under Node: it keeps the graph the engine builds and every call it makes, and lets a Case move the context's state
// and end a source by hand, as the browser would. What a real WebAudio does with the graph is the job of the Chromium suite.

class FakeParam {
  constructor(value = 1) {
    this.value = value;
    this.calls = [];
  }

  setValueAtTime(value, time) { this.calls.push(['setValueAtTime', value, time]); this.value = value; return this; }
  linearRampToValueAtTime(value, time) { this.calls.push(['linearRampToValueAtTime', value, time]); return this; }
  cancelScheduledValues(time) { this.calls.push(['cancelScheduledValues', time]); return this; }
}

class FakeNode {
  constructor(kind, context, extra = {}) {
    this.kind = kind;
    this.context = context;
    this.connections = [];
    this.disconnected = 0;
    this.numberOfOutputs = kind === 'splitter' ? extra.outputs : 1;
    Object.assign(this, extra);
  }

  connect(to, output = 0, input = 0) {
    this.connections.push({ to, output, input });
    return to;
  }

  disconnect() { this.disconnected++; }
}

class FakeBuffer {
  constructor(channels, length, sampleRate) {
    this.numberOfChannels = channels;
    this.length = length;
    this.sampleRate = sampleRate;
    this.data = Array.from({ length: channels }, () => new Float32Array(length));
  }

  getChannelData(channel) { return this.data[channel]; }
}

export class FakeAudioContext {
  constructor({ state = 'suspended' } = {}) {
    this.state = state;
    this.currentTime = 0;
    this.listeners = new Set();
    this.sources = [];
    this.gains = [];
    this.splitters = [];
    this.mergers = [];
    this.suspends = 0;
    this.resumes = 0;
    this.resumeResult = 'resolve';
    this.destination = new FakeNode('destination', this, { maxChannelCount: 2, channelCount: 2 });
  }

  addEventListener(name, fn) { if (name === 'statechange') this.listeners.add(fn); }
  removeEventListener(name, fn) { if (name === 'statechange') this.listeners.delete(fn); }
  get listenerCount() { return this.listeners.size; }

  /** Moves the context to `state` and tells the listeners, as the browser does. */
  setState(state) {
    this.state = state;
    for (const fn of [...this.listeners]) fn({ type: 'statechange' });
  }

  async suspend() { this.suspends++; this.setState('suspended'); }

  resume() {
    this.resumes++;
    if (this.resumeResult === 'reject') return Promise.reject(new Error('not allowed'));
    if (this.resumeResult === 'pending') return new Promise(() => {});
    this.setState('running');
    return Promise.resolve();
  }

  createBuffer(channels, length, sampleRate) { return new FakeBuffer(channels, length, sampleRate); }

  createGain() {
    const node = new FakeNode('gain', this, { gain: new FakeParam(1), channelCount: 2, channelCountMode: 'max', channelInterpretation: 'speakers' });
    this.gains.push(node);
    return node;
  }

  createChannelMerger(inputs) {
    const node = new FakeNode('merger', this, { inputs });
    this.mergers.push(node);
    return node;
  }

  createChannelSplitter(outputs) {
    const node = new FakeNode('splitter', this, { outputs });
    this.splitters.push(node);
    return node;
  }

  createAnalyser() {
    return new FakeNode('analyser', this, {
      fftSize: 2048,
      samples: null,
      getFloatTimeDomainData(target) { if (this.samples) target.set(this.samples.subarray(0, target.length)); },
    });
  }

  createBufferSource() {
    const context = this;
    const source = new FakeNode('source', this, {
      buffer: null,
      loop: false,
      playbackRate: new FakeParam(1),
      startedAt: null,
      stopped: 0,
      onended: null,
      start(when) { this.startedAt = when; },
      stop() { this.stopped++; },
      /** The browser's `ended` event: the source reached the end of its buffer. */
      end() { this.onended?.({ type: 'ended' }); },
    });
    context.sources.push(source);
    return source;
  }
}

/** An object that stands in for the page's `document`: it keeps listeners by event name and lets a Case dispatch. */
export class FakeEventTarget {
  constructor() { this.listeners = new Map(); }

  addEventListener(name, fn) { (this.listeners.get(name) ?? this.listeners.set(name, new Set()).get(name)).add(fn); }
  removeEventListener(name, fn) { this.listeners.get(name)?.delete(fn); }
  count() { let n = 0; for (const set of this.listeners.values()) n += set.size; return n; }
  dispatch(name) { for (const fn of [...(this.listeners.get(name) ?? [])]) fn({ type: name }); }
}

/** A pair of ports that deliver a message to the other end at once; `transferred` counts what was passed as a transfer. */
export function createFakePorts() {
  const make = () => ({ onmessage: null, sent: [], other: null, postMessage(data, transfer = []) { this.sent.push({ data, transfer }); this.other.onmessage?.({ data }); } });
  const a = make();
  const b = make();
  a.other = b;
  b.other = a;
  return [a, b];
}
