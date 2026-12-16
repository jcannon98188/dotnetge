// Completion Records (ADR 0021): everything WebGPU reports asynchronously, appended by the executor for the Backend to drain at Frame start.
// A record is a little-endian u32 header (kind in the low 8 bits, length in words in the high 24, so a record can carry up to 64 MiB) and a payload of u32 words; text and blobs are a
// u32 byte length and the bytes padded to a word. src/Rhi.WebGpu/CompletionRecords.cs reads them, and both sides assert the same golden bytes.

export const CompletionKind = Object.freeze({ PipelineReady: 1, PipelineFailed: 2, Readback: 3, FrameDone: 4, Error: 5, DeviceLost: 6 });
export const PipelineKind = Object.freeze({ Render: 1, Compute: 2 });

const text = new TextEncoder();

function blobSize(length) {
  return 4 + ((length + 3) & ~3);
}

/** Builds one record: `words` are u32 values written first, then each blob (a Uint8Array) as length plus padded bytes. */
function record(kind, words, blobs = []) {
  const size = 4 + words.length * 4 + blobs.reduce((n, b) => n + blobSize(b.length), 0);
  const bytes = new Uint8Array(size);
  const view = new DataView(bytes.buffer);
  view.setUint32(0, (((size / 4) << 8) | kind) >>> 0, true);
  let at = 4;
  for (const w of words) {
    view.setUint32(at, w >>> 0, true);
    at += 4;
  }
  for (const b of blobs) {
    view.setUint32(at, b.length, true);
    bytes.set(b, at + 4);
    at += blobSize(b.length);
  }
  return bytes;
}

export const pipelineReady = (pipelineKind, slot) => record(CompletionKind.PipelineReady, [pipelineKind, slot]);
export const pipelineFailed = (pipelineKind, slot, message) => record(CompletionKind.PipelineFailed, [pipelineKind, slot], [text.encode(String(message))]);
export const readback = (ticket, data) => record(CompletionKind.Readback, [ticket], [data]);
export const frameDone = (frame) => record(CompletionKind.FrameDone, [frame % 4294967296, Math.floor(frame / 4294967296)]);
export const error = (message) => record(CompletionKind.Error, [], [text.encode(String(message))]);
export const deviceLost = (reason, message) => record(CompletionKind.DeviceLost, [], [text.encode(String(reason)), text.encode(String(message))]);
