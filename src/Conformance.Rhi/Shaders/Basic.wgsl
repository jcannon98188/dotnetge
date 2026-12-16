// The WGSL source of Basic.dxil, which Shaders/embed-dxil.mjs embeds as DxilModules.Basic. It is the twin of Basic.spvasm (and of Gpu.cs's BasicWgsl): vs draws one triangle over
// the whole viewport, fs writes magenta to attachment 0, and main is an empty compute entry point. Fragment outputs 1 to 7 are written too, as the WGSL twin does.
@vertex fn vs(@builtin(vertex_index) index : u32) -> @builtin(position) vec4<f32> {
  let x = f32((index << 1u) & 2u) * 2.0 - 1.0;
  let y = f32(index & 2u) * 2.0 - 1.0;
  return vec4<f32>(x, y, 0.0, 1.0);
}

struct Outputs {
  @location(0) c0 : vec4<f32>, @location(1) c1 : vec4<f32>, @location(2) c2 : vec4<f32>, @location(3) c3 : vec4<f32>,
  @location(4) c4 : vec4<f32>, @location(5) c5 : vec4<f32>, @location(6) c6 : vec4<f32>, @location(7) c7 : vec4<f32>,
}

@fragment fn fs() -> Outputs {
  let magenta = vec4<f32>(1.0, 0.0, 1.0, 1.0);
  return Outputs(magenta, magenta, magenta, magenta, magenta, magenta, magenta, magenta);
}

@compute @workgroup_size(1) fn main() {
}
