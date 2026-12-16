// A stand-in for a GPUDevice, enough of it for the executor: it keeps real bytes for buffers (so a write, a copy and a readback round-trip), logs every call that
// matters, and lets a Case fail a pipeline, lose the device or raise an uncaptured error. It is not a WebGPU implementation; the Backend Conformance Suite in
// headless Chromium is the test against the real one.

// The values the browser's WebGPU constants have; the executor reads them from the globals.
export function installGpuGlobals() {
  globalThis.GPUBufferUsage = { MAP_READ: 1, MAP_WRITE: 2, COPY_SRC: 4, COPY_DST: 8, INDEX: 16, VERTEX: 32, UNIFORM: 64, STORAGE: 128 };
  globalThis.GPUMapMode = { READ: 1, WRITE: 2 };
}

export function createFakeDevice() {
  const log = [];
  const listeners = new Map();
  let loseDevice;
  const lost = new Promise((resolve) => { loseDevice = resolve; });
  const failing = new Set();
  const entries = (name) => log.filter((entry) => entry[0] === name);

  const buffer = (descriptor) => {
    const b = {
      descriptor,
      size: descriptor.size,
      data: new Uint8Array(descriptor.size),
      destroyed: false,
      destroy() { b.destroyed = true; log.push(['destroyBuffer', descriptor.size]); },
      mapAsync: () => Promise.resolve(),
      getMappedRange: () => b.data.buffer,
      unmap() {},
    };
    return b;
  };

  const pass = (kind, ops) => ({
    setPipeline: (pipeline) => ops.push([`${kind}.setPipeline`, pipeline.descriptor?.label]),
    setBindGroup: (index, group, offsets) => ops.push([`${kind}.setBindGroup`, index, offsets]),
    setVertexBuffer: (slot, b, offset, size) => ops.push([`${kind}.setVertexBuffer`, slot, offset, size]),
    setIndexBuffer: (b, format, offset, size) => ops.push([`${kind}.setIndexBuffer`, format, offset, size]),
    draw: (...args) => ops.push([`${kind}.draw`, ...args]),
    drawIndexed: (...args) => ops.push([`${kind}.drawIndexed`, ...args]),
    dispatchWorkgroups: (...args) => ops.push([`${kind}.dispatch`, ...args]),
    end: () => ops.push([`${kind}.end`]),
  });

  const device = {
    log,
    entries,
    failPipelinesWithEntry: (entry) => failing.add(entry),
    fire: (type, event) => { for (const listener of listeners.get(type) ?? []) listener(event); },
    loseDevice: (info) => loseDevice(info),
    lost,
    addEventListener: (type, listener) => { listeners.set(type, [...(listeners.get(type) ?? []), listener]); },
    createBuffer(descriptor) {
      log.push(['createBuffer', descriptor.size, descriptor.usage, descriptor.label]);
      return buffer(descriptor);
    },
    createTexture(descriptor) {
      log.push(['createTexture', descriptor.size, descriptor.format, descriptor.usage, descriptor.label]);
      return { descriptor, createView: () => ({ view: true }), destroy: () => log.push(['destroyTexture']) };
    },
    createSampler: (descriptor) => { log.push(['createSampler', descriptor.label]); return { descriptor }; },
    createShaderModule(descriptor) { log.push(['createShaderModule', descriptor.code, descriptor.label]); return { descriptor }; },
    createBindGroupLayout(descriptor) { log.push(['createBindGroupLayout', descriptor.entries]); return { descriptor }; },
    createPipelineLayout(descriptor) { log.push(['createPipelineLayout', descriptor.bindGroupLayouts.length]); return { descriptor }; },
    createBindGroup(descriptor) { log.push(['createBindGroup', descriptor.entries.length]); return { descriptor }; },
    createRenderPipelineAsync(descriptor) {
      log.push(['createRenderPipelineAsync', descriptor.vertex.entryPoint, descriptor.vertex.buffers, descriptor.fragment?.targets]);
      return failing.has(descriptor.vertex.entryPoint) ? Promise.reject(new Error(`Pipeline '${descriptor.vertex.entryPoint}' is invalid.`)) : Promise.resolve({ descriptor });
    },
    createComputePipelineAsync(descriptor) {
      log.push(['createComputePipelineAsync', descriptor.compute.entryPoint]);
      return failing.has(descriptor.compute.entryPoint) ? Promise.reject(new Error(`Pipeline '${descriptor.compute.entryPoint}' is invalid.`)) : Promise.resolve({ descriptor });
    },
    createCommandEncoder() {
      const ops = [];
      return {
        beginRenderPass: (descriptor) => { ops.push(['beginRenderPass', descriptor.colorAttachments.length]); return pass('render', ops); },
        beginComputePass: () => { ops.push(['beginComputePass']); return pass('compute', ops); },
        copyBufferToBuffer(source, sourceOffset, destination, destinationOffset, size) {
          destination.data.set(source.data.subarray(sourceOffset, sourceOffset + size), destinationOffset);
          ops.push(['copyBufferToBuffer', sourceOffset, destinationOffset, size]);
        },
        // Rows are 4-byte texels; each row's bytes are (row * 16 + column) so a test can see which bytes survive the un-padding.
        copyTextureToBuffer(source, destination, size) {
          const [width, height, layers = 1] = size;
          for (let row = 0; row < height * layers; row++) {
            for (let column = 0; column < width * 4; column++) destination.buffer.data[row * destination.bytesPerRow + column] = (row * 16 + column) & 255;
          }
          ops.push(['copyTextureToBuffer', destination.bytesPerRow, width, height]);
          log.push(['copyTextureToBuffer', destination.bytesPerRow, width, height, layers, source.mipLevel ?? 0]);
        },
        finish: () => ({ ops }),
      };
    },
    queue: {
      writeBuffer(target, offset, data, dataOffset = 0, size) {
        const count = size ?? data.length - dataOffset;
        target.data.set(data.subarray(dataOffset, dataOffset + count), offset);
        log.push(['writeBuffer', offset, count]);
      },
      writeTexture(destination, data, layout, size) { log.push(['writeTexture', layout.bytesPerRow, size]); },
      submit(commandBuffers) { log.push(['submit', commandBuffers.flatMap((c) => c.ops.map((o) => o[0]))]); },
      onSubmittedWorkDone: () => Promise.resolve(),
    },
  };
  return device;
}
