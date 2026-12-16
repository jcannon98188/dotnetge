// The WGSL source of Compute.dxil (DxilModules.Compute): the twin of Compute.spvasm and of Gpu.cs's ComputeWgsl.
@group(0) @binding(0) var<storage, read_write> data : array<u32>;

@compute @workgroup_size(8) fn main(@builtin(global_invocation_id) id : vec3<u32>) {
  data[id.x] = data[id.x] * 2u + id.x;
}
