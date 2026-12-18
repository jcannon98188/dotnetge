// The WGSL source of Instance.dxil, which Shaders/embed-dxil.mjs embeds as DxilModules.Instance. It is the twin of Instance.spvasm (and of Gpu.cs's InstanceWgsl): vs places the vertex
// buffer's vec2 corner (0 to 1) in the cell of a 4 by 4 grid that instance_index names (column instance & 3, row (instance >> 2) & 3, rows counted up from the bottom of the target), and fs
// writes magenta to attachment 0. The instancing Cases (first instance, instance count) draw with it, so a texel is magenta exactly when some instance_index named its cell.
@vertex fn vs(@location(0) corner : vec2<f32>, @builtin(instance_index) instance : u32) -> @builtin(position) vec4<f32> {
  let cell = vec2<f32>(f32(instance & 3u), f32((instance >> 2u) & 3u));
  let at = (cell + corner) * 0.5 - vec2<f32>(1.0, 1.0);
  return vec4<f32>(at.x, at.y, 0.0, 1.0);
}

@fragment fn fs() -> @location(0) vec4<f32> {
  return vec4<f32>(1.0, 0.0, 1.0, 1.0);
}
