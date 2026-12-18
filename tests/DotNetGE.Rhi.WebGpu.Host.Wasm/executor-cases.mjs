// The Cases of the browser Backend's JavaScript half, run under Node with no browser (main.mjs --executor): the Completion Record writers against the same golden
// bytes the C# reader is tested with, the executor against a fake GPUDevice (a real Command Stream in, device calls and Completion Records out), the Worker bridge
// and its shared ring, and the Boot Manifest check with the Worker Host's handling of its failures. They print the same NDJSON as the C# Case runner and honour
// --expect-count, --case and --list. What a real WebGPU does with the calls is the job of the Backend Conformance Suite in headless Chromium.
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createExecutor } from '../../src/Rhi.WebGpu/js/executor.mjs';
import { CompletionKind, PipelineKind, deviceLost, error as errorRecord, frameDone, pipelineFailed, pipelineReady, readback } from '../../src/Rhi.WebGpu/js/completions.mjs';
import { attachExecutor, createSameThreadBridge, createSharedBuffers, createWorkerBridge } from '../../src/Rhi.WebGpu/js/gpu-host.mjs';
import { acquireDevice, checkBootManifest, parseBootManifest, requestAdapter } from '../../src/Platform.Browser/js/boot-manifest.mjs';
import { createWorkerHost, loadExtensions } from '../../src/Platform.Browser/js/worker-host.mjs';
import { ReasonCode } from '../../src/Platform.Browser/js/protocol.mjs';
import { createFakeCanvas, createFakeDevice, installGpuGlobals } from './fake-device.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const TWO_32 = 4294967296;
const DEPTH32_FLOAT = 12;
const text = new TextEncoder();

// ---- a Command Stream encoder driven by the schema file the real generator reads ----

const schema = new Map();
for (const line of readFileSync(join(here, '..', '..', 'src', 'Rhi.CommandStream', 'command-stream.schema'), 'utf8').split(/\r?\n/)) {
  if (line.trim() === '' || line.startsWith('#')) continue;
  const [opcode, name, ...fields] = line.trim().split(/\s+/);
  schema.set(name, { opcode: Number(opcode), types: fields.map((f) => f.split(':')[1]) });
}

/** The handle with generation 1 in `slot`. */
const handle = (slot) => slot + TWO_32;
const concat = (chunks) => {
  const out = new Uint8Array(chunks.reduce((n, c) => n + c.length, 0));
  let at = 0;
  for (const c of chunks) { out.set(c, at); at += c.length; }
  return out;
};

/** Encodes one record of the schema: `record('CreateBuffer', handle(1), 64, 3, 'label')`. */
function record(name, ...values) {
  const spec = schema.get(name);
  if (!spec) throw new Error(`No record ${name} in the schema.`);
  if (spec.types.length !== values.length) throw new Error(`${name} takes ${spec.types.length} fields, not ${values.length}.`);
  const parts = [];
  const word = (v) => { const b = new Uint8Array(4); new DataView(b.buffer).setUint32(0, v >>> 0, true); return b; };
  const float = (v) => { const b = new Uint8Array(4); new DataView(b.buffer).setFloat32(0, v, true); return b; };
  const wide = (v) => concat([word(v % TWO_32), word(Math.floor(v / TWO_32))]);
  const blob = (bytes) => concat([word(bytes.length), bytes, new Uint8Array((4 - (bytes.length % 4)) % 4)]);
  spec.types.forEach((type, i) => {
    const v = values[i];
    switch (type) {
      case 'u32': parts.push(word(v)); break;
      case 'f32': parts.push(float(v)); break;
      case 'u64': case 'handle': parts.push(wide(v)); break;
      case 'utf8': parts.push(blob(text.encode(v))); break;
      case 'bytes': parts.push(blob(v)); break;
      case 'u32[]': parts.push(word(v.length), ...v.map(word)); break;
      case 'f32[]': parts.push(word(v.length), ...v.map(float)); break;
      case 'u64[]': case 'handle[]': parts.push(word(v.length), ...v.map(wide)); break;
      default: throw new Error(`Unknown field type ${type}.`);
    }
  });
  const body = concat(parts);
  return concat([word((((body.length + 4) / 4) << 16) | spec.opcode), body]);
}

const stream = (...records) => concat(records);
const hex = (bytes) => [...bytes].map((b) => b.toString(16).padStart(2, '0')).join('');

// ---- helpers ----

const settle = async () => {
  for (let i = 0; i < 20; i++) await Promise.resolve();
  await new Promise((resolve) => setTimeout(resolve, 0));
};

function expect(condition, message) {
  if (!condition) throw new Error(message);
}

function equal(actual, expected, what) {
  const a = JSON.stringify(actual);
  const e = JSON.stringify(expected);
  if (a !== e) throw new Error(`${what}: expected ${e} but got ${a}`);
}

/** The kind of a Completion Record's header. */
const kindOf = (bytes) => new DataView(bytes.buffer, bytes.byteOffset).getUint8(0);
const messageOf = (bytes) => {
  const view = new DataView(bytes.buffer, bytes.byteOffset);
  const kind = kindOf(bytes);
  const at = kind === CompletionKind.Error ? 4 : 12;
  return new TextDecoder().decode(bytes.subarray(at + 4, at + 4 + view.getUint32(at, true)));
};

/** An executor over a fake device that collects every Completion Record. */
function rig(setup, { canvas = false } = {}) {
  const device = createFakeDevice();
  const surface = canvas ? createFakeCanvas(device) : undefined;
  const posted = [];
  let idle = 0;
  const executor = createExecutor({ device, canvas: surface, post: (r) => posted.push(r), onIdle: () => { idle++; } });
  setup?.(device);
  return { device, canvas: surface, posted, executor, get idleCalls() { return idle; }, kinds: () => posted.map(kindOf) };
}

const VERTEX_SHADER = text.encode('@vertex fn vs() -> @builtin(position) vec4<f32> { return vec4<f32>(); }');
/** The records that build a pipeline: shader, empty layouts and a render pipeline named by `entry`. */
const pipelineRecords = (entry = 'vs', blend = 0, state = {}) => [
  record('CreateShaderModule', handle(1), 3, VERTEX_SHADER, ''),
  record('CreateBindGroupLayout', handle(1), [], ''),
  record('CreatePipelineLayout', handle(1), [handle(1)], ''),
  record('CreateRenderPipeline', handle(1), handle(1), handle(1), entry, handle(1), 'fs', [3], state.depthFormat ?? 0, 1, blend,
    state.cullMode ?? 0, state.frontFace ?? 0, state.depthWrite ?? 1, state.depthBias ?? 0, state.slopeScale ?? 0, state.clamp ?? 0, [16], [0, 4, 0, 0], ''),
];

// ---- the Cases ----

const cases = [];
const add = (name, fn) => cases.push({ name: `Rhi.WebGpu.${name}`, fn });

add('Completion_Records_have_the_golden_bytes_the_C#_reader_decodes', () => {
  equal(hex(pipelineReady(PipelineKind.Render, 7)), '010300000100000007000000', 'pipeline ready');
  equal(hex(frameDone(5)), '040300000500000000000000', 'frame done');
  equal(hex(errorRecord('boom')), '05030000040000006' + '26f6f6d', 'error');
  equal(hex(readback(2, Uint8Array.of(1, 2, 3))), '03040000020000000300000001020300', 'readback');
});

add('A_record_larger_than_256_KiB_keeps_its_length_in_the_header', () => {
  const big = readback(1, new Uint8Array(2097120));
  equal(new DataView(big.buffer).getUint32(0, true) >>> 8, big.length / 4, 'the length in words');
  equal(kindOf(big), CompletionKind.Readback, 'the kind');
});

add('A_frame_index_above_32_bits_splits_into_two_words', () => {
  equal(hex(frameDone(TWO_32 + 2)), '040300000200000001000000', 'frame done');
});

add('Messages_are_UTF8_padded_to_a_word', () => {
  const r = pipelineFailed(PipelineKind.Compute, 3, 'naïve é');
  expect(r.length % 4 === 0, 'the record is not a whole number of words');
  equal(messageOf(r), 'naïve é', 'the message');
  equal(kindOf(deviceLost('destroyed', 'gone')), CompletionKind.DeviceLost, 'device lost kind');
});

add('The_stream_encoder_of_these_Cases_agrees_with_the_generated_decoder', async () => {
  const { decodeStream } = await import('../../src/Rhi.WebGpu/js/command-stream.g.mjs');
  const seen = [];
  const record1 = record('CreateBuffer', handle(3), 64, 3, 'vertices');
  decodeStream(record1, { CreateBuffer: (...args) => seen.push(args) });
  equal(seen, [[3, 64, 3, 'vertices']], 'CreateBuffer');
});

add('Buffers_are_created_rounded_to_four_bytes_with_their_usage_and_label', () => {
  const r = rig();
  r.executor.execute(stream(record('CreateBuffer', handle(1), 10, 1 | 2, 'staging')), new Uint8Array(0));
  equal(r.device.entries('createBuffer'), [['createBuffer', 12, GPUBufferUsage.COPY_SRC | GPUBufferUsage.COPY_DST, 'staging']], 'createBuffer');
});

add('A_buffer_written_and_read_back_returns_the_same_bytes', async () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateBuffer', handle(2), 16, 1 | 2, ''),
    record('WriteBuffer', handle(2), 4, Uint8Array.of(9, 8, 7, 6)),
    record('ReadBuffer', handle(2), 4, 4, 5),
  ), new Uint8Array(0));
  await settle();
  equal(r.kinds(), [CompletionKind.Readback], 'records');
  equal(hex(r.posted[0]), hex(readback(5, Uint8Array.of(9, 8, 7, 6))), 'the readback record');
});

add('A_write_from_the_upload_arena_reads_the_arena_bytes_at_its_offset', async () => {
  const r = rig();
  const arena = new Uint8Array(32);
  arena.set([1, 2, 3, 4, 5, 6, 7, 8], 16);
  r.executor.execute(stream(
    record('CreateBuffer', handle(1), 8, 1 | 2, ''),
    record('WriteBufferArena', handle(1), 0, 16, 8),
    record('ReadBuffer', handle(1), 0, 8, 1),
  ), arena);
  await settle();
  equal(hex(r.posted[0]), hex(readback(1, arena.subarray(16, 24))), 'the readback record');
});

add('A_texture_readback_drops_the_row_padding_of_the_copy', async () => {
  const r = rig();
  r.executor.execute(stream(record('CreateTexture', handle(1), 3, 2, 1, 1, 3, 1 | 16, ''), record('ReadTexture', handle(1), 0, 24, 4)), new Uint8Array(0));
  await settle();
  const ops = r.device.entries('submit');
  expect(ops.length === 1, 'the copy was not submitted');
  // Rows of three 4-byte texels, copied at a 256-byte pitch, come back tightly packed: row 0 is 0..11, row 1 is 16..27.
  equal(hex(r.posted[0]), hex(readback(4, Uint8Array.from([...Array(12).keys(), ...Array.from({ length: 12 }, (_, i) => 16 + i)]))), 'the readback record');
});

add('A_texture_readback_copies_the_named_mip_level_across_every_array_layer', async () => {
  const r = rig();
  // 8x4 with two mip levels and two layers: mip 1 is 4x2 per layer (four 4-byte texels a row), so 2 rows * 2 layers * 16 bytes = 64 bytes.
  r.executor.execute(stream(record('CreateTexture', handle(1), 8, 4, 2, 2, 3, 1 | 16, ''), record('ReadTexture', handle(1), 1, 64, 9)), new Uint8Array(0));
  await settle();
  equal(r.device.entries('copyTextureToBuffer'), [['copyTextureToBuffer', 256, 4, 2, 2, 1, 2]], 'the copy of mip 1 across both layers');
  const expected = [];
  for (let row = 0; row < 4; row++) for (let column = 0; column < 16; column++) expected.push((row * 16 + column) & 255);
  equal(hex(r.posted[0]), hex(readback(9, Uint8Array.from(expected))), 'the layers are packed one after another');
});

// The BC formats are the RHI's 13 to 20 (ADR 0040): 13 is Bc1RgbaUnorm (8-byte blocks), 19 is Bc7RgbaUnorm (16-byte blocks). The browser names are the WebGPU spec's.
const BC1 = 13;
const BC7 = 19;

add('A_BC_texture_is_created_with_the_WebGPU_name_of_its_format', () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateTexture', handle(1), 8, 8, 1, 1, BC1, 1 | 2, ''),
    record('CreateTexture', handle(2), 8, 8, 1, 1, BC7 + 1, 1 | 2, ''),
    record('CreateTexture', handle(3), 8, 8, 1, 1, 18, 1 | 2, ''),
  ), new Uint8Array(0));
  equal(r.device.entries('createTexture').map((entry) => entry[2]), ['bc1-rgba-unorm', 'bc7-rgba-unorm-srgb', 'bc5-rg-unorm'], 'the formats the browser was asked for');
});

add('A_BC_texture_write_is_in_block_rows_and_covers_whole_blocks', () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateTexture', handle(1), 8, 8, 1, 3, BC1, 1 | 2, ''),
    record('WriteTexture', handle(1), 0, 0, 0, 8, 8, 16, new Uint8Array(32)),
    record('WriteTexture', handle(1), 2, 0, 0, 2, 2, 8, new Uint8Array(8)),
    record('WriteTexture', handle(1), 0, 4, 4, 4, 4, 8, new Uint8Array(8)),
  ), new Uint8Array(0));
  // The rows of an image are rows of blocks (two for the 8x8 level), and a 2x2 level (which the RHI lets a write cover whole) is copied as the one 4x4 block that holds it.
  equal(r.device.entries('writeTexture'), [
    ['writeTexture', 0, [0, 0, 0], 16, 2, [8, 8, 1]],
    ['writeTexture', 2, [0, 0, 0], 8, 1, [4, 4, 1]],
    ['writeTexture', 0, [4, 4, 0], 8, 1, [4, 4, 1]],
  ], 'the browser copies');
});

add('A_BC_texture_readback_is_in_block_rows_at_a_padded_pitch_and_comes_back_tightly_packed', async () => {
  const r = rig();
  // 8x8 BC1 with three mip levels. Mip 0 is 2x2 blocks: a 16-byte block row, copied at a 256-byte pitch, two block rows. Mip 2 is 2x2 texels, which the browser copies as one 4x4 block.
  r.executor.execute(stream(
    record('CreateTexture', handle(1), 8, 8, 1, 3, BC1, 1 | 16, ''),
    record('ReadTexture', handle(1), 0, 32, 5),
    record('ReadTexture', handle(1), 2, 8, 6),
  ), new Uint8Array(0));
  await settle();
  equal(r.device.entries('copyTextureToBuffer'), [
    ['copyTextureToBuffer', 256, 8, 8, 1, 0, 2],
    ['copyTextureToBuffer', 256, 4, 4, 1, 2, 1],
  ], 'the copies');
  // The fake device fills row r with bytes r * 16 + column, so block row 0 is 0..15 and block row 1 is 16..31; the 8-byte block of mip 2 is 0..7.
  equal(hex(r.posted[0]), hex(readback(5, Uint8Array.from(Array.from({ length: 32 }, (_, i) => i)))), 'mip 0');
  equal(hex(r.posted[1]), hex(readback(6, Uint8Array.from(Array.from({ length: 8 }, (_, i) => i)))), 'mip 2');
});

add('A_render_pipeline_is_announced_when_the_browser_finishes_creating_it', async () => {
  const r = rig();
  r.executor.execute(stream(...pipelineRecords()), new Uint8Array(0));
  equal(r.posted.length, 0, 'records before the pipeline resolved');
  equal(r.executor.pending, 1, 'pending operations');
  await settle();
  equal(hex(r.posted[0]), hex(pipelineReady(PipelineKind.Render, 1)), 'the readiness record');
  equal(r.executor.pending, 0, 'pending operations after');
  equal(r.idleCalls, 1, 'onIdle calls');
  const created = r.device.entries('createRenderPipelineAsync')[0];
  equal(created[1], 'vs', 'the vertex entry point');
  equal(created[2], [{ arrayStride: 16, attributes: [{ format: 'float32x4', offset: 0, shaderLocation: 0 }] }], 'the vertex buffer layout');
});

add('A_render_pipelines_blend_mode_becomes_the_blend_state_of_its_color_targets', async () => {
  const expected = [
    undefined,
    { color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } },
    { color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } },
    { color: { srcFactor: 'src-alpha', dstFactor: 'one', operation: 'add' }, alpha: { srcFactor: 'zero', dstFactor: 'one', operation: 'add' } },
  ];
  for (let mode = 0; mode < expected.length; mode++) {
    const r = rig();
    r.executor.execute(stream(...pipelineRecords('vs', mode)), new Uint8Array(0));
    await settle();
    const targets = r.device.entries('createRenderPipelineAsync')[0][3];
    equal(targets.length, 1, `blend mode ${mode}: the targets`);
    equal(targets[0].blend, expected[mode], `blend mode ${mode}: the blend state`);
  }
});

add('A_render_pipelines_cull_mode_front_face_depth_write_and_depth_bias_become_the_WebGPU_state', async () => {
  // A pipeline with no depth attachment has no depth state at all, and the default is no culling, counterclockwise front faces and a written, unbiased depth.
  const plain = rig();
  plain.executor.execute(stream(...pipelineRecords()), new Uint8Array(0));
  await settle();
  const [, , , , plainPrimitive, plainDepth] = plain.device.entries('createRenderPipelineAsync')[0];
  equal(plainPrimitive, { topology: 'triangle-list', cullMode: 'none', frontFace: 'ccw' }, 'the default primitive state');
  equal(plainDepth, undefined, 'no depth state without a depth attachment');

  const modes = [['none', 0], ['front', 1], ['back', 2]];
  for (const [name, value] of modes) {
    for (const [face, faceValue] of [['ccw', 0], ['cw', 1]]) {
      const r = rig();
      r.executor.execute(stream(...pipelineRecords('vs', 0, { cullMode: value, frontFace: faceValue })), new Uint8Array(0));
      await settle();
      const primitive = r.device.entries('createRenderPipelineAsync')[0][4];
      equal([primitive.cullMode, primitive.frontFace], [name, face], `cull mode ${name}, front face ${face}`);
    }
  }

  const biased = rig();
  biased.executor.execute(stream(...pipelineRecords('vs', 0, { depthFormat: DEPTH32_FLOAT, depthWrite: 0, depthBias: -7 >>> 0, slopeScale: 1.5, clamp: 0.25 })), new Uint8Array(0));
  await settle();
  const depth = biased.device.entries('createRenderPipelineAsync')[0][5];
  equal(depth.depthWriteEnabled, false, 'depth writes off');
  equal([depth.depthBias, depth.depthBiasSlopeScale, depth.depthBiasClamp], [-7, 1.5, 0.25], 'the signed constant bias, the slope scale and the clamp');
  equal(depth.depthCompare, 'less', 'the compare function');

  const written = rig();
  written.executor.execute(stream(...pipelineRecords('vs', 0, { depthFormat: DEPTH32_FLOAT })), new Uint8Array(0));
  await settle();
  equal(written.device.entries('createRenderPipelineAsync')[0][5].depthWriteEnabled, true, 'depth writes on by default');
});

add('A_pipeline_the_browser_rejects_is_announced_as_failed_with_its_message', async () => {
  const r = rig((device) => device.failPipelinesWithEntry('bad'));
  r.executor.execute(stream(...pipelineRecords('bad')), new Uint8Array(0));
  await settle();
  equal(r.kinds(), [CompletionKind.PipelineFailed], 'records');
  expect(messageOf(r.posted[0]).includes("Pipeline 'bad' is invalid."), `the message was '${messageOf(r.posted[0])}'`);
  equal(r.executor.pending, 0, 'pending operations');
});

add('A_compute_pipeline_is_announced_as_a_compute_pipeline', async () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateShaderModule', handle(1), 3, text.encode('@compute @workgroup_size(1) fn main() {}'), ''),
    record('CreateBindGroupLayout', handle(1), [], ''),
    record('CreatePipelineLayout', handle(1), [handle(1)], ''),
    record('CreateComputePipeline', handle(2), handle(1), handle(1), 'main', ''),
  ), new Uint8Array(0));
  await settle();
  equal(hex(r.posted[0]), hex(pipelineReady(PipelineKind.Compute, 2)), 'the readiness record');
});

add('A_sampled_texture_binding_carries_its_sample_type_to_the_bind_group_layout', () => {
  const r = rig();
  // Entries are binding, visibility, kind, dynamic, minSize, sampleType: a Float, an UnfilterableFloat (the shadow map) and a Depth texture, and a sampler.
  r.executor.execute(stream(
    record('CreateBindGroupLayout', handle(1), [0, 2, 5, 0, 0, 0, 1, 2, 5, 0, 0, 1, 2, 2, 5, 0, 0, 2, 3, 2, 4, 0, 0, 0], 'textures'),
  ), new Uint8Array(0));
  const entries = r.device.entries('createBindGroupLayout')[0][1];
  equal(entries.map((e) => e.texture?.sampleType ?? null), ['float', 'unfilterable-float', 'depth', null], 'the sample types of the texture entries');
  equal(entries.map((e) => e.binding), [0, 1, 2, 3], 'the bindings');
});

add('Ending_a_frame_submits_the_recorded_passes_and_announces_the_frame_when_the_queue_drains', async () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateTexture', handle(1), 4, 4, 1, 1, 3, 16, ''),
    record('BeginRenderPass', '', [handle(1)], [2, 1], [0, 0, 1, 1], 0, 0, 0, 1),
    record('Draw', 3, 1, 0, 0),
    record('EndRenderPass'),
    record('EndFrame', 7),
  ), new Uint8Array(0));
  // The pass is created before the pipeline would be set; Draw without a pipeline is the fake's problem, not the executor's.
  const submits = r.device.entries('submit');
  equal(submits, [['submit', ['beginRenderPass', 'render.draw', 'render.end']]], 'the submitted commands');
  await settle();
  equal(hex(r.posted[r.posted.length - 1]), hex(frameDone(7)), 'the last record');
});

add('An_instanced_indexed_draw_reaches_the_device_with_its_instance_count_and_first_instance', () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateTexture', handle(1), 4, 4, 1, 1, 3, 16, ''),
    record('BeginRenderPass', '', [handle(1)], [2, 1], [0, 0, 1, 1], 0, 0, 0, 1),
    record('DrawIndexed', 6, 10000, 3, 0xFFFFFFFE, 7),
    record('DrawIndexed', 36, 1, 0, 0, 0),
    record('EndRenderPass'),
    record('EndFrame', 7),
  ), new Uint8Array(0));
  // The counts and the first instance pass through as written, and a base vertex that is negative on the C# side (two's complement in the stream) is signed again for the device.
  const drawn = r.device.entries('submitCalls')[0][1].filter((call) => call[0] === 'render.drawIndexed');
  equal(drawn, [['render.drawIndexed', 6, 10000, 3, -2, 7], ['render.drawIndexed', 36, 1, 0, 0, 0]], 'the indexed draws as the device received them');
});

add('Passes_recorded_across_encoders_in_one_frame_are_submitted_once_in_order', () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateBuffer', handle(1), 16, 1 | 2, ''),
    record('CreateBuffer', handle(2), 16, 1 | 2, ''),
    record('BeginComputePass', ''),
    record('Dispatch', 1, 1, 1),
    record('EndComputePass'),
    record('CopyBufferToBuffer', handle(1), 0, handle(2), 4, 8),
    record('EndFrame', 1),
  ), new Uint8Array(0));
  equal(r.device.entries('submit'), [['submit', ['beginComputePass', 'compute.dispatch', 'compute.end', 'copyBufferToBuffer']]], 'the submitted commands');
});

add('A_bad_record_is_reported_and_the_records_after_it_still_run', () => {
  const r = rig();
  r.executor.execute(stream(
    record('WriteBuffer', handle(9), 0, Uint8Array.of(1, 2, 3, 4)),
    record('CreateBuffer', handle(1), 4, 1 | 2, ''),
  ), new Uint8Array(0));
  equal(r.kinds(), [CompletionKind.Error], 'records');
  expect(messageOf(r.posted[0]).includes('Buffer 9 does not exist'), `the message was '${messageOf(r.posted[0])}'`);
  equal(r.device.entries('createBuffer').length, 1, 'buffers created after the bad record');
});

add('A_destroyed_buffer_is_gone_and_using_it_is_reported', () => {
  const r = rig();
  r.executor.execute(stream(
    record('CreateBuffer', handle(1), 4, 1 | 2, ''),
    record('DestroyBuffer', handle(1)),
    record('WriteBuffer', handle(1), 0, Uint8Array.of(1, 2, 3, 4)),
  ), new Uint8Array(0));
  equal(r.device.entries('destroyBuffer').length, 1, 'destroy calls');
  equal(r.kinds(), [CompletionKind.Error], 'records');
});

add('A_malformed_stream_is_reported_as_one_error_and_the_next_frame_still_runs', () => {
  const r = rig();
  const ok = r.executor.execute(Uint8Array.of(1, 2, 3, 4, 5), new Uint8Array(0));
  equal(ok, false, 'execute result');
  equal(r.kinds(), [CompletionKind.Error], 'records');
  expect(messageOf(r.posted[0]).startsWith('Malformed Command Stream'), `the message was '${messageOf(r.posted[0])}'`);
  r.executor.execute(stream(record('CreateBuffer', handle(1), 4, 1, '')), new Uint8Array(0));
  equal(r.device.entries('createBuffer').length, 1, 'buffers created in the next frame');
});

add('An_unknown_opcode_is_a_malformed_stream', () => {
  const r = rig();
  const bad = new Uint8Array(4);
  new DataView(bad.buffer).setUint32(0, (1 << 16) | 0x7777, true);
  equal(r.executor.execute(bad, new Uint8Array(0)), false, 'execute result');
  equal(r.kinds(), [CompletionKind.Error], 'records');
});

add('A_lost_device_and_an_uncaptured_error_become_records', async () => {
  const r = rig();
  r.device.fire('uncapturederror', { error: { message: 'bad things' } });
  r.device.loseDevice({ reason: 'destroyed', message: 'gone' });
  await settle();
  equal(r.kinds(), [CompletionKind.Error, CompletionKind.DeviceLost], 'records');
  expect(messageOf(r.posted[0]).includes('bad things'), 'the error message');
});

add('Unsupported_shader_formats_are_reported_not_compiled', () => {
  const r = rig();
  r.executor.execute(stream(record('CreateShaderModule', handle(1), 2, Uint8Array.of(1, 2, 3, 4), '')), new Uint8Array(0));
  equal(r.kinds(), [CompletionKind.Error], 'records');
  equal(r.device.entries('createShaderModule').length, 0, 'modules created');
});

// ---- the bridges ----

add('The_same_thread_bridge_hands_completions_to_the_game_and_cannot_block', async () => {
  const device = createFakeDevice();
  const bridge = createSameThreadBridge({ device });
  bridge.execute(stream(...pipelineRecords(), record('EndFrame', 3)), new Uint8Array(0));
  await settle();
  equal(bridge.waitIdle(), false, 'waitIdle');
  const small = new Uint8Array(8);
  equal(bridge.drain(small), -12, 'a destination too small for the next record asks for its size');
  const big = new Uint8Array(64);
  const count = bridge.drain(big);
  equal(hex(big.subarray(0, count)), hex(pipelineReady(PipelineKind.Render, 1)) + hex(frameDone(3)), 'the drained records');
  equal(bridge.drain(big), 0, 'a second drain');
});

add('Resetting_the_bridge_starts_an_executor_with_empty_handle_tables', async () => {
  const device = createFakeDevice();
  const bridge = createSameThreadBridge({ device });
  bridge.execute(stream(record('CreateBuffer', handle(1), 4, 1 | 2, '')), new Uint8Array(0));
  bridge.reset();
  bridge.execute(stream(record('WriteBuffer', handle(1), 0, Uint8Array.of(1, 2, 3, 4))), new Uint8Array(0));
  await settle();
  const out = new Uint8Array(256);
  const count = bridge.drain(out);
  equal(kindOf(out), CompletionKind.Error, 'the old buffer is gone after a reset');
  expect(count > 0, 'no record drained');
});

/** The split placement without the threads: the Worker half posts straight into the page half, which is what a MessageChannel does between two event loops. */
function splitPlacement(ringBytes) {
  const device = createFakeDevice();
  const { control, ring } = createSharedBuffers(ringBytes);
  const page = { onmessage: null };
  const attached = attachExecutor({ device, port: page, control, ring });
  const bridge = createWorkerBridge({ port: { postMessage: (message) => page.onmessage({ data: message }) }, control, ring, timeoutMs: 200 });
  return { device, bridge, attached };
}

add('The_worker_bridge_delivers_a_frame_and_the_completions_come_back_through_the_ring', async () => {
  const { bridge } = splitPlacement(1 << 12);
  bridge.reset();
  bridge.execute(stream(...pipelineRecords(), record('EndFrame', 0)), new Uint8Array(0));
  await settle();
  equal(bridge.waitIdle(), true, 'waitIdle');
  const out = new Uint8Array(128);
  const count = bridge.drain(out);
  equal(hex(out.subarray(0, count)), hex(pipelineReady(PipelineKind.Render, 1)) + hex(frameDone(0)), 'the drained records');
});

add('Waiting_for_idle_times_out_with_a_message_when_the_executor_never_answers', () => {
  const { control, ring } = createSharedBuffers(256);
  const bridge = createWorkerBridge({ port: { postMessage() {} }, control, ring, timeoutMs: 50 });
  bridge.execute(stream(record('EndFrame', 0)), new Uint8Array(0));
  let message = '';
  try { bridge.waitIdle(); } catch (e) { message = e.message; }
  expect(message.startsWith('Timed out waiting for the GPU'), `the message was '${message}'`);
});

add('The_completion_ring_wraps_and_a_slow_reader_makes_the_executor_wait_for_room', async () => {
  const { bridge } = splitPlacement(64);
  bridge.reset();
  // Each FrameDone is 12 bytes: five of them need 60 of the ring's 64 bytes, so six frames force the page to wait for the reader and then wrap.
  const drained = [];
  const out = new Uint8Array(64);
  for (let frame = 0; frame < 6; frame++) {
    bridge.execute(stream(record('EndFrame', frame)), new Uint8Array(0));
    await settle();
    const count = bridge.drain(out);
    drained.push(hex(out.subarray(0, count)));
  }
  equal(drained.join(''), [0, 1, 2, 3, 4, 5].map((f) => hex(frameDone(f))).join(''), 'every record, in order');
  bridge.execute(stream(record('EndFrame', 6), record('EndFrame', 7), record('EndFrame', 8), record('EndFrame', 9), record('EndFrame', 10), record('EndFrame', 11)), new Uint8Array(0));
  await settle();
  const first = bridge.drain(out);
  equal(first, 60, 'the first drain returns what fits the ring (five records)');
  await settle();
  const second = bridge.drain(out);
  const rest = hex(out.subarray(0, second));
  expect(second === 12 && rest === hex(frameDone(11)), `the record that had to wait came back as '${rest}'`);
});

add('An_oversized_completion_record_asks_the_reader_for_a_bigger_buffer', async () => {
  const { bridge } = splitPlacement(1 << 12);
  bridge.reset();
  bridge.execute(stream(
    record('CreateBuffer', handle(1), 600, 1 | 2, ''),
    record('ReadBuffer', handle(1), 0, 600, 1),
  ), new Uint8Array(0));
  await settle();
  const small = new Uint8Array(64);
  equal(bridge.drain(small), -(8 + 4 + 600), 'the size the reader must provide');
  const big = new Uint8Array(1024);
  equal(bridge.drain(big), 12 + 600, 'the record once the buffer is big enough');
});

// ---- the Boot Manifest ----

const adapter = (features, limits) => ({ features: new Set(features), limits });
const manifest = (requiredFeatures, optionalFeatures, minimumLimits) => ({ requiredFeatures, optionalFeatures, minimumLimits });

add('A_Boot_Manifest_the_adapter_satisfies_passes_the_check', () => {
  equal(checkBootManifest(manifest(['depth-clip-control'], [], { maxTextureDimension2D: 8192 }), adapter(['depth-clip-control', 'timestamp-query'], { maxTextureDimension2D: 16384 })), null, 'result');
});

add('A_missing_required_Feature_is_feature_missing_and_names_it', () => {
  const result = checkBootManifest(manifest(['texture-compression-bc'], [], {}), adapter([], {}));
  equal(result.reasonCode, ReasonCode.featureMissing, 'reason code');
  expect(result.detail.includes('texture-compression-bc'), `the detail was '${result.detail}'`);
});

add('A_Limit_the_adapter_offers_less_of_is_limit_too_low_and_names_the_numbers', () => {
  const result = checkBootManifest(manifest([], [], { maxBindGroups: 6 }), adapter([], { maxBindGroups: 4 }));
  equal(result.reasonCode, ReasonCode.limitTooLow, 'reason code');
  expect(result.detail.includes('maxBindGroups') && result.detail.includes('4') && result.detail.includes('6'), `the detail was '${result.detail}'`);
});

add('The_alignment_Limits_are_met_by_a_smaller_number_not_a_larger_one', () => {
  const needs = manifest([], [], { minUniformBufferOffsetAlignment: 256 });
  equal(checkBootManifest(needs, adapter([], { minUniformBufferOffsetAlignment: 64 })), null, 'a smaller alignment');
  equal(checkBootManifest(needs, adapter([], { minUniformBufferOffsetAlignment: 256 })), null, 'an equal alignment');
  equal(checkBootManifest(needs, adapter([], { minUniformBufferOffsetAlignment: 512 })).reasonCode, ReasonCode.limitTooLow, 'a larger alignment');
});

add('A_Limit_the_adapter_does_not_report_is_limit_too_low', () => {
  equal(checkBootManifest(manifest([], [], { maxMadeUpLimit: 1 }), adapter([], {})).reasonCode, ReasonCode.limitTooLow, 'reason code');
});

add('The_Boot_Manifest_the_launcher_generates_parses_and_a_malformed_one_is_boot_failed', () => {
  const parsed = parseBootManifest('{"requiredFeatures":["a"],"optionalFeatures":["b"],"minimumLimits":{"maxBindGroups":4}}');
  equal(parsed.manifest, manifest(['a'], ['b'], { maxBindGroups: 4 }), 'manifest');
  equal(parseBootManifest('{').failure.reasonCode, ReasonCode.bootFailed, 'invalid JSON');
  equal(parseBootManifest('{"requiredFeatures":[1]}').failure.reasonCode, ReasonCode.bootFailed, 'wrong shape');
});

add('No_navigator_gpu_is_no_gpu_api_and_no_adapter_is_no_suitable_adapter', async () => {
  equal((await requestAdapter(undefined, manifest([], [], {}))).failure.reasonCode, ReasonCode.noGpuApi, 'no API');
  equal((await requestAdapter({ requestAdapter: async () => null }, manifest([], [], {}))).failure.reasonCode, ReasonCode.noSuitableAdapter, 'no adapter');
  equal((await requestAdapter({ requestAdapter: async () => { throw new Error('nope'); } }, manifest([], [], {}))).failure.reasonCode, ReasonCode.noSuitableAdapter, 'a throwing adapter request');
});

add('Acquiring_a_device_asks_for_the_required_and_the_available_optional_Features_and_the_Limits', async () => {
  let asked = null;
  const gpu = { requestAdapter: async () => ({ ...adapter(['a', 'c'], { maxBindGroups: 4 }), requestDevice: async (d) => { asked = d; return createFakeDevice(); } }) };
  const result = await acquireDevice(gpu, manifest(['a'], ['b', 'c'], { maxBindGroups: 4 }));
  expect(result.device, 'no device');
  equal(asked, { requiredFeatures: ['a', 'c'], requiredLimits: { maxBindGroups: 4 } }, 'the device request');
});

add('A_device_that_cannot_be_created_is_boot_failed_and_one_that_is_lost_is_device_lost', async () => {
  const refusing = { requestAdapter: async () => ({ ...adapter([], {}), requestDevice: async () => { throw new Error('no memory'); } }) };
  equal((await acquireDevice(refusing, manifest([], [], {}))).failure.reasonCode, ReasonCode.bootFailed, 'refused');
  const lost = [];
  const device = createFakeDevice();
  const gpu = { requestAdapter: async () => ({ ...adapter([], {}), requestDevice: async () => device }) };
  await acquireDevice(gpu, manifest([], [], {}), { onLost: (code, detail) => lost.push([code, detail]) });
  device.loseDevice({ reason: 'unknown', message: 'driver reset' });
  await settle();
  equal(lost.map((l) => l[0]), [ReasonCode.deviceLost], 'onLost');
});

add('The_Worker_Host_fails_with_the_Reason_Code_before_it_loads_the_runtime', async () => {
  const messages = [];
  let loaded = 0;
  const host = createWorkerHost({
    post: (m) => messages.push(m),
    loadRuntime: async () => { loaded++; throw new Error('should not load'); },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    checkGpu: (m) => requestAdapter({ requestAdapter: async () => adapter([], {}) }, m),
  });
  await host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', bootManifest: JSON.stringify(manifest(['texture-compression-bc'], [], {})) });
  const failure = messages.find((m) => m.type === 'failed');
  equal(failure?.reasonCode, ReasonCode.featureMissing, 'reason code');
  equal(loaded, 0, 'runtime loads');
});

add('The_Worker_Host_goes_on_to_the_runtime_when_the_adapter_satisfies_the_Boot_Manifest', async () => {
  const messages = [];
  let loaded = 0;
  const host = createWorkerHost({
    post: (m) => messages.push(m),
    loadRuntime: async () => { loaded++; throw new Error('stop here'); },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    checkGpu: (m) => requestAdapter({ requestAdapter: async () => adapter(['texture-compression-bc'], {}) }, m),
  });
  await host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', bootManifest: JSON.stringify(manifest(['texture-compression-bc'], [], {})) });
  equal(loaded, 1, 'runtime loads');
  equal(messages.find((m) => m.type === 'failed')?.reasonCode, ReasonCode.bootFailed, 'the failure comes from the runtime, not the manifest');
});

add('The_Worker_Host_with_no_Boot_Manifest_does_not_ask_the_GPU_anything', async () => {
  let asked = 0;
  const host = createWorkerHost({
    post: () => {},
    loadRuntime: async () => { throw new Error('stop here'); },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    checkGpu: async () => { asked++; return {}; },
  });
  await host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x' });
  equal(asked, 0, 'GPU checks');
});

// ---- presentation to a canvas (ADR 0021, ADR 0033) ----

const BGRA8 = 5; // TextureFormat.Bgra8Unorm
const COPY_SRC_AND_RENDER_ATTACHMENT = 1 | 16;

add('Configuring_the_surface_sizes_the_canvas_and_configures_its_context_for_the_device_in_the_backbuffer_format', () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(record('ConfigureSurface', 640, 360, BGRA8, 3), record('EndFrame', 0)), new Uint8Array(0));
  equal([r.canvas.width, r.canvas.height], [640, 360], 'the drawing buffer size');
  equal(r.device.entries('configure'), [['configure', 'bgra8unorm', COPY_SRC_AND_RENDER_ATTACHMENT, 'opaque', true]], 'the context configuration');
  equal(r.kinds(), [], 'no Completion Record: a surface is not an error');
});

add('A_backbuffer_bound_to_a_handle_is_the_texture_the_canvas_hands_out_that_frame_and_passes_render_into_it', () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(
    record('ConfigureSurface', 64, 32, BGRA8, 1),
    record('BindBackbuffer', handle(4)),
    record('BeginRenderPass', '', [handle(4)], [2, 1], [0, 0, 1, 1], 0, 0, 0, 1),
    record('EndRenderPass'),
    record('EndFrame', 0),
  ), new Uint8Array(0));
  equal(r.device.entries('getCurrentTexture'), [['getCurrentTexture', 64, 32]], 'one texture taken from the canvas');
  equal(r.device.entries('renderTarget'), [['renderTarget', [1]]], 'the pass renders into the canvas texture');
  equal(r.kinds(), [], 'no errors');
});

add('A_new_backbuffer_each_frame_is_taken_fresh_and_destroying_its_handle_never_destroys_the_canvas_texture', () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(record('ConfigureSurface', 8, 8, BGRA8, 1), record('BindBackbuffer', handle(2)), record('EndFrame', 0)), new Uint8Array(0));
  r.executor.execute(stream(record('DestroyTexture', handle(2)), record('BindBackbuffer', handle(2)), record('BeginRenderPass', '', [handle(2)], [2, 1], [0, 0, 0, 1], 0, 0, 0, 1), record('EndRenderPass'), record('EndFrame', 1)), new Uint8Array(0));
  equal(r.device.entries('destroyBackbuffer').length, 0, 'the canvas texture destroyed');
  equal(r.device.entries('renderTarget'), [['renderTarget', [2]]], 'the second frame renders into the second texture');
  equal(r.kinds(), [], 'no errors');
});

add('A_backbuffer_can_be_read_back_like_any_texture', async () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(record('ConfigureSurface', 3, 2, BGRA8, 1), record('BindBackbuffer', handle(1)), record('ReadTexture', handle(1), 0, 24, 7)), new Uint8Array(0));
  await settle();
  equal(r.device.entries('copyTextureToBuffer'), [['copyTextureToBuffer', 256, 3, 2, 1, 0, 2]], 'the copy of the backbuffer');
  equal(r.kinds(), [CompletionKind.Readback], 'records');
});

add('A_zero_size_surface_drops_the_context_configuration_without_an_error_and_a_later_size_configures_it_again', () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(record('ConfigureSurface', 64, 32, BGRA8, 1), record('EndFrame', 0)), new Uint8Array(0));
  r.executor.execute(stream(record('ConfigureSurface', 0, 0, BGRA8, 2), record('EndFrame', 1)), new Uint8Array(0));
  equal(r.device.entries('unconfigure').length, 1, 'the context unconfigured once');
  r.executor.execute(stream(record('ConfigureSurface', 0, 0, BGRA8, 3), record('EndFrame', 2)), new Uint8Array(0));
  equal(r.device.entries('unconfigure').length, 1, 'a surface that is already gone is not dropped twice');
  r.executor.execute(stream(record('ConfigureSurface', 128, 64, BGRA8, 4), record('BindBackbuffer', handle(1)), record('EndFrame', 3)), new Uint8Array(0));
  equal([r.canvas.width, r.canvas.height], [128, 64], 'the canvas size after the surface came back');
  equal(r.device.entries('configure').length, 2, 'the context configured again');
  equal(r.device.entries('getCurrentTexture'), [['getCurrentTexture', 128, 64]], 'a backbuffer from the restored surface');
  equal(r.kinds(), [], 'no errors through the loss and the recovery');
});

add('A_surface_on_an_executor_with_no_canvas_is_reported_not_thrown', () => {
  const r = rig();
  r.executor.execute(stream(record('ConfigureSurface', 64, 32, BGRA8, 1), record('EndFrame', 0)), new Uint8Array(0));
  equal(r.kinds(), [CompletionKind.Error], 'records');
  expect(messageOf(r.posted[0]).includes('no canvas'), `the message was '${messageOf(r.posted[0])}'`);
});

add('A_backbuffer_asked_for_while_the_surface_is_gone_is_reported_and_the_frame_still_ends', async () => {
  const r = rig(undefined, { canvas: true });
  r.executor.execute(stream(record('ConfigureSurface', 0, 0, BGRA8, 1), record('BindBackbuffer', handle(1)), record('EndFrame', 0)), new Uint8Array(0));
  await settle();
  equal(r.kinds(), [CompletionKind.Error, CompletionKind.FrameDone], 'records');
});

// ---- the Worker Host's browser modules (ADR 0006, ADR 0021, ADR 0025) ----

const webgpuModule = new URL('../../src/Rhi.WebGpu/js/worker-extension.mjs', import.meta.url).href;
const audioModule = new URL('../../src/Audio.Browser/js/worker-extension.mjs', import.meta.url).href;

/** A `navigator.gpu` whose adapter has `features` and gives `device`; `asked` records the descriptor the device was requested with. */
const fakeGpu = (device, features = [], asked = []) => ({
  requestAdapter: async () => ({ features: new Set(features), limits: { maxBindGroups: 4 }, requestDevice: async (descriptor) => { asked.push(descriptor); return device; } }),
});

add('A_Game_with_a_canvas_gets_a_device_for_the_Boot_Manifest_and_a_webgpu_module_that_presents_to_the_canvas', async () => {
  const device = createFakeDevice();
  const canvas = createFakeCanvas(device);
  const asked = [];
  const result = await loadExtensions(
    { graphics: { canvas, module: webgpuModule } },
    { manifest: manifest(['depth-clip-control'], [], { maxBindGroups: 4 }), log: () => {}, onDeviceLost: () => {}, gpu: fakeGpu(device, ['depth-clip-control'], asked) });
  equal(Object.keys(result.modules), ['dotnetge-webgpu'], 'modules');
  equal(Object.keys(result.modules['dotnetge-webgpu']).sort(), ['drain', 'execute', 'features', 'reset', 'waitIdle'], 'the functions the Backend imports');
  equal(asked, [{ requiredFeatures: ['depth-clip-control'], requiredLimits: { maxBindGroups: 4 } }], 'the device request');

  const gpuModule = result.modules['dotnetge-webgpu'];
  gpuModule.execute(stream(record('ConfigureSurface', 64, 32, BGRA8, 1), record('BindBackbuffer', handle(1)), record('EndFrame', 0)), new Uint8Array(0));
  equal([canvas.width, canvas.height], [64, 32], 'the executor sized the canvas from the surface the Game configured');
  equal(canvas.state.configured?.device === device, true, 'the context is configured for the device');
  equal(device.entries('getCurrentTexture'), [['getCurrentTexture', 64, 32]], 'the Frame got its backbuffer from the canvas');
});

add('The_webgpu_module_tells_the_Backend_which_Features_the_device_was_created_with', async () => {
  const device = createFakeDevice(['texture-compression-bc', 'depth-clip-control']);
  const result = await loadExtensions(
    { graphics: { canvas: createFakeCanvas(device), module: webgpuModule } },
    { manifest: manifest([], ['texture-compression-bc', 'timestamp-query'], {}), log: () => {}, onDeviceLost: () => {}, gpu: fakeGpu(device, ['texture-compression-bc']) });
  // The browser learns the device's Features, not the manifest's wishes: a Feature the adapter lacked was never asked for, so the Backend must not advertise it.
  equal(result.modules['dotnetge-webgpu'].features(), 'texture-compression-bc,depth-clip-control', 'the Features of the device, comma separated');
});

add('A_Game_with_no_canvas_and_no_audio_gets_no_modules_and_no_device_request', async () => {
  const asked = [];
  const result = await loadExtensions({}, { manifest: null, log: () => {}, onDeviceLost: () => {}, gpu: fakeGpu(createFakeDevice(), [], asked) });
  equal(result.modules, {}, 'modules');
  equal(asked, [], 'device requests');
});

add('A_canvas_Game_with_no_Boot_Manifest_asks_for_a_device_with_no_requirements', async () => {
  const asked = [];
  await loadExtensions({ graphics: { canvas: createFakeCanvas(createFakeDevice()), module: webgpuModule } }, { manifest: null, log: () => {}, onDeviceLost: () => {}, gpu: fakeGpu(createFakeDevice(), [], asked) });
  equal(asked, [{ requiredFeatures: [], requiredLimits: {} }], 'the device request');
});

add('A_validation_error_the_device_raises_is_logged_as_an_error_not_lost', async () => {
  const device = createFakeDevice();
  const logged = [];
  await loadExtensions({ graphics: { canvas: createFakeCanvas(device), module: webgpuModule } }, { manifest: null, log: (level, text) => logged.push([level, text]), onDeviceLost: () => {}, gpu: fakeGpu(device) });
  device.fire('uncapturederror', { error: { message: 'Invalid texture' } });
  equal(logged, [['error', 'GPU error: Invalid texture']], 'log');
});

add('The_Worker_Host_fails_with_the_Reason_Code_when_the_adapter_lacks_what_a_canvas_Game_needs_and_never_loads_the_runtime', async () => {
  const messages = [];
  let loaded = 0;
  const host = createWorkerHost({
    post: (m) => messages.push(m),
    loadRuntime: async () => { loaded++; throw new Error('should not load'); },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    createExtensions: (init, options) => loadExtensions(init, { ...options, gpu: fakeGpu(createFakeDevice(), []) }),
  });
  await host.receive({
    type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', bootManifest: JSON.stringify(manifest(['texture-compression-bc'], [], {})),
    graphics: { canvas: createFakeCanvas(createFakeDevice()), module: webgpuModule },
  });
  equal(messages.find((m) => m.type === 'failed')?.reasonCode, ReasonCode.featureMissing, 'reason code');
  equal(loaded, 0, 'runtime loads');
});

add('The_device_of_a_canvas_Game_being_lost_is_a_device_lost_failure_and_a_destroyed_one_is_not', async () => {
  const messages = [];
  const device = createFakeDevice();
  const host = createWorkerHost({
    post: (m) => messages.push(m),
    loadRuntime: async () => new Promise(() => {}),
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    createExtensions: (init, options) => loadExtensions(init, { ...options, gpu: fakeGpu(device) }),
  });
  host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', graphics: { canvas: createFakeCanvas(device), module: webgpuModule } });
  await settle();
  device.loseDevice({ reason: 'unknown', message: 'driver reset' });
  await settle();
  equal(messages.filter((m) => m.type === 'failed').map((m) => m.reasonCode), [ReasonCode.deviceLost], 'failures');

  const quiet = [];
  const other = createFakeDevice();
  const second = createWorkerHost({
    post: (m) => quiet.push(m),
    loadRuntime: async () => new Promise(() => {}),
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    createExtensions: (init, options) => loadExtensions(init, { ...options, gpu: fakeGpu(other) }),
  });
  second.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', graphics: { canvas: createFakeCanvas(other), module: webgpuModule } });
  await settle();
  other.loseDevice({ reason: 'destroyed', message: 'the page closed it' });
  await settle();
  equal(quiet.filter((m) => m.type === 'failed'), [], 'a device the page destroyed is not a failure');
});

add('A_Game_with_an_audio_port_gets_a_dotnetge_audio_module_that_carries_calls_to_the_page_and_completions_back', async () => {
  const posted = [];
  const port = { onmessage: null, postMessage: (message, transfer) => posted.push({ message, transfer }) };
  const result = await loadExtensions({ audio: { port, module: audioModule } }, { manifest: null, log: () => {}, onDeviceLost: () => {} });
  equal(Object.keys(result.modules), ['dotnetge-audio'], 'modules');
  const imports = result.modules['dotnetge-audio'];
  equal(Object.keys(imports).sort(), ['close', 'drain', 'open', 'send'], 'the functions the Backend imports');
  imports.open(2);
  imports.send(Uint8Array.of(1, 2, 3, 4));
  equal(posted.map((p) => Object.keys(p.message)), [['open'], ['message']], 'what the page was sent');
  equal(posted[0].message.open, 2, 'the channel count');
  const completion = new Uint8Array(24);
  completion[0] = 1;
  port.onmessage({ data: { completion: completion.buffer } });
  const destination = new Uint8Array(48);
  equal(imports.drain(destination), 24, 'the completion the page sent back');
  imports.close();
  equal(posted.at(-1).message, { close: true }, 'close');
});

add('The_Worker_Host_gives_the_runtime_the_modules_of_the_init_message_beside_its_own', async () => {
  const seen = [];
  const host = createWorkerHost({
    post: () => {},
    loadRuntime: async ({ modules }) => { seen.push(Object.keys(modules)); throw new Error('stop here'); },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
    createExtensions: async () => ({ modules: { 'dotnetge-webgpu': {}, 'dotnetge-audio': {} } }),
  });
  await host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x' });
  equal(seen, [['dotnetge-webgpu', 'dotnetge-audio']], 'modules handed to the runtime');
});

add('A_module_that_cannot_load_is_a_boot_failure_that_names_it_and_the_runtime_is_not_loaded', async () => {
  const messages = [];
  let loaded = 0;
  const host = createWorkerHost({
    post: (m) => messages.push(m),
    loadRuntime: async () => { loaded++; },
    scheduler: { request: () => 0, cancel() {} },
    createStorage: () => ({}),
  });
  await host.receive({ type: 'init', protocol: 1, interfaceVersion: 1, runtimeUrl: '/x', audio: { port: {}, module: new URL('./missing-module.mjs', import.meta.url).href } });
  const failure = messages.find((m) => m.type === 'failed');
  equal(failure?.reasonCode, ReasonCode.bootFailed, 'reason code');
  expect(failure.detail.includes('browser module'), `the detail was '${failure.detail}'`);
  equal(loaded, 0, 'runtime loads');
});

/**
 * @param {{log: (line: string) => void, args: string[]}} options
 * @returns {Promise<number>} the exit code
 */
export async function runExecutorCases({ log, args }) {
  installGpuGlobals();
  if (args.includes('--list')) {
    for (const c of cases) log(JSON.stringify({ event: 'list', name: c.name, capabilities: [] }));
    return 0;
  }
  const only = args.indexOf('--case');
  const selected = only < 0 ? cases : cases.filter((c) => c.name === args[only + 1] || c.name.endsWith(`.${args[only + 1]}`));
  const expected = args.indexOf('--expect-count');
  log(JSON.stringify({ event: 'run-start', registered: cases.length, ...(expected >= 0 ? { expected: Number(args[expected + 1]) } : {}) }));
  let passed = 0;
  let failed = 0;
  for (const c of selected) {
    const start = performance.now();
    const duration = () => Math.round((performance.now() - start) * 1000) / 1000;
    try {
      await c.fn();
      passed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'passed', durationMs: duration() }));
    } catch (error) {
      failed++;
      log(JSON.stringify({ event: 'case', name: c.name, capabilities: [], outcome: 'failed', durationMs: duration(), message: String(error?.stack ?? error) }));
    }
  }
  const countOk = expected < 0 || Number(args[expected + 1]) === cases.length;
  if (!countOk) log(JSON.stringify({ event: 'error', message: `expected ${args[expected + 1]} Cases but ${cases.length} are registered` }));
  log(JSON.stringify({ event: 'run-end', total: selected.length, passed, failed, skipped: 0, ok: failed === 0 && countOk }));
  return failed === 0 && countOk ? 0 : 1;
}
