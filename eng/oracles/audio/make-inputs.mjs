// Makes the compressed audio inputs of the FLAC and Vorbis decoder Cases (ticket engine-v1-build/46, ADR 0025, ADR 0020).
//
// Usage: node eng/oracles/audio/make-inputs.mjs <ffmpeg>   (the pinned ffmpeg Oracle: eng/oracles/.cache/ffmpeg/ffmpeg[.exe])
//
// A deterministic synthetic source (tones, a noise burst, silence, clipping, an impulse) is written as 16-bit WAV in a temporary directory, then
// encoded by ffmpeg's FLAC encoder (libFLAC-compatible bitstream) and libvorbis encoder into tests/recordings/audio/. The sources are not kept:
// the recorded decoder output of a FLAC input is the source, bit for bit, and the Vorbis decoders are compared with each other.
// Only the encoded inputs are committed. The recorded outputs come from `oracles record` (eng/oracles/recordings.json), never from this script.

import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ffmpeg = process.argv[2];
if (!ffmpeg) {
  console.error('usage: node make-inputs.mjs <ffmpeg>');
  process.exit(2);
}

const here = dirname(fileURLToPath(import.meta.url));
const outDir = resolve(here, '../../../tests/recordings/audio');
mkdirSync(outDir, { recursive: true });
const work = mkdtempSync(join(tmpdir(), 'dnge-audio-'));

function prng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// kind: 'music' (tones, a noise burst, silence, clipping and an impulse), 'noise' (full-scale white noise, which FLAC can only store verbatim).
function synth({ rate, channels, frames, kind, seed }) {
  const rnd = prng(seed);
  const data = new Int16Array(frames * channels);
  for (let i = 0; i < frames; i++) {
    const t = i / rate;
    for (let c = 0; c < channels; c++) {
      let v;
      if (kind === 'noise') {
        v = (rnd() * 2 - 1) * 32767;
      } else {
        v = 9000 * Math.sin(2 * Math.PI * 440 * t) + 5000 * Math.sin(2 * Math.PI * (1330 + 90 * c) * t) + 1800 * Math.sin(2 * Math.PI * 5200 * t + c);
        if (i > frames * 0.45 && i < frames * 0.55) v += (rnd() * 2 - 1) * 6000; // a noise burst
        if (i > frames * 0.62 && i < frames * 0.72) v = 0; // digital silence (a constant subframe)
        if (i > frames * 0.8 && i < frames * 0.84) v = Math.max(-32768, Math.min(32767, v * 4)); // clipping
        if (i === Math.floor(frames * 0.9)) v = 32767; // an impulse
      }
      data[i * channels + c] = Math.max(-32768, Math.min(32767, Math.round(v)));
    }
  }
  return data;
}

function wav({ rate, channels }, samples) {
  const bytes = samples.length * 2;
  const buf = Buffer.alloc(44 + bytes);
  buf.write('RIFF', 0);
  buf.writeUInt32LE(36 + bytes, 4);
  buf.write('WAVEfmt ', 8);
  buf.writeUInt32LE(16, 16);
  buf.writeUInt16LE(1, 20);
  buf.writeUInt16LE(channels, 22);
  buf.writeUInt32LE(rate, 24);
  buf.writeUInt32LE(rate * channels * 2, 28);
  buf.writeUInt16LE(channels * 2, 32);
  buf.writeUInt16LE(16, 34);
  buf.write('data', 36);
  buf.writeUInt32LE(bytes, 40);
  Buffer.from(samples.buffer, samples.byteOffset, bytes).copy(buf, 44);
  return buf;
}

const inputs = [
  { name: 'flac-mono-44100-level8.flac', rate: 44100, channels: 1, frames: 17640, kind: 'music', seed: 1, args: ['-c:a', 'flac', '-compression_level', '8'] },
  { name: 'flac-stereo-48000-level5.flac', rate: 48000, channels: 2, frames: 14400, kind: 'music', seed: 2, args: ['-c:a', 'flac', '-compression_level', '5'] },
  { name: 'flac-stereo-44100-level0.flac', rate: 44100, channels: 2, frames: 13230, kind: 'music', seed: 3, args: ['-c:a', 'flac', '-compression_level', '0'] },
  { name: 'flac-mono-22050-noise.flac', rate: 22050, channels: 1, frames: 9000, kind: 'noise', seed: 4, args: ['-c:a', 'flac', '-compression_level', '5', '-frame_size', '1152'] },
  { name: 'vorbis-mono-44100-q5.ogg', rate: 44100, channels: 1, frames: 22050, kind: 'music', seed: 5, args: ['-c:a', 'libvorbis', '-q:a', '5'] },
  { name: 'vorbis-stereo-48000-q3.ogg', rate: 48000, channels: 2, frames: 24000, kind: 'music', seed: 6, args: ['-c:a', 'libvorbis', '-q:a', '3'] },
  { name: 'vorbis-stereo-44100-q8.ogg', rate: 44100, channels: 2, frames: 22050, kind: 'music', seed: 7, args: ['-c:a', 'libvorbis', '-q:a', '8'] },
  { name: 'vorbis-mono-22050-qm1.ogg', rate: 22050, channels: 1, frames: 11025, kind: 'music', seed: 8, args: ['-c:a', 'libvorbis', '-q:a', '-1'] },
];

try {
  for (const input of inputs) {
    const source = join(work, input.name + '.wav');
    writeFileSync(source, wav(input, synth(input)));
    execFileSync(ffmpeg, ['-v', 'error', '-nostdin', '-y', '-i', source, '-map_metadata', '-1', '-fflags', '+bitexact', '-flags:a', '+bitexact', ...input.args, join(outDir, input.name)], { stdio: 'inherit' });
    console.log('wrote ' + input.name);
  }
} finally {
  rmSync(work, { recursive: true, force: true });
}
