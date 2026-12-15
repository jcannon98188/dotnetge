
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_cube_array<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSample(t, s, false, 0);
  return vec4f(0);
}
