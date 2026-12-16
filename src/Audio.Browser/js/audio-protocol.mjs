// The wire format between the WebAudio Backend (C#, WebAudioProtocol.cs) and the engine on the page (audio-engine.mjs). Little-endian throughout; the bytes are
// pinned by tests/DotNetGE.Audio.Cases/webaudio-wire.json, which the C# Cases and the JavaScript Cases both read.
//   add clip     20 bytes and the samples   kind 1, 3 zero bytes, clip, channels, rate, frames (int32 each), then interleaved 16-bit samples
//   remove clip  8 bytes                    kind 2, 3 zero bytes, clip
//   commands     16 bytes and 64 a command  kind 3, 3 zero bytes, count (int32), Frame time in ticks (int64), then per command: kind, flags, 2 zero bytes,
//                                           clip (int32), voice (uint64), time in ticks (int64), pitch (float32), 8 gains (float32), 4 reserved bytes
//   completion   24 bytes (engine to Game) kind, 3 zero bytes, value (int32), voice (uint64), mix frame (int64)
// Voices and ticks are BigInts: a Voice handle and a tick count do not fit a double.

export const MIX_RATE = 48000;
export const MIX_BLOCK_FRAMES = 256;
export const MAX_CHANNELS = 8;
export const TICKS_PER_SECOND = 10000000n;

export const MessageKind = Object.freeze({ addClip: 1, removeClip: 2, commands: 3 });
export const CommandKind = Object.freeze({ startVoice: 0, stopVoice: 1, updateVoice: 2, pauseAll: 3, resumeAll: 4 });
export const CommandFlags = Object.freeze({ none: 0, loop: 1 });
export const CompletionKind = Object.freeze({ voiceFinished: 0, lockChanged: 1, deviceChanged: 2 });

export const ADD_CLIP_HEADER_SIZE = 20;
export const REMOVE_CLIP_SIZE = 8;
export const COMMANDS_HEADER_SIZE = 16;
export const COMMAND_SIZE = 64;
export const COMPLETION_SIZE = 24;

/** The mix-clock frame a time in ticks falls on, rounded to the nearest frame with integer arithmetic, exactly as AudioFormat.FramesFromTicks does. */
export function framesFromTicks(ticks) {
  return Number(((BigInt(ticks) * BigInt(MIX_RATE)) + (TICKS_PER_SECOND / 2n)) / TICKS_PER_SECOND);
}

const view = (bytes) => new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);

/** Reads one message the Backend sent. Throws on a kind it does not know or on bytes that end early. */
export function decodeMessage(bytes) {
  const v = view(bytes);
  switch (bytes[0]) {
    case MessageKind.addClip: {
      if (bytes.length < ADD_CLIP_HEADER_SIZE) throw new Error(`An add-clip message is at least ${ADD_CLIP_HEADER_SIZE} bytes, not ${bytes.length}.`);
      const channels = v.getInt32(8, true);
      const frames = v.getInt32(16, true);
      const count = channels * frames;
      if (bytes.length < ADD_CLIP_HEADER_SIZE + count * 2) throw new Error(`An add-clip message of ${frames} frames of ${channels} channels needs ${ADD_CLIP_HEADER_SIZE + count * 2} bytes, not ${bytes.length}.`);
      const samples = new Int16Array(count);
      for (let i = 0; i < count; i++) samples[i] = v.getInt16(ADD_CLIP_HEADER_SIZE + i * 2, true);
      return { kind: 'addClip', clip: v.getInt32(4, true), channels, rate: v.getInt32(12, true), frames, samples };
    }
    case MessageKind.removeClip:
      if (bytes.length < REMOVE_CLIP_SIZE) throw new Error(`A remove-clip message is ${REMOVE_CLIP_SIZE} bytes, not ${bytes.length}.`);
      return { kind: 'removeClip', clip: v.getInt32(4, true) };
    case MessageKind.commands: {
      if (bytes.length < COMMANDS_HEADER_SIZE) throw new Error(`A command batch is at least ${COMMANDS_HEADER_SIZE} bytes, not ${bytes.length}.`);
      const count = v.getInt32(4, true);
      if (count < 0 || bytes.length < COMMANDS_HEADER_SIZE + count * COMMAND_SIZE) throw new Error(`A batch of ${count} commands needs ${COMMANDS_HEADER_SIZE + count * COMMAND_SIZE} bytes, not ${bytes.length}.`);
      const commands = [];
      for (let i = 0; i < count; i++) {
        const at = COMMANDS_HEADER_SIZE + i * COMMAND_SIZE;
        const gains = new Float32Array(MAX_CHANNELS);
        for (let c = 0; c < MAX_CHANNELS; c++) gains[c] = v.getFloat32(at + 28 + c * 4, true);
        commands.push({
          kind: bytes[at], flags: bytes[at + 1], clip: v.getInt32(at + 4, true), voice: v.getBigUint64(at + 8, true),
          ticks: v.getBigInt64(at + 16, true), pitch: v.getFloat32(at + 24, true), gains,
        });
      }
      return { kind: 'commands', ticks: v.getBigInt64(8, true), commands };
    }
    default:
      throw new Error(`Unknown message kind ${bytes[0]}.`);
  }
}

/** Writes an add-clip message; `samples` is an Int16Array of interleaved samples. */
export function encodeAddClip(clip, channels, rate, samples) {
  const out = new Uint8Array(ADD_CLIP_HEADER_SIZE + samples.length * 2);
  const v = view(out);
  out[0] = MessageKind.addClip;
  v.setInt32(4, clip, true);
  v.setInt32(8, channels, true);
  v.setInt32(12, rate, true);
  v.setInt32(16, samples.length / channels, true);
  for (let i = 0; i < samples.length; i++) v.setInt16(ADD_CLIP_HEADER_SIZE + i * 2, samples[i], true);
  return out;
}

export function encodeRemoveClip(clip) {
  const out = new Uint8Array(REMOVE_CLIP_SIZE);
  out[0] = MessageKind.removeClip;
  view(out).setInt32(4, clip, true);
  return out;
}

/** Writes a command batch. Each command is `{ kind, flags, clip, voice, ticks, pitch, gains }`; what it leaves out is zero. */
export function encodeCommands(commands, ticks) {
  const out = new Uint8Array(COMMANDS_HEADER_SIZE + commands.length * COMMAND_SIZE);
  const v = view(out);
  out[0] = MessageKind.commands;
  v.setInt32(4, commands.length, true);
  v.setBigInt64(8, BigInt(ticks), true);
  commands.forEach((command, i) => {
    const at = COMMANDS_HEADER_SIZE + i * COMMAND_SIZE;
    out[at] = command.kind ?? 0;
    out[at + 1] = command.flags ?? 0;
    v.setInt32(at + 4, command.clip ?? 0, true);
    v.setBigUint64(at + 8, BigInt(command.voice ?? 0), true);
    v.setBigInt64(at + 16, BigInt(command.ticks ?? 0), true);
    v.setFloat32(at + 24, command.pitch ?? 0, true);
    (command.gains ?? []).forEach((g, c) => v.setFloat32(at + 28 + c * 4, g, true));
  });
  return out;
}

/** Writes a completion record: `{ kind, value, voice, frame }`. */
export function encodeCompletion({ kind, value = 0, voice = 0n, frame = 0 }) {
  const out = new Uint8Array(COMPLETION_SIZE);
  const v = view(out);
  out[0] = kind;
  v.setInt32(4, value, true);
  v.setBigUint64(8, BigInt(voice), true);
  v.setBigInt64(16, BigInt(frame), true);
  return out;
}

/** Reads a completion record; the inverse of encodeCompletion. */
export function decodeCompletion(bytes) {
  const v = view(bytes);
  return { kind: bytes[0], value: v.getInt32(4, true), voice: v.getBigUint64(8, true), frame: Number(v.getBigInt64(16, true)) };
}
