// The WebAudio engine of the browser Audio Backend (ADR 0025, ADR 0033): it turns the messages of audio-protocol.mjs into WebAudio nodes and reports what the
// browser did as completion records. It runs wherever the AudioContext is, which is the page's main thread (WebAudio is DOM-only), and takes the context as a
// parameter, so the same code drives an AudioContext in the browser, an OfflineAudioContext when a test renders a scene, and a fake under Node.
//
// A Voice is an AudioBufferSourceNode into one GainNode per output channel into a ChannelMergerNode; the browser mixes them on its own audio thread. The Audio
// Service has already resolved spatialisation, ducking and priority, so the engine only applies the gains, the playback rate and the loop flag, and smooths a
// gain change with a linear ramp across one mix block (256 frames), as every Backend does.
//
// Time: a command carries the time of its Frame in ticks, and a Voice start carries its own. A start that is later than its Frame's time by some frames begins
// that many frames after the context's current time; a start at the Frame's time begins at once. The Audio Service's clock and the context's clock both stand
// still while the context is suspended, so a lock needs no adjustment.
//
// The Audio Lock: an AudioContext starts suspended until a user gesture. Whenever the context is not running, and the engine did not suspend it itself for a
// pause-all, the engine says so with a lock-changed completion, and says so again when the context runs.
import {
  CommandFlags, CommandKind, CompletionKind, MAX_CHANNELS, MIX_BLOCK_FRAMES, MIX_RATE, decodeMessage, encodeCompletion, framesFromTicks,
} from './audio-protocol.mjs';

/**
 * @param {object} options
 * @param {AudioContext | OfflineAudioContext} options.context the context to play on
 * @param {number} options.channels the number of output channels of the layout
 * @param {(record: Uint8Array) => void} options.post receives each completion record
 * @param {(message: string) => void} [options.onError] receives what went wrong with a message or a clip (the browser's own errors are not the Game's)
 * @param {number} [options.maxVoices] the most Voices at once; a start past it finishes at once without playing, as in the Software Backend
 */
export function createAudioEngine({ context, channels, post, onError = () => {}, maxVoices = 128 }) {
  if (!(channels >= 1 && channels <= MAX_CHANNELS)) throw new RangeError(`An engine mixes 1 to ${MAX_CHANNELS} channels, not ${channels}.`);
  const offline = typeof context.startRendering === 'function';
  const clips = new Map();
  const voices = new Map();
  let paused = false;
  let resumingFromPause = false;
  let pausedWhileRunning = false;
  let reportedLock = false;
  let disposed = false;

  const merger = context.createChannelMerger(channels);
  const master = context.createGain();
  const analyser = context.createAnalyser();
  analyser.fftSize = 2048;
  master.channelInterpretation = 'discrete';
  merger.connect(master);
  master.connect(analyser);
  analyser.connect(context.destination);
  if (!offline && context.destination.maxChannelCount >= channels) {
    context.destination.channelCount = channels;
    context.destination.channelCountMode = 'explicit';
    context.destination.channelInterpretation = 'discrete';
  }

  const frameNow = () => Math.round(context.currentTime * MIX_RATE);
  const emit = (kind, { value = 0, voice = 0n } = {}) => post(encodeCompletion({ kind, value, voice, frame: frameNow() }));
  const isLocked = () => !paused && !resumingFromPause && context.state !== 'running';

  function reportLock() {
    if (disposed) return;
    const locked = isLocked();
    if (locked === reportedLock) return;
    reportedLock = locked;
    emit(CompletionKind.lockChanged, { value: locked ? 1 : 0 });
  }

  const onState = () => reportLock();
  context.addEventListener?.('statechange', onState);
  reportLock();

  function route(source, buffer, gains) {
    const nodes = [];
    const gainNodes = [];
    const gainTo = (g, from, output, input, outputChannel) => {
      const node = context.createGain();
      node.gain.value = g;
      if (from.numberOfOutputs > 1) from.connect(node, output, input);
      else from.connect(node);
      node.connect(merger, 0, outputChannel);
      nodes.push(node);
      gainNodes.push(node);
      return node;
    };
    if (buffer.numberOfChannels === 1) {
      for (let c = 0; c < channels; c++) gainTo(gains[c], source, 0, 0, c);
    } else if (channels === 1) {
      // Stereo into one channel is the mean of the two, which the speakers downmix of a mono input is.
      const node = gainTo(gains[0], source, 0, 0, 0);
      node.channelCount = 1;
      node.channelCountMode = 'explicit';
      node.channelInterpretation = 'speakers';
    } else {
      const splitter = context.createChannelSplitter(2);
      source.connect(splitter);
      nodes.push(splitter);
      for (let c = 0; c < 2; c++) gainTo(gains[c], splitter, c, 0, c);
    }
    return { nodes, gainNodes };
  }

  function release(voice) {
    voices.delete(voice.id);
    try { voice.source.disconnect(); } catch { /* already disconnected */ }
    for (const node of voice.nodes) {
      try { node.disconnect(); } catch { /* already disconnected */ }
    }
  }

  function startVoice(command, batchFrame) {
    const clip = clips.get(command.clip);
    if (!clip) return; // an unknown clip plays nothing, with no completion, as in the managed mixer
    const old = voices.get(command.voice);
    if (old) stopVoice(command.voice);
    if (clip.empty) {
      emit(CompletionKind.voiceFinished, { voice: command.voice });
      return;
    }
    if (voices.size >= maxVoices) {
      emit(CompletionKind.voiceFinished, { voice: command.voice });
      return;
    }
    const source = context.createBufferSource();
    source.buffer = clip.buffer;
    source.loop = (command.flags & CommandFlags.loop) !== 0;
    source.playbackRate.value = command.pitch > 0 ? command.pitch : 1;
    const { nodes, gainNodes } = route(source, clip.buffer, command.gains);
    const voice = { id: command.voice, source, nodes, gainNodes, loop: source.loop };
    voices.set(command.voice, voice);
    source.onended = () => {
      if (voices.get(voice.id) !== voice) return;
      release(voice);
      emit(CompletionKind.voiceFinished, { voice: voice.id });
    };
    const delay = Math.max(0, framesFromTicks(command.ticks) - batchFrame);
    source.start(context.currentTime + delay / MIX_RATE);
  }

  function stopVoice(id) {
    const voice = voices.get(id);
    if (!voice) return;
    voice.source.onended = null;
    try { voice.source.stop(); } catch { /* never started, or already stopped */ }
    release(voice);
  }

  function updateVoice(command) {
    const voice = voices.get(command.voice);
    if (!voice) return;
    const now = context.currentTime;
    if (command.pitch > 0) voice.source.playbackRate.setValueAtTime(command.pitch, now);
    voice.gainNodes.forEach((node, i) => {
      // The gain nodes are in the order of the output channels they feed (one for a stereo clip into a single channel, two for a stereo clip into more).
      const target = command.gains[i];
      const param = node.gain;
      param.cancelScheduledValues(now);
      param.setValueAtTime(param.value, now);
      param.linearRampToValueAtTime(target, now + MIX_BLOCK_FRAMES / MIX_RATE);
    });
  }

  function pauseAll() {
    if (paused) return;
    paused = true;
    pausedWhileRunning = context.state === 'running';
    if (!offline && pausedWhileRunning) context.suspend().catch((e) => onError(`pause-all: ${e?.message ?? e}`));
    reportLock();
  }

  function resumeAll() {
    if (!paused) return;
    paused = false;
    if (!offline && pausedWhileRunning) {
      // The context ran before the pause, so it may resume without a gesture; until it has, the engine is not locked, only resuming.
      resumingFromPause = true;
      const settle = () => { resumingFromPause = false; reportLock(); };
      context.resume().then(settle, (e) => { onError(`resume-all: ${e?.message ?? e}`); settle(); });
    } else {
      reportLock();
    }
  }

  function addClip(message) {
    if (message.frames === 0) {
      clips.set(message.clip, { empty: true });
      return;
    }
    const buffer = context.createBuffer(message.channels, message.frames, message.rate);
    for (let c = 0; c < message.channels; c++) {
      const data = buffer.getChannelData(c);
      for (let i = 0; i < message.frames; i++) data[i] = message.samples[i * message.channels + c] / 32768;
    }
    clips.set(message.clip, { buffer });
  }

  return {
    /** Handles one message of the wire format. A message that cannot be handled is reported through onError and does not stop the engine. */
    receive(bytes) {
      if (disposed) return;
      try {
        const message = decodeMessage(bytes);
        switch (message.kind) {
          case 'addClip': addClip(message); break;
          case 'removeClip': clips.delete(message.clip); break;
          case 'commands': {
            const batchFrame = framesFromTicks(message.ticks);
            for (const command of message.commands) {
              switch (command.kind) {
                case CommandKind.startVoice: startVoice(command, batchFrame); break;
                case CommandKind.stopVoice: stopVoice(command.voice); break;
                case CommandKind.updateVoice: updateVoice(command); break;
                case CommandKind.pauseAll: pauseAll(); break;
                case CommandKind.resumeAll: resumeAll(); break;
                default: onError(`Unknown command kind ${command.kind}.`);
              }
            }
            break;
          }
        }
      } catch (error) {
        onError(String(error?.message ?? error));
      }
    },

    /** Asks the browser to run the context, which it allows only after a user gesture. The gesture watcher calls this; it does nothing while the engine itself has the context paused. */
    unlock() {
      if (disposed || offline || paused || resumingFromPause || context.state === 'running') return Promise.resolve();
      return context.resume().catch(() => {});
    },

    /** What the output is doing now: the context's state and time, and the peak and root mean square of the last 2048 frames that reached the destination. */
    probe() {
      const data = new Float32Array(analyser.fftSize);
      analyser.getFloatTimeDomainData(data);
      let peak = 0;
      let sum = 0;
      for (const sample of data) {
        peak = Math.max(peak, Math.abs(sample));
        sum += sample * sample;
      }
      return { state: context.state, time: context.currentTime, peak, rms: Math.sqrt(sum / data.length), voices: voices.size, clips: clips.size, locked: isLocked() };
    },

    get locked() { return isLocked(); },
    get voiceCount() { return voices.size; },
    get clipCount() { return clips.size; },

    /** Stops every Voice and lets go of the nodes; the context stays, because the page owns it. */
    dispose() {
      if (disposed) return;
      for (const id of [...voices.keys()]) stopVoice(id);
      disposed = true;
      context.removeEventListener?.('statechange', onState);
      for (const node of [merger, master, analyser]) {
        try { node.disconnect(); } catch { /* already disconnected */ }
      }
    },
  };
}

/** The events a browser counts as a user gesture that may start audio. */
export const GESTURE_EVENTS = Object.freeze(['pointerdown', 'pointerup', 'mousedown', 'mouseup', 'touchend', 'keydown', 'click']);

/**
 * Listens on `target` for the first gesture and calls `unlock` on it, until `isUnlocked()` says the context runs. This is the one place the engine's lock is lifted:
 * the same gesture fullscreen and pointer lock need (ADR 0016), watched here because the Platform Shim does not yet share it. Returns a function that stops listening.
 */
export function watchGestures({ target, unlock, isUnlocked, events = GESTURE_EVENTS }) {
  const stop = () => { for (const name of events) target.removeEventListener(name, handler, true); };
  const handler = () => {
    if (isUnlocked()) { stop(); return; }
    Promise.resolve(unlock()).then(() => { if (isUnlocked()) stop(); });
  };
  for (const name of events) target.addEventListener(name, handler, { capture: true, passive: true });
  return stop;
}
