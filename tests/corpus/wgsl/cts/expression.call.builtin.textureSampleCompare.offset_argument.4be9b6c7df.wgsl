
@group(0) @binding(0) var s: sampler_comparison;
@group(0) @binding(1) var t: texture_depth_2d;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureSampleCompare(t, s, vec2(0.0f, 0.0f), 0, vec3(7, 7, 7));
  return vec4f(0);
}
