// The main-thread executor (ADR 0021): replays one Frame's packed Command Stream on a GPUDevice and reports what WebGPU answers later as Completion Records.
// It never calls into .NET: `post(bytes)` appends a record to whatever the host uses for the completion ring, and the Backend drains it at Frame start.
// Pipelines are created asynchronously (createRenderPipelineAsync, createComputePipelineAsync) and announced when they resolve (ADR 0008).
import { decodeStream } from './command-stream.g.mjs';
import { PipelineKind, deviceLost, error as errorRecord, frameDone, pipelineFailed, pipelineReady, readback } from './completions.mjs';

const TEXTURE_FORMATS = [undefined, 'r8unorm', 'rg8unorm', 'rgba8unorm', 'rgba8unorm-srgb', 'bgra8unorm', 'bgra8unorm-srgb', 'r16float', 'rgba16float', 'r32float', 'rgba32float', 'depth24plus', 'depth32float'];
const BYTES_PER_TEXEL = [0, 1, 2, 4, 4, 4, 4, 2, 8, 4, 16, 4, 4];
// The BC formats (the texture-compression-bc Feature, ADR 0040) follow the Baseline ones: the RHI's enum values 13 to 20. A BC texel has no size of its own: the unit is a 4x4 block of 8 or 16 bytes.
TEXTURE_FORMATS.push('bc1-rgba-unorm', 'bc1-rgba-unorm-srgb', 'bc3-rgba-unorm', 'bc3-rgba-unorm-srgb', 'bc4-r-unorm', 'bc5-rg-unorm', 'bc7-rgba-unorm', 'bc7-rgba-unorm-srgb');
const FIRST_BC_FORMAT = 13;
const BC_BLOCK_BYTES = [8, 8, 16, 16, 8, 16, 16, 16];
const BC_BLOCK = 4;
/** The block geometry of an RHI format: the block's width and height in texels (1 for an uncompressed format) and its size in bytes (a texel's size for an uncompressed format). */
const blockOf = (format) => (format >= FIRST_BC_FORMAT ? { size: BC_BLOCK, bytes: BC_BLOCK_BYTES[format - FIRST_BC_FORMAT] } : { size: 1, bytes: BYTES_PER_TEXEL[format] });
const alignTo = (value, multiple) => Math.ceil(value / multiple) * multiple;
// The TextureSampleType of a sampled-texture binding as WebGPU's: a depth texture needs 'depth' or 'unfilterable-float', and r32float needs 'unfilterable-float' without the float32-filterable feature.
const SAMPLE_TYPES = ['float', 'unfilterable-float', 'depth'];
const ADDRESS_MODES = [undefined, 'clamp-to-edge', 'repeat', 'mirror-repeat'];
const FILTERS = [undefined, 'nearest', 'linear'];
const TOPOLOGIES = [undefined, 'triangle-list', 'triangle-strip', 'line-list', 'line-strip', 'point-list'];
const VERTEX_FORMATS = [undefined, 'float32', 'float32x2', 'float32x3', 'float32x4', 'uint32', 'unorm8x4'];
const INDEX_FORMATS = [undefined, 'uint16', 'uint32'];
// The BlendMode of the RHI as WebGPU blend states; opaque (0) has none. Alpha channels accumulate as source + destination * (1 - source alpha), and additive keeps the destination alpha.
const BLEND_STATES = [
  undefined,
  { color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } },
  { color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } },
  { color: { srcFactor: 'src-alpha', dstFactor: 'one', operation: 'add' }, alpha: { srcFactor: 'zero', dstFactor: 'one', operation: 'add' } },
];
// The CullMode and FrontFace of the RHI as WebGPU's: the RHI's front face is WebGPU's, counterclockwise with clip space's +Y up.
const CULL_MODES = ['none', 'front', 'back'];
const FRONT_FACES = ['ccw', 'cw'];
const LOAD_OPS =[undefined, 'load', 'clear'];
const STORE_OPS = [undefined, 'store', 'discard'];
const WGSL = 3;
// The WebGPU texture usage bits the canvas context is configured with (the RHI's TextureUsage flags are WebGPU's own).
const TEXTURE_COPY_SRC = 1;
const TEXTURE_RENDER_ATTACHMENT = 16;
const TWO_32 = 4294967296;

/** The slot of a handle carried inside a u64 array (a Number, exact below 2^53): the low word. */
const slotOf = (value) => value % TWO_32;
const label = (text) => (text === '' ? undefined : text);
const align4 = (n) => (n + 3) & ~3;

function bufferUsage(bits) {
  const U = globalThis.GPUBufferUsage;
  return (bits & 1 ? U.COPY_SRC : 0) | (bits & 2 ? U.COPY_DST : 0) | (bits & 4 ? U.INDEX : 0) | (bits & 8 ? U.VERTEX : 0) | (bits & 16 ? U.UNIFORM : 0) | (bits & 32 ? U.STORAGE : 0);
}

// The texture and shader-stage flag bits of the RHI are WebGPU's own.
const textureUsage = (bits) => bits;
const shaderStages = (bits) => bits;

function bindingLayout(entry) {
  const [binding, visibility, kind, dynamic, minSize, sampleType] = entry;
  const base = { binding, visibility: shaderStages(visibility) };
  const buffer = (type) => ({ ...base, buffer: { type, hasDynamicOffset: dynamic !== 0, minBindingSize: minSize } });
  switch (kind) {
    case 1: return buffer('uniform');
    case 2: return buffer('storage');
    case 3: return buffer('read-only-storage');
    case 4: return { ...base, sampler: {} };
    case 5: return { ...base, texture: { sampleType: SAMPLE_TYPES[sampleType] ?? 'float' } };
    case 6: return { ...base, storageTexture: { access: 'write-only', format: 'rgba8unorm' } };
    default: throw new Error(`Unknown binding kind ${kind}.`);
  }
}

/**
 * @param {object} o
 * @param {GPUDevice} o.device
 * @param {(record: Uint8Array) => void} o.post   Appends one Completion Record to the completion ring.
 * @param {() => void} [o.onIdle]   Called whenever the last outstanding asynchronous operation resolves.
 * @param {HTMLCanvasElement|OffscreenCanvas} [o.canvas]   The canvas the Game presents to (ADR 0021): the executor sizes it and configures its WebGPU context from the stream's
 *   ConfigureSurface records, and takes the Frame's backbuffer from the context at BindBackbuffer. Without one, a stream that presents is reported as an error.
 * @returns {{execute: (stream: Uint8Array, arena: Uint8Array) => void, readonly pending: number}}
 */
export function createExecutor({ device, post, onIdle = () => {}, canvas = null }) {
  const queue = device.queue;
  const buffers = [];
  const textures = [];
  const samplers = [];
  const modules = [];
  const bindGroupLayouts = [];
  const pipelineLayouts = [];
  const bindGroups = [];
  const renderPipelines = [];
  const computePipelines = [];
  let pending = 0;
  let encoder = null;
  let pass = null;
  let passKind = 0;
  let fatal = null;
  let context = null;
  let configured = false;

  const begin = () => { pending++; };
  const end = () => { if (--pending === 0) onIdle(); };
  const report = (message) => post(errorRecord(message));
  const need = (table, slot, what) => {
    const found = table[slot];
    if (found === undefined) throw new Error(`${what} ${slot} does not exist (never created, destroyed, or its creation failed).`);
    return found;
  };

  device.addEventListener?.('uncapturederror', (event) => report(`WebGPU: ${event.error?.message ?? event.error}`));
  device.lost?.then((info) => post(deviceLost(info.reason ?? 'unknown', info.message ?? '')));

  function flushEncoder() {
    if (encoder === null) return;
    if (pass !== null) {
      pass.end();
      pass = null;
    }
    queue.submit([encoder.finish()]);
    encoder = null;
  }

  const current = () => (encoder ??= device.createCommandEncoder());
  const inPass = (kind) => {
    if (pass === null || passKind !== kind) throw new Error(`No open ${kind === 1 ? 'render' : 'compute'} pass.`);
    return pass;
  };

  function createPipeline(kind, table, slot, create) {
    begin();
    let promise;
    try {
      promise = create();
    } catch (e) {
      promise = Promise.reject(e);
    }
    promise.then(
      (pipeline) => { table[slot] = pipeline; post(pipelineReady(kind, slot)); },
      (e) => post(pipelineFailed(kind, slot, e?.message ?? e)),
    ).finally(end);
  }

  // Copies into a mappable staging buffer on the queue (after everything submitted so far) and answers with a Readback record once it maps.
  // `extract` turns the mapped bytes into the answer (a texture's rows are repacked there); a failure answers with no bytes, which the Backend treats as a lost request.
  function readBack(requestId, stagingSize, copy, extract) {
    flushEncoder();
    const staging = device.createBuffer({ size: stagingSize, usage: GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST });
    const commands = device.createCommandEncoder();
    copy(commands, staging);
    queue.submit([commands.finish()]);
    begin();
    staging.mapAsync(GPUMapMode.READ).then(
      () => {
        const result = extract(new Uint8Array(staging.getMappedRange()));
        staging.unmap();
        staging.destroy();
        post(readback(requestId, result));
      },
      (e) => {
        report(`Readback ${requestId} failed: ${e?.message ?? e}`);
        post(readback(requestId, new Uint8Array(0)));
      },
    ).finally(end);
  }

  // Each handler is wrapped so one bad record is reported and skipped; a malformed stream is fatal and stops the Frame.
  const handlers = {
    CreateBuffer(slot, size, usage, name) {
      buffers[slot] = device.createBuffer({ size: align4(size), usage: bufferUsage(usage), label: label(name) });
    },
    DestroyBuffer(slot) { buffers[slot]?.destroy(); buffers[slot] = undefined; },
    CreateTexture(slot, width, height, depthOrLayers, mips, format, usage, name) {
      const texture = device.createTexture({ size: [width, height, depthOrLayers], mipLevelCount: mips, format: TEXTURE_FORMATS[format], usage: textureUsage(usage), label: label(name) });
      const block = blockOf(format);
      textures[slot] = Object.assign(texture, { rhiWidth: width, rhiHeight: height, rhiLayers: depthOrLayers, rhiBlock: block.size, rhiTexel: block.bytes });
    },
    // A backbuffer belongs to the canvas, which makes the next one itself: its handle is dropped, the texture is not destroyed.
    DestroyTexture(slot) { if (!textures[slot]?.rhiBackbuffer) textures[slot]?.destroy(); textures[slot] = undefined; },
    CreateSampler(slot, u, v, w, mag, min, mip, name) {
      samplers[slot] = device.createSampler({
        addressModeU: ADDRESS_MODES[u], addressModeV: ADDRESS_MODES[v], addressModeW: ADDRESS_MODES[w],
        magFilter: FILTERS[mag], minFilter: FILTERS[min], mipmapFilter: FILTERS[mip], label: label(name),
      });
    },
    DestroySampler(slot) { samplers[slot] = undefined; },
    CreateShaderModule(slot, format, code, name) {
      if (format !== WGSL) throw new Error(`The browser Backend takes WGSL shader modules, not format ${format}.`);
      modules[slot] = device.createShaderModule({ code: new TextDecoder().decode(code), label: label(name) });
    },
    DestroyShaderModule(slot) { modules[slot] = undefined; },
    CreateBindGroupLayout(slot, entries, name) {
      const layouts = [];
      for (let i = 0; i < entries.length; i += 6) layouts.push(bindingLayout(entries.slice(i, i + 6)));
      bindGroupLayouts[slot] = device.createBindGroupLayout({ entries: layouts, label: label(name) });
    },
    DestroyBindGroupLayout(slot) { bindGroupLayouts[slot] = undefined; },
    CreatePipelineLayout(slot, layouts, name) {
      pipelineLayouts[slot] = device.createPipelineLayout({ bindGroupLayouts: [...layouts].map((l) => need(bindGroupLayouts, l, 'Bind group layout')), label: label(name) });
    },
    DestroyPipelineLayout(slot) { pipelineLayouts[slot] = undefined; },
    CreateBindGroup(slot, layout, entries, name) {
      const list = [];
      for (let i = 0; i < entries.length; i += 5) {
        const [binding, kind, resource, offset, size] = [entries[i], entries[i + 1], slotOf(entries[i + 2]), entries[i + 3], entries[i + 4]];
        if (kind === 1) list.push({ binding, resource: { buffer: need(buffers, resource, 'Buffer'), offset, size: size === 0 ? undefined : size } });
        else if (kind === 2) list.push({ binding, resource: need(textures, resource, 'Texture').createView() });
        else list.push({ binding, resource: need(samplers, resource, 'Sampler') });
      }
      bindGroups[slot] = device.createBindGroup({ layout: need(bindGroupLayouts, layout, 'Bind group layout'), entries: list, label: label(name) });
    },
    DestroyBindGroup(slot) { bindGroups[slot] = undefined; },
    CreateRenderPipeline(slot, layout, vertexModule, vertexEntry, fragmentModule, fragmentEntry, colorFormats, depthFormat, topology, blend, cullMode, frontFace, depthWrite, depthBias, depthBiasSlopeScale, depthBiasClamp, strides, attributes, name) {
      const vertexBuffers = [...strides].map((arrayStride) => ({ arrayStride, attributes: [] }));
      for (let i = 0; i < attributes.length; i += 4) {
        vertexBuffers[attributes[i]].attributes.push({ format: VERTEX_FORMATS[attributes[i + 1]], offset: attributes[i + 2], shaderLocation: attributes[i + 3] });
      }
      const descriptor = {
        label: label(name),
        layout: need(pipelineLayouts, layout, 'Pipeline layout'),
        vertex: { module: need(modules, vertexModule, 'Shader module'), entryPoint: vertexEntry, buffers: vertexBuffers },
        primitive: { topology: TOPOLOGIES[topology], cullMode: CULL_MODES[cullMode], frontFace: FRONT_FACES[frontFace] },
      };
      if (fragmentModule >= 0) {
        descriptor.fragment = { module: need(modules, fragmentModule, 'Shader module'), entryPoint: fragmentEntry, targets: [...colorFormats].map((f) => ({ format: TEXTURE_FORMATS[f], ...(BLEND_STATES[blend] ? { blend: BLEND_STATES[blend] } : {}) })) };
      }
      if (depthFormat !== 0) descriptor.depthStencil = { format: TEXTURE_FORMATS[depthFormat], depthWriteEnabled: depthWrite !== 0, depthCompare: 'less', depthBias: depthBias | 0, depthBiasSlopeScale, depthBiasClamp };
      createPipeline(PipelineKind.Render, renderPipelines, slot, () => device.createRenderPipelineAsync(descriptor));
    },
    DestroyRenderPipeline(slot) { renderPipelines[slot] = undefined; },
    CreateComputePipeline(slot, layout, module, entry, name) {
      const descriptor = { label: label(name), layout: need(pipelineLayouts, layout, 'Pipeline layout'), compute: { module: need(modules, module, 'Shader module'), entryPoint: entry } };
      createPipeline(PipelineKind.Compute, computePipelines, slot, () => device.createComputePipelineAsync(descriptor));
    },
    DestroyComputePipeline(slot) { computePipelines[slot] = undefined; },
    WriteBuffer(slot, offset, data) { queue.writeBuffer(need(buffers, slot, 'Buffer'), offset, data); },
    WriteTexture(slot, mip, x, y, width, height, bytesPerRow, data) {
      const texture = need(textures, slot, 'Texture');
      // A block-compressed copy is in whole blocks: the size is the level's physical size (a 2x2 level of a BC texture is one 4x4 block) and the rows of an image are block rows.
      const block = texture.rhiBlock;
      queue.writeTexture({ texture, mipLevel: mip, origin: [x, y, 0] }, data, { bytesPerRow, rowsPerImage: Math.ceil(height / block) }, [alignTo(width, block), alignTo(height, block), 1]);
    },
    WriteBufferArena(slot, offset, arenaOffset, size) { queue.writeBuffer(need(buffers, slot, 'Buffer'), offset, arena, arenaOffset, size); },
    // The Device has validated the range (multiples of 4, inside the buffer) and the mip level, so the record carries exactly what the copy needs.
    ReadBuffer(slot, offset, size, requestId) {
      const source = need(buffers, slot, 'Buffer');
      readBack(requestId, size, (commands, staging) => commands.copyBufferToBuffer(source, offset, staging, 0, size), (mapped) => mapped.slice(0, size));
    },
    ReadTexture(slot, mipLevel, size, requestId) {
      const texture = need(textures, slot, 'Texture');
      const width = Math.max(1, texture.rhiWidth >> mipLevel);
      const height = Math.max(1, texture.rhiHeight >> mipLevel);
      const layers = texture.rhiLayers;
      // The rows of a block-compressed texture are rows of 4x4 blocks, and the copy covers the level's physical size.
      const block = texture.rhiBlock;
      const rows = Math.ceil(height / block);
      const rowBytes = Math.ceil(width / block) * texture.rhiTexel;
      const pitch = alignTo(rowBytes, 256);
      if (rowBytes * rows * layers !== size) throw new Error(`ReadTexture: the request wants ${size} bytes but mip level ${mipLevel} holds ${rowBytes * rows * layers}.`);
      readBack(
        requestId,
        pitch * rows * layers,
        (commands, staging) => commands.copyTextureToBuffer({ texture, mipLevel }, { buffer: staging, bytesPerRow: pitch, rowsPerImage: rows }, [alignTo(width, block), alignTo(height, block), layers]),
        (mapped) => {
          const result = new Uint8Array(rowBytes * rows * layers);
          for (let row = 0; row < rows * layers; row++) result.set(mapped.subarray(row * pitch, row * pitch + rowBytes), row * rowBytes);
          return result;
        },
      );
    },
    // Presentation (ADR 0021, ADR 0033). A zero size is a surface the platform lost: the context is dropped quietly (once) and the next size brings it back.
    ConfigureSurface(width, height, format, generation) {
      if (canvas === null) throw new Error('ConfigureSurface: this executor has no canvas to present to.');
      if (width === 0 || height === 0) {
        if (configured) context.unconfigure();
        configured = false;
        return;
      }
      if (canvas.width !== width) canvas.width = width;
      if (canvas.height !== height) canvas.height = height;
      context ??= canvas.getContext('webgpu');
      if (context === null) throw new Error('ConfigureSurface: the canvas has no WebGPU context (it already has another kind).');
      context.configure({ device, format: TEXTURE_FORMATS[format], usage: TEXTURE_COPY_SRC | TEXTURE_RENDER_ATTACHMENT, alphaMode: 'opaque' });
      configured = true;
    },
    BindBackbuffer(slot) {
      if (!configured) throw new Error('BindBackbuffer: no surface is configured, so there is no backbuffer.');
      const texture = context.getCurrentTexture();
      textures[slot] = Object.assign(texture, { rhiWidth: texture.width, rhiHeight: texture.height, rhiLayers: 1, rhiBlock: 1, rhiTexel: 4, rhiBackbuffer: true });
    },
    EndFrame(frame) {
      flushEncoder();
      begin();
      queue.onSubmittedWorkDone().then(() => post(frameDone(frame)), (e) => report(`Frame ${frame} did not complete: ${e?.message ?? e}`)).finally(end);
    },
    BeginRenderPass(name, colorTextures, colorOps, clearColors, depthTexture, depthLoad, depthStore, depthClear) {
      if (pass !== null) throw new Error('A pass is already open.');
      const colorAttachments = [...colorTextures].map((slot, i) => ({
        view: need(textures, slot, 'Texture').createView(),
        loadOp: LOAD_OPS[colorOps[i * 2]], storeOp: STORE_OPS[colorOps[i * 2 + 1]],
        clearValue: { r: clearColors[i * 4], g: clearColors[i * 4 + 1], b: clearColors[i * 4 + 2], a: clearColors[i * 4 + 3] },
      }));
      const descriptor = { label: label(name), colorAttachments };
      if (depthTexture >= 0) {
        descriptor.depthStencilAttachment = { view: need(textures, depthTexture, 'Texture').createView(), depthLoadOp: LOAD_OPS[depthLoad], depthStoreOp: STORE_OPS[depthStore], depthClearValue: depthClear };
      }
      pass = current().beginRenderPass(descriptor);
      passKind = 1;
    },
    EndRenderPass() { inPass(1).end(); pass = null; },
    BeginComputePass(name) {
      if (pass !== null) throw new Error('A pass is already open.');
      pass = current().beginComputePass({ label: label(name) });
      passKind = 2;
    },
    EndComputePass() { inPass(2).end(); pass = null; },
    SetPipeline(slot) {
      if (pass === null) throw new Error('No open pass.');
      pass.setPipeline(passKind === 1 ? need(renderPipelines, slot, 'Render pipeline') : need(computePipelines, slot, 'Compute pipeline'));
    },
    SetBindGroup(index, group, offsets) {
      if (pass === null) throw new Error('No open pass.');
      pass.setBindGroup(index, need(bindGroups, group, 'Bind group'), offsets);
    },
    SetVertexBuffer(slot, buffer, offset, size) { inPass(1).setVertexBuffer(slot, need(buffers, buffer, 'Buffer'), offset, size === 0 ? undefined : size); },
    SetIndexBuffer(buffer, format, offset, size) { inPass(1).setIndexBuffer(need(buffers, buffer, 'Buffer'), INDEX_FORMATS[format], offset, size === 0 ? undefined : size); },
    Draw(vertexCount, instanceCount, firstVertex, firstInstance) { inPass(1).draw(vertexCount, instanceCount, firstVertex, firstInstance); },
    DrawIndexed(indexCount, instanceCount, firstIndex, baseVertex, firstInstance) { inPass(1).drawIndexed(indexCount, instanceCount, firstIndex, baseVertex | 0, firstInstance); },
    Dispatch(x, y, z) { inPass(2).dispatchWorkgroups(x, y, z); },
    CopyBufferToBuffer(source, sourceOffset, destination, destinationOffset, size) {
      if (pass !== null) throw new Error('Copies cannot be recorded inside a pass.');
      current().copyBufferToBuffer(need(buffers, source, 'Buffer'), sourceOffset, need(buffers, destination, 'Buffer'), destinationOffset, size);
    },
  };

  let arena = new Uint8Array(0);
  const guarded = {};
  for (const [name, handler] of Object.entries(handlers)) {
    guarded[name] = (...args) => {
      if (fatal !== null) return;
      try {
        handler(...args);
      } catch (e) {
        report(`${name}: ${e?.message ?? e}`);
        // A request that cannot run is answered empty, so its Readback fails instead of waiting forever.
        if (name === 'ReadBuffer' || name === 'ReadTexture') post(readback(args[args.length - 1], new Uint8Array(0)));
        // A failed pass record leaves the encoder unusable for this Frame, so drop it rather than submitting half a pass.
        if (name.startsWith('Begin') || name.startsWith('Set') || name.startsWith('Draw') || name === 'Dispatch') { pass = null; encoder = null; }
      }
    };
  }

  return {
    /** Replays one Frame stream. `stream` and `arena` are valid for this call only. Returns false when the stream was malformed (also reported as an Error record). */
    execute(stream, frameArena) {
      arena = frameArena;
      try {
        decodeStream(stream, guarded);
        return true;
      } catch (e) {
        fatal = e;
        report(`Malformed Command Stream: ${e?.message ?? e}`);
        fatal = null;
        pass = null;
        encoder = null;
        return false;
      }
    },
    get pending() { return pending; },
  };
}
