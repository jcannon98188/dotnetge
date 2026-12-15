
@group(0) @binding(0) var s: sampler_comparison;
@group(0) @binding(1) var t: texture_depth_2d_array;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureSampleCompare(t, s, vec2(0.0f, 0.0f), 0, 0, vec4(-9.0f, -9.0f, -9.0f, -9.0f));
  return vec4f(0);
}
