// The WGSL source of State.dxil, which Shaders/embed-dxil.mjs embeds as DxilModules.State. It is the twin of State.spvasm (and of Gpu.cs's StateWgsl): vs passes the vertex
// buffer's vec4 at location 0 through as the clip-space position, so a Case chooses every vertex's depth, and fs writes magenta to attachment 0. The render state Cases
// (cull mode, front face, depth write, depth bias) draw with it.
@vertex fn vs(@location(0) position : vec4<f32>) -> @builtin(position) vec4<f32> {
  return position;
}

@fragment fn fs() -> @location(0) vec4<f32> {
  return vec4<f32>(1.0, 0.0, 1.0, 1.0);
}
