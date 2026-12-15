
@group(0) @binding(0) var s: sampler_comparison;
@group(0) @binding(1) var t: texture_storage_2d<rgba8unorm, read>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSampleCompare(t, s, vec2(0.0f, 0.0f), 0);
  return vec4f(0);
}
